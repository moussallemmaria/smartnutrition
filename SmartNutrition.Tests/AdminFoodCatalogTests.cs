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
/// FR-077 Part 9B System Administrator food catalog (in-memory; no database connection). The database-side rules
/// (RetiredAt set by the trigger, no deletion, no new references to retired foods) are in
/// Scripts/ApplyCatalogRetirement.sql and covered by CatalogRetirementSchemaTests.
/// </summary>
public sealed class AdminFoodCatalogTests
{
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static AdminFoodRequest Request(
        string? name = "Lentils, cooked",
        decimal? calories = 116m,
        decimal? protein = 9.02m,
        decimal? carbs = 20.13m,
        decimal? fat = 0.38m,
        IReadOnlyList<Guid>? allergens = null,
        bool omitAllergens = false) =>
        new()
        {
            Name = name,
            CaloriesPer100g = calories,
            ProteinPer100g = protein,
            CarbsPer100g = carbs,
            FatPer100g = fat,
            AllergenIds = omitAllergens ? null : allergens ?? [],
        };

    [Fact]
    public async Task Admin_creates_an_active_food_with_declared_allergens_and_one_audit_entry_in_one_commit()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().CreateAsync(world.Admin, Request("  Peanut   butter ", 588m, 25m, 20m, 50m, [world.Peanut]), default);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var food = result.Value!;
        Assert.Equal("Peanut   butter", food.Name);
        Assert.Equal(DomainRules.CatalogStatuses.Active, food.CatalogStatus);
        Assert.Null(food.RetiredAt);
        Assert.Equal(["Peanuts"], food.Allergens.Select(a => a.Name));
        Assert.Equal(1, world.Commits);

