using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 9C System Administrator meal and recipe catalog (in-memory; no database connection). The database-side
/// rules (RetiredAt from the trigger, no deletion, meal_ingredients_food_active) are covered by CatalogRetirementSchemaTests.
/// </summary>
public sealed class AdminMealCatalogTests
{
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static AdminMealRequest Request(
        World world,
        string? name = "Lentil soup",
        string? mealType = "Lunch",
        IReadOnlyList<AdminMealIngredientRequest>? ingredients = null,
        IReadOnlyList<Guid>? preferences = null,
        IReadOnlyList<Guid>? cuisines = null,
        bool omitLists = false,
        string? instructions = "Simmer the lentils.\nBlend.",
        decimal? calories = 320m) =>
        new()
        {
            Name = name,
            MealType = mealType,
            Calories = calories,
            ProteinG = 18m,
            CarbsG = 45m,
            FatG = 6m,
            ServingSize = "1 bowl",
            Instructions = instructions,
            Ingredients = omitLists ? null : ingredients ?? [Item(world.Lentils, 150m), Item(world.Bread, 60m)],
            DietaryPreferenceIds = omitLists ? null : preferences ?? [world.Vegan],
            CuisineIds = omitLists ? null : cuisines ?? [world.Lebanese],
        };

    private static AdminMealIngredientRequest Item(Guid foodId, decimal grams) => new() { FoodId = foodId, QuantityGrams = grams };

    [Fact]
    public async Task Admin_creates_a_meal_with_ingredients_derived_allergens_links_and_one_audit_entry()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().CreateAsync(world.Admin, Request(world, name: "  Lentil soup ", mealType: "lunch"), default);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var meal = result.Value!;
        Assert.Equal("Lentil soup", meal.Name);
        Assert.Equal("Lunch", meal.MealType);
        Assert.Equal("Simmer the lentils.\nBlend.", meal.Instructions);
        Assert.Equal(DomainRules.CatalogStatuses.Active, meal.CatalogStatus);
        Assert.Null(meal.RetiredAt);
        Assert.Equal(["Bread", "Lentils"], meal.Ingredients.Select(i => i.FoodName));
        Assert.Equal(["Gluten"], meal.Allergens.Select(a => a.Name));
        Assert.Equal(["Vegan"], meal.DietaryPreferences.Select(p => p.Name));
        Assert.Equal(["Lebanese"], meal.Cuisines.Select(c => c.Name));
        Assert.False(meal.HasRetiredIngredients);
        Assert.False(meal.UsedInHistory);
        Assert.Equal(1, world.Commits);

