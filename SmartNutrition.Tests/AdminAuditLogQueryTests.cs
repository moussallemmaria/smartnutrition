using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 13: read-only audit log viewing (in-memory; no database connection).</summary>
public sealed class AdminAuditLogQueryTests
{
    private static readonly DateTime Day1 = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Admin_sees_newest_first_paged_with_actor_name_and_field_names_but_never_values()
    {
        var world = await World.CreateAsync();
        for (var i = 0; i < 3; i++)
        {
            await world.AddEntryAsync(world.AdminId, "catalog.food.update", DomainRules.AdminAudit.Food, "food-" + i, Day1.AddHours(i),
                before: """{"Name":"Old secretless value","FatPer100g":1}""", after: """{"Name":"Visible-only-to-db","FatPer100g":2}""");
        }

        var result = await world.Service().ListAsync(world.AdminId, new AdminAuditLogFilter(PageSize: 2), default);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var page = result.Value!;
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
        Assert.Equal(["food-2", "food-1"], page.Items.Select(item => item.ResourceId));
        var first = page.Items[0];
        Assert.Equal("Admin Person", first.ActorName);
        Assert.Equal(world.AdminId, first.ActorUserId);
        Assert.Equal(["FatPer100g", "Name"], first.ChangedFields);
        Assert.Equal(DateTimeKind.Utc, first.OccurredAt.Kind);

        var json = JsonSerializer.Serialize(page, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("Visible-only-to-db", json);
        Assert.DoesNotContain("Old secretless value", json);
        Assert.DoesNotContain("@fr077.test", json); // no actor email
        Assert.DoesNotContain("beforeValues", json, StringComparison.OrdinalIgnoreCase);

        var second = await world.Service().ListAsync(world.AdminId, new AdminAuditLogFilter(Page: 2, PageSize: 2), default);
        Assert.Equal(["food-0"], second.Value!.Items.Select(item => item.ResourceId));
        await world.AssertEntriesUnchangedAsync(3);
    }

    [Fact]
    public async Task Filters_by_action_resource_type_resource_actor_and_inclusive_utc_days()
    {
        var world = await World.CreateAsync();
        var other = await world.AddUserAsync("Second Admin", DomainRules.Roles.Admin);
        await world.AddEntryAsync(world.AdminId, "catalog.food.retire", DomainRules.AdminAudit.Food, "f1", Day1);
        await world.AddEntryAsync(other, "catalog.meal.update", DomainRules.AdminAudit.Meal, "m1", Day1.AddDays(1).AddHours(14));
        await world.AddEntryAsync(other, "catalog.food.retire", DomainRules.AdminAudit.Food, "f2", Day1.AddDays(3));

        async Task<string[]> Ids(AdminAuditLogFilter filter) =>
            (await world.Service().ListAsync(world.AdminId, filter, default)).Value!.Items.Select(item => item.ResourceId!).ToArray();

        Assert.Equal(["f2", "f1"], await Ids(new AdminAuditLogFilter(Action: "catalog.food.retire")));
        Assert.Equal(["m1"], await Ids(new AdminAuditLogFilter(ResourceType: "meal")));
        Assert.Equal(["f1"], await Ids(new AdminAuditLogFilter(ResourceId: " f1 ")));
        Assert.Equal(["f2", "m1"], await Ids(new AdminAuditLogFilter(ActorUserId: other)));
        Assert.Equal(["m1"], await Ids(new AdminAuditLogFilter(From: "2026-12-02", To: "2026-12-02")));
        Assert.Equal(["m1", "f1"], await Ids(new AdminAuditLogFilter(To: "2026-12-02")));
        Assert.Equal(["f2"], await Ids(new AdminAuditLogFilter(ResourceType: "Food", ActorUserId: other)));
    }

    [Fact]
    public async Task Invalid_filters_are_refused_with_field_errors()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().ListAsync(world.AdminId, new AdminAuditLogFilter(
            Action: "DROP TABLE", ResourceType: "Payment", ResourceId: new string('x', 101), ActorUserId: Guid.Empty,
            From: "21/12/2026", To: "2026-13-01", Page: 0, PageSize: 500), default);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Equal(AdminAuditLogQueryService.Messages.InvalidFilter, result.Message);
        Assert.Equal(
            ["action", "actorUserId", "from", "page", "pageSize", "resourceId", "resourceType", "to"],
            result.Errors!.Keys.Order(StringComparer.Ordinal));

        var reversed = await world.Service().ListAsync(world.AdminId, new AdminAuditLogFilter(From: "2026-12-05", To: "2026-12-01"), default);
        Assert.Contains("to", reversed.Errors!.Keys);
        var tooLong = await world.Service().ListAsync(world.AdminId, new AdminAuditLogFilter(From: "2025-01-01", To: "2026-12-01"), default);
        Assert.Contains("to", tooLong.Errors!.Keys);
    }

    [Theory]
    [InlineData(DomainRules.Roles.User, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Dietitian, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.ClinicAdmin, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Admin, DomainRules.AccountStatuses.Suspended)]
    public async Task Only_an_active_system_administrator_may_read_and_is_checked_before_the_filter(string role, string status)
    {
        var world = await World.CreateAsync();
        await world.AddEntryAsync(world.AdminId, "catalog.food.retire", DomainRules.AdminAudit.Food, "f1", Day1);
        var caller = await world.AddUserAsync("Someone", role, status);

        var result = await world.Service().ListAsync(caller, new AdminAuditLogFilter(Action: "not valid!"), default);

        Assert.Equal(ClinicManagementOutcome.Forbidden, result.Outcome);
        Assert.Equal(AdminAuditLogQueryService.Messages.Forbidden, result.Message);
        Assert.Null(result.Value);
        Assert.Null(result.Errors);
    }