        await using var db = world.Context();
        var stored = await db.Foods.SingleAsync(f => f.FoodID == food.FoodId);
        Assert.Equal(588m, stored.CaloriesPer100g);
        Assert.Equal([world.Peanut], await db.FoodAllergens.Where(l => l.FoodID == food.FoodId).Select(l => l.AllergenID).ToListAsync());
        var entry = await db.AdminAuditLog.SingleAsync();
        Assert.Equal(AdminFoodCatalogService.Actions.Create, entry.Action);
        Assert.Equal(DomainRules.AdminAudit.Food, entry.ResourceType);
        Assert.Equal(food.FoodId.ToString("D"), entry.ResourceID);
        Assert.Equal(world.AdminId, entry.ActorUserID);
        Assert.Null(entry.BeforeValues);
        var after = JsonNode.Parse(entry.AfterValues!)!;
        Assert.Equal("Peanut   butter", (string?)after["Name"]);
        Assert.Equal(world.Peanut.ToString("D"), (string?)after["AllergenIds"]![0]);
        Assert.Equal(1, world.SavesWithFoodAndAudit);
        Assert.Equal(0, world.SavesWithFoodOnly);
    }

    [Fact]
    public async Task Creation_requires_allergens_to_be_declared_and_accepts_an_empty_list()
    {
        var world = await World.CreateAsync();

        var missing = await world.Service().CreateAsync(world.Admin, Request(omitAllergens: true), default);
        Assert.Equal(ClinicManagementOutcome.Invalid, missing.Outcome);
        Assert.Contains("allergenIds", missing.Errors!.Keys);

        var none = await world.Service().CreateAsync(world.Admin, Request(allergens: []), default);
        Assert.Equal(ClinicManagementOutcome.Ok, none.Outcome);
        Assert.Empty(none.Value!.Allergens);
    }

    [Theory]
    [InlineData("", 1, 1, 1, 1, "name")]
    [InlineData("   ", 1, 1, 1, 1, "name")]
    [InlineData("Bad\u0007name", 1, 1, 1, 1, "name")]
    [InlineData("Rice", -1, 1, 1, 1, "caloriesPer100g")]
    [InlineData("Rice", 1000000, 1, 1, 1, "caloriesPer100g")]
    [InlineData("Rice", 100.123, 1, 1, 1, "caloriesPer100g")]
    [InlineData("Rice", 100, 0.001, 0, 0, "proteinPer100g")]
    [InlineData("Rice", 100, 0, -0.5, 0, "carbsPer100g")]
    [InlineData("Rice", 100, 0, 0, -1, "fatPer100g")]
    public async Task Invalid_values_are_refused_with_the_field_and_nothing_is_saved(
        string name, double calories, double protein, double carbs, double fat, string field)
    {
        var world = await World.CreateAsync();

        var result = await world.Service().CreateAsync(world.Admin, Request(name, (decimal)calories, (decimal)protein, (decimal)carbs, (decimal)fat), default);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Contains(field, result.Errors!.Keys);
        await world.AssertNothingSavedAsync();
    }

    [Fact]
    public async Task Long_names_unknown_allergens_and_too_many_allergens_are_refused()
    {
        var world = await World.CreateAsync();

        Assert.Equal(ClinicManagementOutcome.Invalid, (await world.Service().CreateAsync(world.Admin, Request(new string('a', 161)), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Invalid, (await world.Service().CreateAsync(world.Admin, Request(allergens: [Guid.NewGuid()]), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Invalid, (await world.Service().CreateAsync(world.Admin, Request(allergens: [Guid.Empty]), default)).Outcome);
        var many = Enumerable.Range(0, AdminFoodCatalogService.MaxAllergens + 1).Select(_ => Guid.NewGuid()).ToList();
        Assert.Equal(ClinicManagementOutcome.Invalid, (await world.Service().CreateAsync(world.Admin, Request(allergens: many), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().CreateAsync(world.Admin, Request(new string('a', 160), calories: null, protein: null, carbs: null, fat: null), default)).Outcome);
    }

    [Fact]
    public async Task Only_schema_rules_apply_no_invented_nutrient_limits_or_unique_names()
    {
        // FR-077 and the business rules set no nutrient ceilings and no unique food names (Part 9C review).
        var world = await World.CreateAsync();

        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().CreateAsync(world.Admin, Request("x", 950m, 60m, 60m, 60m), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().CreateAsync(world.Admin, Request("Greek Yogurt", 999999.99m), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().CreateAsync(world.Admin, Request("greek yogurt"), default)).Outcome);
        await using var db = world.Context();
        Assert.Equal(3, await db.Foods.CountAsync());
    }

    [Theory]
    [InlineData(DomainRules.Roles.User, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Dietitian, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.ClinicAdmin, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Admin, DomainRules.AccountStatuses.Suspended)]
    public async Task Only_an_active_system_admin_can_list_or_change_the_catalog(string role, string status)
    {
        var world = await World.CreateAsync();
        var food = await world.AddFoodAsync("Hummus");
        var caller = AdminActor.ForTests(await world.AddUserAsync("Caller", role, status));
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListAsync(caller.UserId, null, null, null, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.CreateAsync(caller, Request("x"), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.UpdateAsync(caller, food, Request("Hummus 2"), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.RetireAsync(caller, food, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ReactivateAsync(caller, food, default)).Outcome);
        await world.AssertNothingSavedAsync(seededFoods: 1);
        await using var db = world.Context();
        Assert.Equal(DomainRules.CatalogStatuses.Active, (await db.Foods.SingleAsync()).CatalogStatus);
    }

    [Fact]
    public async Task Edit_updates_values_replaces_allergens_only_when_sent_and_audits_before_and_after()
    {
        var world = await World.CreateAsync();
        var food = (await world.Service().CreateAsync(world.Admin, Request("Tahini", 595m, 17m, 21m, 54m, [world.Sesame]), default)).Value!;

        var kept = await world.Service().UpdateAsync(world.Admin, food.FoodId, Request("Tahini paste", 590m, 17m, 21m, 53m, omitAllergens: true), default);
        Assert.Equal(ClinicManagementOutcome.Ok, kept.Outcome);
        Assert.Equal("Tahini paste", kept.Value!.Name);
        Assert.Equal(["Sesame"], kept.Value.Allergens.Select(a => a.Name));

        var replaced = await world.Service().UpdateAsync(world.Admin, food.FoodId, Request("Tahini paste", 590m, 17m, 21m, 53m, [world.Peanut]), default);
        Assert.Equal(["Peanuts"], replaced.Value!.Allergens.Select(a => a.Name));

        await using var db = world.Context();
        var updates = await db.AdminAuditLog.Where(e => e.Action == AdminFoodCatalogService.Actions.Update).OrderBy(e => e.AuditEntryID).ToListAsync();
        Assert.Equal(2, updates.Count);
        var withAllergenChange = updates.Single(e => e.AfterValues!.Contains(world.Peanut.ToString("D"), StringComparison.Ordinal));
        Assert.Contains(world.Sesame.ToString("D"), withAllergenChange.BeforeValues!, StringComparison.Ordinal);
        Assert.Contains("\"Name\":\"Tahini paste\"", withAllergenChange.BeforeValues!, StringComparison.Ordinal);
        Assert.Equal(1, await db.Foods.CountAsync());
    }

    [Fact]
    public async Task Retiring_keeps_the_food_and_its_allergens_and_only_the_status_is_sent()
    {
        var world = await World.CreateAsync();
        var food = (await world.Service().CreateAsync(world.Admin, Request("Shrimp", allergens: [world.Shellfish]), default)).Value!;

        var retired = await world.Service().RetireAsync(world.Admin, food.FoodId, default);

        Assert.Equal(ClinicManagementOutcome.Ok, retired.Outcome);
        Assert.Equal(DomainRules.CatalogStatuses.Retired, retired.Value!.CatalogStatus);
        // RetiredAt comes from the database trigger only; the in-memory provider has none, so the service never sets it.
        Assert.Null(retired.Value.RetiredAt);
        Assert.Equal(["Shellfish"], retired.Value.Allergens.Select(a => a.Name));

        await using var db = world.Context();
        Assert.Equal(DomainRules.CatalogStatuses.Retired, (await db.Foods.SingleAsync()).CatalogStatus);
        Assert.Single(await db.FoodAllergens.ToListAsync());
        var entry = await db.AdminAuditLog.SingleAsync(e => e.Action == AdminFoodCatalogService.Actions.Retire);
        Assert.Equal("{\"CatalogStatus\":\"Active\"}", entry.BeforeValues);
        Assert.Equal("{\"CatalogStatus\":\"Retired\"}", entry.AfterValues);
    }

    [Fact]
    public async Task Retire_and_reactivate_refuse_repeats_unknown_foods_and_edits_of_retired_foods()
    {
        var world = await World.CreateAsync();
        var food = await world.AddFoodAsync("Okra");
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.ReactivateAsync(world.Admin, food, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.RetireAsync(world.Admin, food, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.RetireAsync(world.Admin, food, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.UpdateAsync(world.Admin, food, Request("Okra 2"), default)).Outcome);
        var reactivated = await service.ReactivateAsync(world.Admin, food, default);
        Assert.Equal(DomainRules.CatalogStatuses.Active, reactivated.Value!.CatalogStatus);
        Assert.Null(reactivated.Value.RetiredAt);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.RetireAsync(world.Admin, Guid.NewGuid(), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.UpdateAsync(world.Admin, Guid.Empty, Request("Okra 3"), default)).Outcome);

        await using var db = world.Context();
        Assert.Equal(
            [AdminFoodCatalogService.Actions.Retire, AdminFoodCatalogService.Actions.Reactivate],
            (await db.AdminAuditLog.ToListAsync()).OrderBy(e => e.Action == AdminFoodCatalogService.Actions.Reactivate).Select(e => e.Action));
    }

    public static TheoryData<Func<Exception>> AuditFailures => new()
    {
        () => new DbUpdateException("refused", new PostgresException("admin_audit_log_requires_system_administrator", "ERROR", "ERROR", "P0001")),
        () => new NpgsqlException("down"),
    };

    [Theory]
    [MemberData(nameof(AuditFailures))]
    public async Task When_the_audit_entry_cannot_be_saved_nothing_is_kept(Func<Exception> failure)
    {
        var world = await World.CreateAsync();
        var food = await world.AddFoodAsync("Bulgur");
        world.FailAudit = () => throw failure();
        var service = world.Service();

        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.CreateAsync(world.Admin, Request("Freekeh"), default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.UpdateAsync(world.Admin, food, Request("Bulgur fine"), default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.RetireAsync(world.Admin, food, default)).Outcome);

        Assert.Equal(0, world.Commits);
        await world.AssertNothingSavedAsync(seededFoods: 1);
        await using var db = world.Context();
        var stored = await db.Foods.SingleAsync();
        Assert.Equal("Bulgur", stored.Name);
        Assert.Equal(DomainRules.CatalogStatuses.Active, stored.CatalogStatus);
    }

    [Fact]
    public async Task List_searches_filters_by_status_and_pages_in_name_order()
    {
        var world = await World.CreateAsync();
        foreach (var name in new[] { "Apple", "Apricot", "Banana", "Pineapple" })
        {
            await world.AddFoodAsync(name);
        }

        var banana = (await world.Service().ListAsync(world.AdminId, "BAN", null, null, null, default)).Value!.Items.Single();
        await world.Service().RetireAsync(world.Admin, banana.FoodId, default);

        var apples = (await world.Service().ListAsync(world.AdminId, " apple ", null, null, null, default)).Value!;
        Assert.Equal(["Apple", "Pineapple"], apples.Items.Select(i => i.Name));
        Assert.Equal(["Banana"], (await world.Service().ListAsync(world.AdminId, null, "retired", null, null, default)).Value!.Items.Select(i => i.Name));
        var page = (await world.Service().ListAsync(world.AdminId, null, "Active", 2, 2, default)).Value!;
        Assert.Equal(["Pineapple"], page.Items.Select(i => i.Name));
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.TotalPages);

        foreach (var (search, status, number, size, field) in new (string?, string?, int?, int?, string)[]
        {
            (new string('a', 101), null, null, null, "search"), ("a\u0001", null, null, null, "search"), (null, "Deleted", null, null, "status"),
            (null, null, 0, null, "page"), (null, null, null, 101, "pageSize"),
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
        var clinicAdmin = await world.AddUserAsync("Manager", DomainRules.Roles.ClinicAdmin);

        var created = Assert.IsType<ObjectResult>(await world.Controller(Principal(world.AdminId)).Create(Request("Zaatar"), default));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var food = Assert.IsType<AdminFoodSummary>(created.Value);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Reactivate(food.FoodId, default)).StatusCode);
        var invalid = Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Create(Request(""), default));
        Assert.Equal(StatusCodes.Status400BadRequest, invalid.StatusCode);
        Assert.IsType<ValidationProblemDetails>(invalid.Value);

        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Retire(food.FoodId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Reactivate(food.FoodId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Update(food.FoodId, Request("Zaatar mix"), default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).List("zaatar", null, null, null, default)).StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Retire(Guid.NewGuid(), default)).StatusCode);

        // A Clinic Admin whose token claims Admin is still refused: only the stored role counts.
        var spoofed = world.Controller(Principal(clinicAdmin, claimedRole: DomainRules.Roles.Admin));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(await spoofed.Retire(food.FoodId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(await spoofed.List(null, null, null, null, default)).StatusCode);

        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).Retire(food.FoodId, default));
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, world.AdminId.ToString())], "Cookies"));
        Assert.IsType<UnauthorizedResult>(await world.Controller(forged).Create(Request("Forged"), default));
    }

    [Fact]
    public void Requests_refuse_client_supplied_status_actor_or_timestamps()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        foreach (var extra in new[] { "\"catalogStatus\":\"Retired\"", "\"retiredAt\":\"2026-01-01T00:00:00Z\"", "\"actorUserId\":\"" + Guid.NewGuid() + "\"", "\"role\":\"Admin\"", "\"foodId\":\"" + Guid.NewGuid() + "\"" })
        {
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminFoodRequest>("{\"name\":\"Rice\"," + extra + "}", options));
        }

        Assert.Equal(
            ["Name", "CaloriesPer100g", "ProteinPer100g", "CarbsPer100g", "FatPer100g", "AllergenIds"],
            typeof(AdminFoodRequest).GetProperties().Select(p => p.Name));
    }

    [Fact]
    public void Controller_has_no_delete_endpoint_and_is_registered()
    {
        var methods = typeof(AdminFoodsController).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.DoesNotContain(methods, m => m.GetCustomAttributes<HttpDeleteAttribute>().Any());
        Assert.Equal("api/admin/foods", typeof(AdminFoodsController).GetCustomAttribute<RouteAttribute>()!.Template);
        Assert.Equal("{foodId:guid}/retire", typeof(AdminFoodsController).GetMethod(nameof(AdminFoodsController.Retire))!.GetCustomAttribute<HttpPostAttribute>()!.Template);
        Assert.Equal("{foodId:guid}/reactivate", typeof(AdminFoodsController).GetMethod(nameof(AdminFoodsController.Reactivate))!.GetCustomAttribute<HttpPostAttribute>()!.Template);
        Assert.Equal("{foodId:guid}", typeof(AdminFoodsController).GetMethod(nameof(AdminFoodsController.Update))!.GetCustomAttribute<HttpPutAttribute>()!.Template);
        Assert.Contains("builder.Services.AddScoped<SmartNutrition.Admin.AdminFoodCatalogService>();", File.ReadAllText(Find("Program.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Service_never_deletes_foods_never_sets_retirement_time_and_locks_the_row()
    {
        var code = File.ReadAllText(Find(Path.Combine("Admin", "AdminFoodCatalogService.cs")));

        Assert.DoesNotMatch(new Regex(@"Foods\.(Remove|RemoveRange)|ExecuteDelete|DELETE\s+FROM"), code);
        Assert.DoesNotMatch(new Regex(@"\.RetiredAt\s*=(?!=)"), code);
        Assert.Contains("FOR UPDATE", code, StringComparison.Ordinal);
        Assert.True(code.IndexOf("IsActiveAdminAsync(db, actor.UserId", StringComparison.Ordinal) < code.IndexOf("FOR UPDATE", StringComparison.Ordinal));
        Assert.Matches(DomainRules.AdminAudit.ActionPattern, AdminFoodCatalogService.Actions.Create);
        Assert.Matches(DomainRules.AdminAudit.ActionPattern, AdminFoodCatalogService.Actions.Reactivate);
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

    /// <summary>Counts saves and throws when an audit entry is being saved, if asked to (the database refusing it).</summary>
    private sealed class SaveObserver(World world) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            var food = tracker.Entries<Food>().Any(entry => entry.State is EntityState.Added or EntityState.Modified);
            var audit = tracker.Entries<AdminAuditEntry>().Any(entry => entry.State == EntityState.Added);
            if (audit && world.FailAudit is { } fail)
            {
                fail();
            }

            if (food && audit) world.SavesWithFoodAndAudit++;
            else if (food) world.SavesWithFoodOnly++;
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-food-catalog-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();
        public AdminActor Admin => AdminActor.ForTests(AdminId);
        public Guid Peanut { get; } = Guid.NewGuid();
        public Guid Sesame { get; } = Guid.NewGuid();
        public Guid Shellfish { get; } = Guid.NewGuid();
        public Action? FailAudit { get; set; }
        public int SavesWithFoodAndAudit { get; set; }
        public int SavesWithFoodOnly { get; set; }
        public int Commits { get; private set; }

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync("Admin Person", DomainRules.Roles.Admin, id: world.AdminId);
            await using var db = world.Context();
            db.Allergens.AddRange(
                new Allergen { AllergenID = world.Peanut, Name = "Peanuts" },
                new Allergen { AllergenID = world.Sesame, Name = "Sesame" },
                new Allergen { AllergenID = world.Shellfish, Name = "Shellfish" });
            await db.SaveChangesAsync();
            world.SavesWithFoodOnly = 0;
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

        public AdminFoodCatalogService Service() => new(this, new AdminAuditService(this, TimeProvider.System));

        public AdminFoodsController Controller(ClaimsPrincipal user) =>
            new(Service(), NullLogger<AdminFoodsController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
                ProblemDetailsFactory = new SimpleProblemDetailsFactory(),
            };

        public async Task<Guid> AddUserAsync(string name, string role, string status = DomainRules.AccountStatuses.Active, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = userId, FullName = name, Email = $"{userId:N}@fr077.test", Role = role, CreatedAt = Base, AccountStatus = status });
            await db.SaveChangesAsync();
            return userId;
        }

        public async Task<Guid> AddFoodAsync(string name)
        {
            var foodId = Guid.NewGuid();
            await using var db = Context();
            db.Foods.Add(new Food { FoodID = foodId, Name = name, CaloriesPer100g = 100m });
            await db.SaveChangesAsync();
            SavesWithFoodOnly = 0;
            return foodId;
        }

        public async Task AssertNothingSavedAsync(int seededFoods = 0)
        {
            await using var db = Context();
            Assert.Equal(seededFoods, await db.Foods.CountAsync());
            Assert.Equal(0, await db.FoodAllergens.CountAsync());
            Assert.Equal(0, await db.AdminAuditLog.CountAsync());
        }
    }
}