        await using var db = world.Context();
        Assert.Equal(2, await db.MealIngredients.CountAsync(i => i.MealID == meal.MealId));
        var entry = await db.AdminAuditLog.SingleAsync();
        Assert.Equal(AdminMealCatalogService.Actions.Create, entry.Action);
        Assert.Equal(DomainRules.AdminAudit.Meal, entry.ResourceType);
        Assert.Equal(meal.MealId.ToString("D"), entry.ResourceID);
        Assert.Equal(world.AdminId, entry.ActorUserID);
        var after = JsonNode.Parse(entry.AfterValues!)!;
        Assert.Equal(2, after["Ingredients"]!.AsArray().Count);
        Assert.Equal(26, (int)after["InstructionsLength"]!);
        Assert.Equal(64, ((string?)after["InstructionsSha256"])!.Length);
        Assert.Equal(1, world.SavesWithMealAndAudit);
        Assert.Equal(0, world.SavesWithMealOnly);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("mealType")]
    [InlineData("calories")]
    [InlineData("servingSize")]
    [InlineData("instructions")]
    [InlineData("ingredients-missing")]
    [InlineData("ingredients-empty")]
    [InlineData("ingredients-duplicate")]
    [InlineData("ingredients-quantity")]
    [InlineData("ingredients-unknown")]
    [InlineData("dietaryPreferenceIds")]
    [InlineData("cuisineIds")]
    public async Task Invalid_meals_are_refused_with_the_field_and_nothing_is_saved(string problem)
    {
        var world = await World.CreateAsync();
        var valid = Request(world);
        var request = problem switch
        {
            "name" => Request(world, name: " "),
            "mealType" => Request(world, mealType: "Brunch"),
            "calories" => Request(world, calories: -1m),
            "servingSize" => new AdminMealRequest { Name = valid.Name, MealType = valid.MealType, ServingSize = new string('s', 81), Ingredients = valid.Ingredients, DietaryPreferenceIds = [], CuisineIds = [] },
            "instructions" => Request(world, instructions: "Stir\u0007"),
            "ingredients-missing" => new AdminMealRequest { Name = "Soup", MealType = "Lunch", DietaryPreferenceIds = [], CuisineIds = [] },
            "ingredients-empty" => Request(world, ingredients: []),
            "ingredients-duplicate" => Request(world, ingredients: [Item(world.Lentils, 10m), Item(world.Lentils, 20m)]),
            "ingredients-quantity" => Request(world, ingredients: [Item(world.Lentils, 0m)]),
            "ingredients-unknown" => Request(world, ingredients: [Item(Guid.NewGuid(), 10m)]),
            "dietaryPreferenceIds" => Request(world, preferences: [Guid.NewGuid()]),
            _ => new AdminMealRequest { Name = "Soup", MealType = "Lunch", Ingredients = valid.Ingredients, DietaryPreferenceIds = [] },
        };

        var result = await world.Service().CreateAsync(world.Admin, request, default);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Contains(problem.Split('-')[0], result.Errors!.Keys);
        await world.AssertNothingSavedAsync();
    }

    [Fact]
    public async Task No_invented_limits_names_may_repeat_and_nutrients_follow_the_schema_only()
    {
        var world = await World.CreateAsync();

        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().CreateAsync(world.Admin, Request(world, name: "Soup", calories: 5000m), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().CreateAsync(world.Admin, Request(world, name: "soup", preferences: [], cuisines: []), default)).Outcome);
    }

    [Fact]
    public async Task New_or_changed_ingredients_must_be_active_foods_but_unchanged_retired_ones_are_kept()
    {
        var world = await World.CreateAsync();
        var meal = (await world.Service().CreateAsync(world.Admin, Request(world), default)).Value!;
        await world.RetireFoodAsync(world.Bread);

        var refusedNew = await world.Service().CreateAsync(world.Admin, Request(world, name: "Fatteh"), default);
        Assert.Equal(ClinicManagementOutcome.Conflict, refusedNew.Outcome);
        Assert.Equal(AdminMealCatalogService.Messages.RetiredIngredient, refusedNew.Message);

        var refusedQuantity = await world.Service().UpdateAsync(world.Admin, meal.MealId, Request(world, ingredients: [Item(world.Lentils, 150m), Item(world.Bread, 90m)]), default);
        Assert.Equal(ClinicManagementOutcome.Conflict, refusedQuantity.Outcome);

        // Editing other values keeps the existing retired ingredient as it is.
        var kept = await world.Service().UpdateAsync(world.Admin, meal.MealId, Request(world, name: "Red lentil soup"), default);
        Assert.Equal(ClinicManagementOutcome.Ok, kept.Outcome);
        Assert.True(kept.Value!.HasRetiredIngredients);
        Assert.Equal(DomainRules.CatalogStatuses.Retired, kept.Value.Ingredients.Single(i => i.FoodId == world.Bread).FoodCatalogStatus);

        var removed = await world.Service().UpdateAsync(world.Admin, meal.MealId, Request(world, ingredients: [Item(world.Lentils, 200m)]), default);
        Assert.Equal(ClinicManagementOutcome.Ok, removed.Outcome);
        Assert.False(removed.Value!.HasRetiredIngredients);
        Assert.Empty(removed.Value.Allergens);
        await using var db = world.Context();
        Assert.Equal(DomainRules.CatalogStatuses.Retired, (await db.Foods.SingleAsync(f => f.FoodID == world.Bread)).CatalogStatus);
    }

    [Fact]
    public async Task Edit_replaces_lists_only_when_sent_and_audits_before_and_after()
    {
        var world = await World.CreateAsync();
        var meal = (await world.Service().CreateAsync(world.Admin, Request(world), default)).Value!;

        var kept = await world.Service().UpdateAsync(world.Admin, meal.MealId, Request(world, name: "Lentil stew", mealType: "Dinner", omitLists: true), default);
        Assert.Equal(ClinicManagementOutcome.Ok, kept.Outcome);
        Assert.Equal("Dinner", kept.Value!.MealType);
        Assert.Equal(2, kept.Value.Ingredients.Count);
        Assert.Equal(["Vegan"], kept.Value.DietaryPreferences.Select(p => p.Name));

        var replaced = await world.Service().UpdateAsync(world.Admin, meal.MealId, Request(world, name: "Lentil stew", ingredients: [Item(world.Lentils, 175.5m)], preferences: [], cuisines: []), default);
        Assert.Equal(175.5m, replaced.Value!.Ingredients.Single().QuantityGrams);
        Assert.Empty(replaced.Value.DietaryPreferences);
        Assert.Empty(replaced.Value.Cuisines);

        await using var db = world.Context();
        var update = (await db.AdminAuditLog.Where(e => e.Action == AdminMealCatalogService.Actions.Update).ToListAsync())
            .Single(e => JsonNode.Parse(e.AfterValues!)!["Ingredients"]!.AsArray().Count == 1);
        Assert.Equal(2, JsonNode.Parse(update.BeforeValues!)!["Ingredients"]!.AsArray().Count);
        Assert.Equal(world.Vegan.ToString("D"), (string?)JsonNode.Parse(update.BeforeValues!)!["DietaryPreferenceIds"]![0]);
        Assert.Equal(1, await db.Meals.CountAsync());
        Assert.Equal(2, await db.Foods.CountAsync());
    }

    [Theory]
    [InlineData("option")]
    [InlineData("slot")]
    [InlineData("log")]
    public async Task A_meal_used_by_plans_or_logs_cannot_be_edited_but_can_be_retired_without_touching_history(string use)
    {
        var world = await World.CreateAsync();
        var meal = (await world.Service().CreateAsync(world.Admin, Request(world), default)).Value!;
        await world.UseMealAsync(meal.MealId, use);
        var before = await world.HistoryAsync();

        var edit = await world.Service().UpdateAsync(world.Admin, meal.MealId, Request(world, name: "Changed"), default);
        Assert.Equal(ClinicManagementOutcome.Conflict, edit.Outcome);
        Assert.Equal(AdminMealCatalogService.Messages.UsedInHistory, edit.Message);

        var retired = await world.Service().RetireAsync(world.Admin, meal.MealId, default);
        Assert.Equal(ClinicManagementOutcome.Ok, retired.Outcome);
        Assert.True(retired.Value!.UsedInHistory);
        await world.RetireFoodAsync(world.Lentils);
        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().ReactivateAsync(world.Admin, meal.MealId, default)).Outcome);

        // Plans, logs, favorites, grocery items and the meal's ingredients are exactly as before.
        Assert.Equal(before, await world.HistoryAsync());
        await using var db = world.Context();
        Assert.Equal("Lentil soup", (await db.Meals.SingleAsync()).Name);
    }

    [Theory]
    [InlineData(DomainRules.Roles.User, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Dietitian, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.ClinicAdmin, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Admin, DomainRules.AccountStatuses.Suspended)]
    public async Task Only_an_active_system_admin_can_list_or_change_meals(string role, string status)
    {
        var world = await World.CreateAsync();
        var meal = (await world.Service().CreateAsync(world.Admin, Request(world), default)).Value!;
        var caller = AdminActor.ForTests(await world.AddUserAsync(role, status));
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListAsync(caller.UserId, null, null, null, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.CreateAsync(caller, Request(world, name: "x"), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.UpdateAsync(caller, meal.MealId, Request(world, name: "y"), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.RetireAsync(caller, meal.MealId, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ReactivateAsync(caller, meal.MealId, default)).Outcome);

        await using var db = world.Context();
        Assert.Equal(1, await db.Meals.CountAsync());
        Assert.Equal(1, await db.AdminAuditLog.CountAsync());
        Assert.Equal(DomainRules.CatalogStatuses.Active, (await db.Meals.SingleAsync()).CatalogStatus);
    }

    [Fact]
    public async Task Retire_and_reactivate_refuse_repeats_unknown_meals_and_edits_of_retired_meals()
    {
        var world = await World.CreateAsync();
        var meal = (await world.Service().CreateAsync(world.Admin, Request(world), default)).Value!;
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.ReactivateAsync(world.Admin, meal.MealId, default)).Outcome);
        var retired = await service.RetireAsync(world.Admin, meal.MealId, default);
        Assert.Equal(DomainRules.CatalogStatuses.Retired, retired.Value!.CatalogStatus);
        Assert.Null(retired.Value.RetiredAt); // Set only by the database trigger.
        Assert.Equal(2, retired.Value.Ingredients.Count);
        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.RetireAsync(world.Admin, meal.MealId, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.UpdateAsync(world.Admin, meal.MealId, Request(world, name: "z"), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.ReactivateAsync(world.Admin, meal.MealId, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.RetireAsync(world.Admin, Guid.NewGuid(), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.UpdateAsync(world.Admin, Guid.Empty, Request(world), default)).Outcome);

        await using var db = world.Context();
        var entries = await db.AdminAuditLog.Where(e => e.Action != AdminMealCatalogService.Actions.Create).ToListAsync();
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.Action == AdminMealCatalogService.Actions.Retire && e.BeforeValues == "{\"CatalogStatus\":\"Active\"}" && e.AfterValues == "{\"CatalogStatus\":\"Retired\"}");
        Assert.Contains(entries, e => e.Action == AdminMealCatalogService.Actions.Reactivate);
    }

    public static TheoryData<Func<Exception>> AuditFailures => new()
    {
        () => new DbUpdateException("refused", new PostgresException("admin_audit_log_requires_system_administrator", "ERROR", "ERROR", "P0001")),
        () => new DbUpdateException("refused", new PostgresException("catalog_food_is_retired", "ERROR", "ERROR", "P0001")),
        () => new NpgsqlException("down"),
    };

    [Theory]
    [MemberData(nameof(AuditFailures))]
    public async Task When_the_save_with_its_audit_entry_fails_nothing_is_kept(Func<Exception> failure)
    {
        var world = await World.CreateAsync();
        var meal = (await world.Service().CreateAsync(world.Admin, Request(world), default)).Value!;
        var commits = world.Commits;
        world.FailAudit = () => throw failure();
        var service = world.Service();

        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.CreateAsync(world.Admin, Request(world, name: "Fattoush"), default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.UpdateAsync(world.Admin, meal.MealId, Request(world, name: "Changed", ingredients: [Item(world.Lentils, 1m)]), default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.RetireAsync(world.Admin, meal.MealId, default)).Outcome);

        Assert.Equal(commits, world.Commits);
        await using var db = world.Context();
        var stored = await db.Meals.SingleAsync();
        Assert.Equal("Lentil soup", stored.Name);
        Assert.Equal(DomainRules.CatalogStatuses.Active, stored.CatalogStatus);
        Assert.Equal(2, await db.MealIngredients.CountAsync());
        Assert.Equal(1, await db.AdminAuditLog.CountAsync());
    }

    [Fact]
    public async Task List_searches_filters_by_status_and_pages_in_name_order()
    {
        var world = await World.CreateAsync();
        foreach (var name in new[] { "Bean salad", "Fava beans", "Hummus", "Lentil soup" })
        {
            await world.Service().CreateAsync(world.Admin, Request(world, name: name), default);
        }

        var hummus = (await world.Service().ListAsync(world.AdminId, "HUM", null, null, null, default)).Value!.Items.Single();
        await world.Service().RetireAsync(world.Admin, hummus.MealId, default);

        Assert.Equal(["Bean salad", "Fava beans"], (await world.Service().ListAsync(world.AdminId, " bean", null, null, null, default)).Value!.Items.Select(i => i.Name));
        Assert.Equal(["Hummus"], (await world.Service().ListAsync(world.AdminId, null, "retired", null, null, default)).Value!.Items.Select(i => i.Name));
        var page = (await world.Service().ListAsync(world.AdminId, null, "Active", 2, 2, default)).Value!;
        Assert.Equal(["Lentil soup"], page.Items.Select(i => i.Name));
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
        Assert.Equal(["Gluten"], page.Items.Single().Allergens.Select(a => a.Name));

        foreach (var (search, status, number, size, field) in new (string?, string?, int?, int?, string)[]
        {
            (new string('a', 101), null, null, null, "search"), (null, "Deleted", null, null, "status"), (null, null, 0, null, "page"), (null, null, null, 101, "pageSize"),
        })
        {
            var invalid = await world.Service().ListAsync(world.AdminId, search, status, number, size, default);
            Assert.Equal(ClinicManagementOutcome.Invalid, invalid.Outcome);
            Assert.Contains(field, invalid.Errors!.Keys);
        }
    }

    [Fact]
    public async Task Endpoints_answer_201_200_400_401_403_404_and_409_and_trust_only_the_stored_role()
    {
        var world = await World.CreateAsync();
        var clinicAdmin = await world.AddUserAsync(DomainRules.Roles.ClinicAdmin);

        var created = Assert.IsType<ObjectResult>(await world.Controller(Principal(world.AdminId)).Create(Request(world), default));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var meal = Assert.IsType<AdminMealSummary>(created.Value);
        var invalid = Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Create(Request(world, mealType: "Brunch"), default));
        Assert.Equal(StatusCodes.Status400BadRequest, invalid.StatusCode);
        Assert.IsType<ValidationProblemDetails>(invalid.Value);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Update(meal.MealId, Request(world, name: "Soup"), default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Retire(meal.MealId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Retire(meal.MealId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Reactivate(meal.MealId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).List("soup", "Active", 1, 10, default)).StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Retire(Guid.NewGuid(), default)).StatusCode);

        var spoofed = world.Controller(Principal(clinicAdmin, claimedRole: DomainRules.Roles.Admin));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(await spoofed.Retire(meal.MealId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(await spoofed.List(null, null, null, null, default)).StatusCode);
        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).Retire(meal.MealId, default));
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, world.AdminId.ToString())], "Cookies"));
        Assert.IsType<UnauthorizedResult>(await world.Controller(forged).Create(Request(world), default));
    }

    [Fact]
    public void Requests_refuse_client_supplied_status_actor_timestamps_or_allergens()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        foreach (var extra in new[] { "\"catalogStatus\":\"Retired\"", "\"retiredAt\":\"2026-01-01T00:00:00Z\"", "\"actorUserId\":\"" + Guid.NewGuid() + "\"", "\"role\":\"Admin\"", "\"mealId\":\"" + Guid.NewGuid() + "\"", "\"allergenIds\":[]" })
        {
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminMealRequest>("{\"name\":\"Soup\"," + extra + "}", options));
        }

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminMealRequest>("{\"ingredients\":[{\"foodId\":\"" + Guid.NewGuid() + "\",\"quantityGrams\":1,\"catalogStatus\":\"Active\"}]}", options));
        Assert.Equal(
            ["Name", "MealType", "Calories", "ProteinG", "CarbsG", "FatG", "ServingSize", "Instructions", "Ingredients", "DietaryPreferenceIds", "CuisineIds"],
            typeof(AdminMealRequest).GetProperties().Select(p => p.Name));
    }

    [Fact]
    public void Controller_has_no_delete_endpoint_and_the_service_never_deletes_catalog_rows_or_sets_retirement_time()
    {
        var methods = typeof(AdminMealsController).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.DoesNotContain(methods, m => m.GetCustomAttributes<HttpDeleteAttribute>().Any());
        Assert.Equal("api/admin/meals", typeof(AdminMealsController).GetCustomAttribute<RouteAttribute>()!.Template);
        Assert.Equal("{mealId:guid}/retire", typeof(AdminMealsController).GetMethod(nameof(AdminMealsController.Retire))!.GetCustomAttribute<HttpPostAttribute>()!.Template);
        Assert.Contains("builder.Services.AddScoped<SmartNutrition.Admin.AdminMealCatalogService>();", File.ReadAllText(Find("Program.cs")), StringComparison.Ordinal);

        var code = File.ReadAllText(Find(Path.Combine("Admin", "AdminMealCatalogService.cs")));
        Assert.DoesNotMatch(new Regex(@"(Meals|Foods|MealOptions|MealSlots|FoodLogs|UserFavoriteMeals|GroceryListItems)\.(Remove|RemoveRange|Update)\b|ExecuteDelete|ExecuteUpdate|DELETE\s+FROM"), code);
        Assert.DoesNotMatch(new Regex(@"\.RetiredAt\s*=(?!=)"), code);
        Assert.Contains("FOR UPDATE", code, StringComparison.Ordinal);
        Assert.Contains("FOR SHARE", code, StringComparison.Ordinal);
        Assert.Matches(DomainRules.AdminAudit.ActionPattern, AdminMealCatalogService.Actions.Reactivate);
    }

    private static string Find(string relative)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "SmartNutrition.csproj")))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relative);
    }

    private static ClaimsPrincipal Principal(Guid userId, string? claimedRole = null)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };
        if (claimedRole is not null)
        {
            claims.Add(new Claim(ClaimTypes.Role, claimedRole));
            claims.Add(new Claim("app_role", claimedRole));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, SupabaseAccessTokenValidator.AuthenticationType));
    }

    private sealed class SimpleProblemDetailsFactory : ProblemDetailsFactory
    {
        public override ProblemDetails CreateProblemDetails(HttpContext httpContext, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new() { Status = statusCode, Title = title };

        public override ValidationProblemDetails CreateValidationProblemDetails(HttpContext httpContext, ModelStateDictionary modelStateDictionary, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new(modelStateDictionary) { Status = statusCode, Title = title };
    }

    private sealed class SaveObserver(World world) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            var meal = tracker.Entries<Meal>().Any(entry => entry.State is EntityState.Added or EntityState.Modified);
            var audit = tracker.Entries<AdminAuditEntry>().Any(entry => entry.State == EntityState.Added);
            if (audit && world.FailAudit is { } fail)
            {
                fail();
            }

            if (meal && audit) world.SavesWithMealAndAudit++;
            else if (meal) world.SavesWithMealOnly++;
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-meal-catalog-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();
        public AdminActor Admin => AdminActor.ForTests(AdminId);
        public Guid Lentils { get; } = Guid.NewGuid();
        public Guid Bread { get; } = Guid.NewGuid();
        public Guid Vegan { get; } = Guid.NewGuid();
        public Guid Lebanese { get; } = Guid.NewGuid();
        public Action? FailAudit { get; set; }
        public int SavesWithMealAndAudit { get; set; }
        public int SavesWithMealOnly { get; set; }
        public int Commits { get; private set; }

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync(DomainRules.Roles.Admin, id: world.AdminId);
            var gluten = Guid.NewGuid();
            await using var db = world.Context();
            db.Allergens.Add(new Allergen { AllergenID = gluten, Name = "Gluten" });
            db.Foods.AddRange(
                new Food { FoodID = world.Lentils, Name = "Lentils", CaloriesPer100g = 116m },
                new Food { FoodID = world.Bread, Name = "Bread", CaloriesPer100g = 262m });
            db.FoodAllergens.Add(new FoodAllergen { FoodID = world.Bread, AllergenID = gluten });
            db.DietaryPreferences.Add(new DietaryPreference { DietaryPreferenceID = world.Vegan, Name = "Vegan" });
            db.Cuisines.Add(new Cuisine { CuisineID = world.Lebanese, Name = "Lebanese" });
            await db.SaveChangesAsync();
            return world;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).AddInterceptors(new SaveObserver(this)).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context(), _ =>
            {
                Commits++;
                return Task.CompletedTask;
            }));

        public AdminMealCatalogService Service() => new(this, new AdminAuditService(this, TimeProvider.System));

        public AdminMealsController Controller(ClaimsPrincipal user) =>
            new(Service(), NullLogger<AdminMealsController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
                ProblemDetailsFactory = new SimpleProblemDetailsFactory(),
            };

        public async Task<Guid> AddUserAsync(string role, string status = DomainRules.AccountStatuses.Active, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = userId, FullName = "Person", Email = $"{userId:N}@fr077.test", Role = role, CreatedAt = Base, AccountStatus = status });
            await db.SaveChangesAsync();
            return userId;
        }

        /// <summary>Retires a food directly (the Part 9B service is covered by AdminFoodCatalogTests).</summary>
        public async Task RetireFoodAsync(Guid foodId)
        {
            await using var db = Context();
            (await db.Foods.SingleAsync(f => f.FoodID == foodId)).CatalogStatus = DomainRules.CatalogStatuses.Retired;
            await db.SaveChangesAsync();
            SavesWithMealOnly = 0;
        }

        /// <summary>Historical references to the meal: plan option or selected slot or food log, plus a favorite and a grocery item.</summary>
        public async Task UseMealAsync(Guid mealId, string use)
        {
            var slotId = Guid.NewGuid();
            await using var db = Context();
            db.MealSlots.Add(new MealSlot { SlotID = slotId, PlanDayID = Guid.NewGuid(), SlotType = "Lunch", SelectedMealID = use == "slot" ? mealId : null });
            if (use == "option") db.MealOptions.Add(new MealOption { SlotID = slotId, MealID = mealId });
            if (use == "log") db.FoodLogs.Add(new FoodLog { FoodLogID = Guid.NewGuid(), UserID = AdminId, MealID = mealId, ConsumedAt = Base, QuantityGrams = 300m });
            db.UserFavoriteMeals.Add(new UserFavoriteMeal { UserID = AdminId, MealID = mealId, SavedAt = Base });
            db.GroceryListItems.Add(new GroceryListItem { ItemID = Guid.NewGuid(), GroceryListID = Guid.NewGuid(), FoodID = Lentils, Name = "Lentils", QuantityGrams = 150m });
            await db.SaveChangesAsync();
        }

        public async Task<string> HistoryAsync()
        {
            await using var db = Context();
            return JsonSerializer.Serialize(new object[]
            {
                await db.MealSlots.AsNoTracking().OrderBy(x => x.SlotID).ToListAsync(),
                await db.MealOptions.AsNoTracking().OrderBy(x => x.SlotID).ToListAsync(),
                await db.FoodLogs.AsNoTracking().OrderBy(x => x.FoodLogID).ToListAsync(),
                await db.UserFavoriteMeals.AsNoTracking().OrderBy(x => x.MealID).ToListAsync(),
                await db.GroceryListItems.AsNoTracking().OrderBy(x => x.ItemID).ToListAsync(),
                await db.MealIngredients.AsNoTracking().OrderBy(x => x.FoodID).ToListAsync(),
            });
        }

        public async Task AssertNothingSavedAsync()
        {
            await using var db = Context();
            Assert.Equal(0, await db.Meals.CountAsync());
            Assert.Equal(0, await db.MealIngredients.CountAsync());
            Assert.Equal(0, await db.MealDietaryPreferences.CountAsync());
            Assert.Equal(0, await db.MealCuisines.CountAsync());
            Assert.Equal(0, await db.AdminAuditLog.CountAsync());
        }
    }
}