    [Fact]
    public void Field_names_that_look_sensitive_or_personal_are_never_listed()
    {
        var fields = AdminAuditLogQueryService.ChangedFields(
            """{"ApiKey":"x","PasswordHash":"x","Email":"x","WeightKg":1,"MedicalConditions":[],"Notes":"x","Name":"Oats","bad key":1}""",
            """{"Enabled":true,"AccessToken":"x","Phone":"x"}""");

        Assert.Equal(["Enabled", "Name"], fields);
        Assert.Empty(AdminAuditLogQueryService.ChangedFields(null, "not json"));
    }

    [Fact]
    public async Task Controller_is_get_only_needs_a_token_and_maps_unavailable()
    {
        var methods = typeof(AdminAuditLogController).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        var verbs = methods.SelectMany(method => method.GetCustomAttributes<HttpMethodAttribute>()).SelectMany(attribute => attribute.HttpMethods).ToList();
        Assert.Equal(["GET"], verbs);

        var world = await World.CreateAsync();
        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).List(null, null, null, null, null, null, null, null, default));

        var ok = Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).List(null, null, null, null, null, null, null, null, default));
        Assert.IsType<AdminAuditLogResponse>(ok.Value);

        var unconfigured = new AdminAuditLogQueryService(new Unconfigured());
        var down = await unconfigured.ListAsync(world.AdminId, new AdminAuditLogFilter(), default);
        Assert.Equal(ClinicManagementOutcome.Unavailable, down.Outcome);
        Assert.Equal(AdminAuditLogQueryService.Messages.Unavailable, down.Message);
    }

    [Fact]
    public void Query_translates_to_postgresql_equality_and_range_predicates_with_stable_order_and_paging()
    {
        // Offline Npgsql context (port 1, never opened): only the SQL translation is checked, no database is contacted.
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=ef_design_time_offline;Username=ef;Password=offline", npgsql => npgsql.SetPostgresVersion(14, 0))
            .Options);
        var errors = AdminAuditLogQueryService.Validate(
            new AdminAuditLogFilter("catalog.food.retire", "Food", "f1", Guid.NewGuid(), "2026-12-01", "2026-12-02", 3, 10), out var values);
        Assert.Empty(errors);

        var sql = AdminAuditLogQueryService.Page(AdminAuditLogQueryService.Filtered(db.AdminAuditLog.AsNoTracking(), values), values).ToQueryString();

        Assert.Contains("FROM public.\"AdminAuditLog\"", sql);
        foreach (var column in new[] { "Action", "ResourceType", "ResourceID", "ActorUserID" })
        {
            Assert.Matches($"a\\.\"{column}\" = @", sql);
        }

        Assert.Matches("a\\.\"OccurredAt\" >= @", sql);
        Assert.Matches("a\\.\"OccurredAt\" < @", sql);
        Assert.Matches("ORDER BY a\\.\"OccurredAt\" DESC, a\\.\"AuditEntryID\" DESC", sql);
        Assert.Contains("LIMIT @", sql);
        Assert.Contains("OFFSET @", sql);
        Assert.DoesNotContain("LIKE", sql);
        Assert.DoesNotContain("BeforeValues\" =", sql);
        Assert.Contains("'2026-12-01T00:00:00.0000000Z'", sql); // UTC start of the first day
        Assert.Contains("'2026-12-03T00:00:00.0000000Z'", sql); // exclusive end: the day after "to"
        Assert.Matches("@__p_\\d+='20'", sql); // page 3 of 10 skips 20
    }

    private static ClaimsPrincipal Principal(Guid userId) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], SupabaseAccessTokenValidator.AuthenticationType));

    private sealed class Unconfigured : ITrustedDatabase
    {
        public bool IsConfigured => false;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not configured");
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-audit-view-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync("Admin Person", DomainRules.Roles.Admin, id: world.AdminId);
            return world;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context(), _ => Task.CompletedTask));

        public AdminAuditLogQueryService Service() => new(this);

        public AdminAuditLogController Controller(ClaimsPrincipal user) =>
            new(Service(), NullLogger<AdminAuditLogController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
                ProblemDetailsFactory = new SimpleProblemDetailsFactory(),
            };

        public async Task<Guid> AddUserAsync(string name, string role, string status = DomainRules.AccountStatuses.Active, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = userId, FullName = name, Email = $"{userId:N}@fr077.test", Role = role, CreatedAt = Day1, AccountStatus = status });
            await db.SaveChangesAsync();
            return userId;
        }

        public async Task AddEntryAsync(Guid actor, string action, string type, string? resourceId, DateTime at, string? before = null, string? after = """{"CatalogStatus":"Retired"}""")
        {
            await using var db = Context();
            db.AdminAuditLog.Add(new AdminAuditEntry
            {
                AuditEntryID = Guid.NewGuid(), ActorUserID = actor, Action = action, ResourceType = type,
                ResourceID = resourceId, BeforeValues = before, AfterValues = after, OccurredAt = at,
            });
            await db.SaveChangesAsync();
        }

        public async Task AssertEntriesUnchangedAsync(int expected)
        {
            await using var db = Context();
            Assert.Equal(expected, await db.AdminAuditLog.CountAsync());
        }
    }

    private sealed class SimpleProblemDetailsFactory : ProblemDetailsFactory
    {
        public override ProblemDetails CreateProblemDetails(HttpContext httpContext, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new() { Status = statusCode, Title = title };

        public override ValidationProblemDetails CreateValidationProblemDetails(HttpContext httpContext, ModelStateDictionary modelStateDictionary, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new(modelStateDictionary) { Status = statusCode, Title = title };
    }
}
