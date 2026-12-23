using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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
/// FR-077 Part 9E System Administrator restaurant catalog (in-memory; no database connection). The database-side rules
/// (RetiredAt set by the trigger, no deletion, no new offers of a retired restaurant's dishes) are in
/// Scripts/ApplyCatalogRetirement.sql and covered by CatalogRetirementSchemaTests.
/// </summary>
public sealed class AdminRestaurantCatalogTests
{
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static AdminRestaurantRequest Request(string? name = "Cedar Grill", string? location = "Hamra Street, Beirut") =>
        new() { Name = name, Location = location };

    [Fact]
    public async Task Admin_creates_an_active_restaurant_with_one_audit_entry_in_one_commit()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().CreateAsync(world.Admin, Request("  Cedar   Grill ", "  Hamra Street  "), default);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var restaurant = result.Value!;
        Assert.Equal("Cedar   Grill", restaurant.Name);
        Assert.Equal("Hamra Street", restaurant.Location);
        Assert.Null(restaurant.ExternalReference);
        Assert.Equal(DomainRules.CatalogStatuses.Active, restaurant.CatalogStatus);
        Assert.Null(restaurant.RetiredAt);
        Assert.Equal(0, restaurant.DishCount);
        Assert.Equal(1, world.Commits);

        await using var db = world.Context();
        Assert.Equal("Hamra Street", (await db.Restaurants.SingleAsync()).Location);
        var entry = await db.AdminAuditLog.SingleAsync();
        Assert.Equal(AdminRestaurantCatalogService.Actions.Create, entry.Action);
        Assert.Equal(DomainRules.AdminAudit.Restaurant, entry.ResourceType);
        Assert.Equal(restaurant.RestaurantId.ToString("D"), entry.ResourceID);
        Assert.Equal(world.AdminId, entry.ActorUserID);
        Assert.Null(entry.BeforeValues);
        var after = JsonNode.Parse(entry.AfterValues!)!;
        Assert.Equal("Cedar   Grill", (string?)after["Name"]);
        Assert.Equal(12, (int)after["LocationLength"]!);
        Assert.Equal(Sha256("Hamra Street"), (string?)after["LocationSha256"]);
        Assert.Equal(1, world.SavesWithRestaurantAndAudit);
        Assert.Equal(0, world.SavesWithRestaurantOnly);
    }

    [Theory]
    [InlineData("", "x", "name")]
    [InlineData("   ", "x", "name")]
    [InlineData("Bad\u0007name", "x", "name")]
    [InlineData("Cedar", "Line\u0000break", "location")]
    [InlineData("Cedar", "Line\nbreak", "location")]
    public async Task Invalid_values_are_refused_with_the_field_and_nothing_is_saved(string name, string location, string field)
    {
        var world = await World.CreateAsync();

        var result = await world.Service().CreateAsync(world.Admin, Request(name, location), default);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Contains(field, result.Errors!.Keys);
        await world.AssertNothingSavedAsync();
    }

    [Fact]
    public async Task Only_schema_rules_apply_names_up_to_160_optional_location_and_no_unique_names()
    {
        var world = await World.CreateAsync();
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Invalid, (await service.CreateAsync(world.Admin, Request(new string('a', 161)), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Invalid, (await service.CreateAsync(world.Admin, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.CreateAsync(world.Admin, Request(new string('a', 160)), default)).Outcome);
        var noLocation = await service.CreateAsync(world.Admin, Request("Cedar Grill", "   "), default);
        Assert.Null(noLocation.Value!.Location);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.CreateAsync(world.Admin, Request("cedar grill"), default)).Outcome);

        // Location is unbounded text: a long one is kept whole, and the audit entry stays small (length and hash only).
        var longLocation = new string('L', 20000);
        var stored = await service.CreateAsync(world.Admin, Request("Long Address", longLocation), default);
        Assert.Equal(longLocation, stored.Value!.Location);

        await using var db = world.Context();
        Assert.Equal(4, await db.Restaurants.CountAsync());
        Assert.All(await db.AdminAuditLog.ToListAsync(), entry => Assert.True(Encoding.UTF8.GetByteCount(entry.AfterValues!) < 500));
    }

    [Theory]
    [InlineData(DomainRules.Roles.User, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Dietitian, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.ClinicAdmin, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Admin, DomainRules.AccountStatuses.Suspended)]
    public async Task Only_an_active_system_admin_can_list_or_change_restaurants(string role, string status)
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Falafel House");
        var caller = AdminActor.ForTests(await world.AddUserAsync("Caller", role, status));
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListAsync(caller.UserId, null, null, null, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.CreateAsync(caller, Request("x"), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.UpdateAsync(caller, restaurant, Request("Falafel House 2"), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.RetireAsync(caller, restaurant, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ReactivateAsync(caller, restaurant, default)).Outcome);
        // The role is checked first: invalid input from a non-admin is still Forbidden.
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.CreateAsync(caller, Request(""), default)).Outcome);
        await world.AssertNothingSavedAsync(seededRestaurants: 1);
        await using var db = world.Context();
        Assert.Equal(DomainRules.CatalogStatuses.Active, (await db.Restaurants.SingleAsync()).CatalogStatus);
    }

    [Fact]
    public async Task Edit_updates_name_and_location_keeps_the_import_reference_and_audits_before_and_after()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Zaatar Corner", location: "Old address", externalReference: "osm:node/42");

        var edited = await world.Service().UpdateAsync(world.Admin, restaurant, Request("Zaatar Corner Cafe", null), default);

        Assert.Equal(ClinicManagementOutcome.Ok, edited.Outcome);
        Assert.Equal("Zaatar Corner Cafe", edited.Value!.Name);
        Assert.Null(edited.Value.Location);
        Assert.Equal("osm:node/42", edited.Value.ExternalReference);

        await using var db = world.Context();
        var stored = await db.Restaurants.SingleAsync();
        Assert.Equal("osm:node/42", stored.ExternalReference);
        Assert.Equal(DomainRules.CatalogStatuses.Active, stored.CatalogStatus);
        var entry = await db.AdminAuditLog.SingleAsync();
        Assert.Equal(AdminRestaurantCatalogService.Actions.Update, entry.Action);
        var before = JsonNode.Parse(entry.BeforeValues!)!;
        Assert.Equal("Zaatar Corner", (string?)before["Name"]);
        Assert.Equal(Sha256("Old address"), (string?)before["LocationSha256"]);
        var after = JsonNode.Parse(entry.AfterValues!)!;
        Assert.Equal("Zaatar Corner Cafe", (string?)after["Name"]);
        Assert.Equal(0, (int)after["LocationLength"]!);
        Assert.Null(after["LocationSha256"]);
    }

    [Fact]
    public async Task Retiring_keeps_the_restaurant_and_every_dish_unchanged_and_only_the_status_is_sent()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Shawarma Spot");
        var active = await world.AddDishAsync(restaurant, "Chicken shawarma");
        var retiredDish = await world.AddDishAsync(restaurant, "Old special", DomainRules.CatalogStatuses.Retired);

        var retired = await world.Service().RetireAsync(world.Admin, restaurant, default);

        Assert.Equal(ClinicManagementOutcome.Ok, retired.Outcome);
        Assert.Equal(DomainRules.CatalogStatuses.Retired, retired.Value!.CatalogStatus);
        // RetiredAt comes from the database trigger only; the in-memory provider has none, so the service never sets it.
        Assert.Null(retired.Value.RetiredAt);
        Assert.Equal(2, retired.Value.DishCount);

        await using (var db = world.Context())
        {
            Assert.Equal(DomainRules.CatalogStatuses.Retired, (await db.Restaurants.SingleAsync()).CatalogStatus);
            var dishes = await db.RestaurantDishes.OrderBy(d => d.Name).ToListAsync();
            Assert.Equal(2, dishes.Count);
            Assert.Equal(DomainRules.CatalogStatuses.Active, dishes.Single(d => d.DishID == active).CatalogStatus);
            Assert.Equal(DomainRules.CatalogStatuses.Retired, dishes.Single(d => d.DishID == retiredDish).CatalogStatus);
            Assert.All(dishes, d => Assert.Equal(Base, d.LastUpdatedAt));
            // Its dishes are no longer offered (Part 9D), while the rows stay for history.
            Assert.Empty(await CatalogAvailability.OfferableDishes(db).ToListAsync());
            var entry = await db.AdminAuditLog.SingleAsync(e => e.Action == AdminRestaurantCatalogService.Actions.Retire);
            Assert.Equal("{\"CatalogStatus\":\"Active\"}", entry.BeforeValues);
            Assert.Equal("{\"CatalogStatus\":\"Retired\"}", entry.AfterValues);
        }

        // Reactivation makes only its still-active dishes offerable again; dish statuses are never changed here.
        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().ReactivateAsync(world.Admin, restaurant, default)).Outcome);
        await using (var db = world.Context())
        {
            Assert.Equal([active], await CatalogAvailability.OfferableDishes(db).Select(d => d.DishID).ToListAsync());
            Assert.Equal(DomainRules.CatalogStatuses.Retired, (await db.RestaurantDishes.SingleAsync(d => d.DishID == retiredDish)).CatalogStatus);
        }
    }

    [Fact]
    public async Task A_retired_restaurant_cannot_be_edited_or_made_available_except_by_reactivation()
    {
        var world = await World.CreateAsync();
        var restaurant = await world.AddRestaurantAsync("Manousheh Bakery");
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.ReactivateAsync(world.Admin, restaurant, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.RetireAsync(world.Admin, restaurant, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.RetireAsync(world.Admin, restaurant, default)).Outcome);
        var edit = await service.UpdateAsync(world.Admin, restaurant, Request("Manousheh Bakery 2"), default);
        Assert.Equal(ClinicManagementOutcome.Conflict, edit.Outcome);
        Assert.Equal(AdminRestaurantCatalogService.Messages.RetiredEdit, edit.Message);
        await using (var db = world.Context())
        {
            var stored = await db.Restaurants.SingleAsync();
            Assert.Equal("Manousheh Bakery", stored.Name);
            Assert.Equal(DomainRules.CatalogStatuses.Retired, stored.CatalogStatus);
        }

        var reactivated = await service.ReactivateAsync(world.Admin, restaurant, default);
        Assert.Equal(DomainRules.CatalogStatuses.Active, reactivated.Value!.CatalogStatus);
        Assert.Null(reactivated.Value.RetiredAt);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.UpdateAsync(world.Admin, restaurant, Request("Manousheh Bakery 2"), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.RetireAsync(world.Admin, Guid.NewGuid(), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.UpdateAsync(world.Admin, Guid.Empty, Request("x"), default)).Outcome);

        await using var check = world.Context();
        // Refused attempts leave no audit entry; each of the three accepted changes leaves exactly one.
        Assert.Equal(
            new[] { AdminRestaurantCatalogService.Actions.Reactivate, AdminRestaurantCatalogService.Actions.Retire, AdminRestaurantCatalogService.Actions.Update }.Order(StringComparer.Ordinal),
            (await check.AdminAuditLog.Select(e => e.Action).ToListAsync()).Order(StringComparer.Ordinal));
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
        var restaurant = await world.AddRestaurantAsync("Kebab Place");
        world.FailAudit = () => throw failure();
        var service = world.Service();

        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.CreateAsync(world.Admin, Request("New Place"), default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.UpdateAsync(world.Admin, restaurant, Request("Kebab Place 2"), default)).Outcome);
        Assert.NotEqual(ClinicManagementOutcome.Ok, (await service.RetireAsync(world.Admin, restaurant, default)).Outcome);

        Assert.Equal(0, world.Commits);
        await world.AssertNothingSavedAsync(seededRestaurants: 1);
        await using var db = world.Context();
        var stored = await db.Restaurants.SingleAsync();
        Assert.Equal("Kebab Place", stored.Name);
        Assert.Equal(DomainRules.CatalogStatuses.Active, stored.CatalogStatus);
    }

    [Fact]
    public async Task List_searches_name_and_location_filters_by_status_pages_in_name_order_and_counts_dishes()
    {
        var world = await World.CreateAsync();
        var apple = await world.AddRestaurantAsync("Apple Bistro", location: "Achrafieh");
        await world.AddRestaurantAsync("Apricot Cafe", location: "Hamra");
        await world.AddRestaurantAsync("Banana Bar", location: "Byblos");
        await world.AddRestaurantAsync("Pineapple Diner", location: null);
        await world.AddDishAsync(apple, "Salad");
        await world.AddDishAsync(apple, "Soup", DomainRules.CatalogStatuses.Retired);

        var banana = (await world.Service().ListAsync(world.AdminId, "BAN", null, null, null, default)).Value!.Items.Single();
        await world.Service().RetireAsync(world.Admin, banana.RestaurantId, default);

        var apples = (await world.Service().ListAsync(world.AdminId, " apple ", null, null, null, default)).Value!;
        Assert.Equal(["Apple Bistro", "Pineapple Diner"], apples.Items.Select(i => i.Name));
        Assert.Equal(2, apples.Items[0].DishCount);
        Assert.Equal(["Apricot Cafe"], (await world.Service().ListAsync(world.AdminId, "hamra", null, null, null, default)).Value!.Items.Select(i => i.Name));
        var retired = (await world.Service().ListAsync(world.AdminId, null, "retired", null, null, default)).Value!.Items.Single();
        Assert.Equal("Banana Bar", retired.Name);
        Assert.Equal(DomainRules.CatalogStatuses.Retired, retired.CatalogStatus);
        var page = (await world.Service().ListAsync(world.AdminId, null, "Active", 2, 2, default)).Value!;
        Assert.Equal(["Pineapple Diner"], page.Items.Select(i => i.Name));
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

        var created = Assert.IsType<ObjectResult>(await world.Controller(Principal(world.AdminId)).Create(Request("Tabbouleh Hub"), default));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var restaurant = Assert.IsType<AdminRestaurantSummary>(created.Value);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Reactivate(restaurant.RestaurantId, default)).StatusCode);
        var invalid = Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Create(Request(""), default));
        Assert.Equal(StatusCodes.Status400BadRequest, invalid.StatusCode);
        Assert.IsType<ValidationProblemDetails>(invalid.Value);

        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Retire(restaurant.RestaurantId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Update(restaurant.RestaurantId, Request("Renamed"), default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Reactivate(restaurant.RestaurantId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Update(restaurant.RestaurantId, Request("Tabbouleh House"), default)).StatusCode);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).List("tabbouleh", null, null, null, default)).StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Retire(Guid.NewGuid(), default)).StatusCode);

        // A Clinic Admin whose token claims Admin is still refused: only the stored role counts.
        var spoofed = world.Controller(Principal(clinicAdmin, claimedRole: DomainRules.Roles.Admin));
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(await spoofed.Retire(restaurant.RestaurantId, default)).StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(await spoofed.List(null, null, null, null, default)).StatusCode);

        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).Retire(restaurant.RestaurantId, default));
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, world.AdminId.ToString())], "Cookies"));
        Assert.IsType<UnauthorizedResult>(await world.Controller(forged).Create(Request("Forged"), default));
    }

    [Fact]
    public void Requests_refuse_client_supplied_status_actor_timestamps_or_import_reference()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        foreach (var extra in new[]
        {
            "\"catalogStatus\":\"Active\"", "\"retiredAt\":null", "\"actorUserId\":\"" + Guid.NewGuid() + "\"", "\"role\":\"Admin\"",
            "\"restaurantId\":\"" + Guid.NewGuid() + "\"", "\"externalReference\":\"osm:node/1\"",
        })
        {
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminRestaurantRequest>("{\"name\":\"Cedar\"," + extra + "}", options));
        }

        Assert.Equal(["Name", "Location"], typeof(AdminRestaurantRequest).GetProperties().Select(p => p.Name));
    }

    [Fact]
    public void Controller_has_no_delete_endpoint_and_is_registered()
    {
        var methods = typeof(AdminRestaurantsController).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.DoesNotContain(methods, m => m.GetCustomAttributes<HttpDeleteAttribute>().Any());
        Assert.Equal("api/admin/restaurants", typeof(AdminRestaurantsController).GetCustomAttribute<RouteAttribute>()!.Template);
        Assert.NotNull(typeof(AdminRestaurantsController).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>());
        Assert.Equal("{restaurantId:guid}/retire", typeof(AdminRestaurantsController).GetMethod(nameof(AdminRestaurantsController.Retire))!.GetCustomAttribute<HttpPostAttribute>()!.Template);
        Assert.Equal("{restaurantId:guid}/reactivate", typeof(AdminRestaurantsController).GetMethod(nameof(AdminRestaurantsController.Reactivate))!.GetCustomAttribute<HttpPostAttribute>()!.Template);
        Assert.Equal("{restaurantId:guid}", typeof(AdminRestaurantsController).GetMethod(nameof(AdminRestaurantsController.Update))!.GetCustomAttribute<HttpPutAttribute>()!.Template);
        Assert.Contains("builder.Services.AddScoped<SmartNutrition.Admin.AdminRestaurantCatalogService>();", File.ReadAllText(Find("Program.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Service_never_deletes_never_touches_dishes_never_sets_retirement_time_and_locks_the_row()
    {
        var code = File.ReadAllText(Find(Path.Combine("Admin", "AdminRestaurantCatalogService.cs")));

        Assert.DoesNotMatch(new Regex(@"\.(Remove|RemoveRange)\(|ExecuteDelete|ExecuteUpdate|DELETE\s+FROM"), code);
        Assert.DoesNotMatch(new Regex(@"\.RetiredAt\s*=(?!=)"), code);
        Assert.DoesNotMatch(new Regex(@"\.ExternalReference\s*=(?!=)"), code);
        // Dishes are only read (counted), never tracked or changed.
        Assert.Matches(new Regex(@"RestaurantDishes\.AsNoTracking\(\)"), code);
        Assert.Single(Regex.Matches(code, @"RestaurantDishes"));
        Assert.Contains("FOR UPDATE", code, StringComparison.Ordinal);
        Assert.True(code.IndexOf("IsActiveAdminAsync(db, actor.UserId", StringComparison.Ordinal) < code.IndexOf("FOR UPDATE", StringComparison.Ordinal));
        foreach (var action in new[] { AdminRestaurantCatalogService.Actions.Create, AdminRestaurantCatalogService.Actions.Update, AdminRestaurantCatalogService.Actions.Retire, AdminRestaurantCatalogService.Actions.Reactivate })
        {
            Assert.Matches(DomainRules.AdminAudit.ActionPattern, action);
        }
    }

    private static string Sha256(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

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
            var restaurant = tracker.Entries<Restaurant>().Any(entry => entry.State is EntityState.Added or EntityState.Modified);
            var audit = tracker.Entries<AdminAuditEntry>().Any(entry => entry.State == EntityState.Added);
            if (audit && world.FailAudit is { } fail)
            {
                fail();
            }

            if (restaurant && audit) world.SavesWithRestaurantAndAudit++;
            else if (restaurant) world.SavesWithRestaurantOnly++;
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-restaurant-catalog-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();
        public AdminActor Admin => AdminActor.ForTests(AdminId);
        public Action? FailAudit { get; set; }
        public int SavesWithRestaurantAndAudit { get; set; }
        public int SavesWithRestaurantOnly { get; set; }
        public int Commits { get; private set; }

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync("Admin Person", DomainRules.Roles.Admin, id: world.AdminId);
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

        public AdminRestaurantCatalogService Service() => new(this, new AdminAuditService(this, TimeProvider.System));

        public AdminRestaurantsController Controller(ClaimsPrincipal user) =>
            new(Service(), NullLogger<AdminRestaurantsController>.Instance)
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

        public async Task<Guid> AddRestaurantAsync(string name, string? location = "Beirut", string? externalReference = null)
        {
            var restaurantId = Guid.NewGuid();
            await using var db = Context();
            db.Restaurants.Add(new Restaurant { RestaurantID = restaurantId, Name = name, Location = location, ExternalReference = externalReference });
            await db.SaveChangesAsync();
            SavesWithRestaurantOnly = 0;
            return restaurantId;
        }

        public async Task<Guid> AddDishAsync(Guid restaurantId, string name, string status = DomainRules.CatalogStatuses.Active)
        {
            var dishId = Guid.NewGuid();
            await using var db = Context();
            db.RestaurantDishes.Add(new RestaurantDish
            {
                DishID = dishId,
                RestaurantID = restaurantId,
                Name = name,
                EstimatedCalories = 400m,
                LastUpdatedAt = Base,
                CatalogStatus = status,
                RetiredAt = status == DomainRules.CatalogStatuses.Retired ? Base : null,
            });
            await db.SaveChangesAsync();
            return dishId;
        }

        public async Task AssertNothingSavedAsync(int seededRestaurants = 0)
        {
            await using var db = Context();
            Assert.Equal(seededRestaurants, await db.Restaurants.CountAsync());
            Assert.Equal(0, await db.AdminAuditLog.CountAsync());
        }
    }
}
