using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 8A: the read-only, Admin-only platform clinic directory.</summary>
public class AdminClinicDirectoryTests
{
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Task<ClinicManagementResult<AdminClinicListResponse>> List(
        World world, string? search = null, int? page = null, int? pageSize = null, Guid? caller = null) =>
        world.Service().ListAsync(caller ?? world.AdminId, search, page, pageSize, CancellationToken.None);

    // Admin access.
    [Fact]
    public async Task Admin_sees_every_clinic_by_name_with_its_current_manager()
    {
        var world = await World.CreateSeededAsync();

        var result = await List(world);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var list = result.Value!;
        Assert.Equal(4, list.TotalCount);
        Assert.Equal(1, list.Page);
        Assert.Equal(AdminClinicDirectoryService.DefaultPageSize, list.PageSize);
        Assert.Equal(1, list.TotalPages);
        Assert.Equal(["Beirut Wellness", "Cedar Nutrition", "Cedar Nutrition", "Tripoli Diet Center"], list.Items.Select(item => item.Name));
        var tripoli = Assert.Single(list.Items, item => item.Name == "Tripoli Diet Center");
        Assert.Equal(world.TripoliId, tripoli.ClinicId);
        Assert.NotNull(tripoli.Manager);
        Assert.Equal(world.NadaId, tripoli.Manager!.UserId);
        Assert.Equal("Nada Manager", tripoli.Manager.DisplayName);
        Assert.Equal("nada@fr077.test", tripoli.Manager.Email);
    }

    [Fact]
    public async Task One_manager_can_appear_for_several_clinics()
    {
        var world = await World.CreateSeededAsync();
        var list = (await List(world)).Value!;
        Assert.Equal(2, list.Items.Count(item => item.Manager?.UserId == world.HadiId));
    }

    [Fact]
    public async Task Same_name_is_ordered_by_clinic_id()
    {
        var world = await World.CreateSeededAsync();
        var cedars = (await List(world, "cedar")).Value!.Items.Select(item => item.ClinicId).ToList();
        Assert.Equal(cedars.OrderBy(id => id), cedars);
        Assert.Equal(2, cedars.Count);
    }

    [Fact]
    public async Task A_manager_account_that_cannot_be_read_is_reported_as_missing()
    {
        var world = await World.CreateSeededAsync();
        var orphan = await world.AddClinicAsync("Zahle Clinic", Guid.NewGuid());
        var item = Assert.Single((await List(world, "zahle")).Value!.Items);
        Assert.Equal(orphan, item.ClinicId);
        Assert.Null(item.Manager);
        Assert.Equal(AdminClinicManagerStatuses.Unassigned, item.ManagerStatus);
    }

    // Other roles.
    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    public async Task Other_roles_are_refused_before_validation(string role)
    {
        var world = await World.CreateSeededAsync();
        var caller = await world.AddUserAsync("Caller", "caller@fr077.test", role);

        var valid = await List(world, caller: caller);
        var invalid = await List(world, pageSize: 500, caller: caller);

        Assert.Equal(ClinicManagementOutcome.Forbidden, valid.Outcome);
        Assert.Equal(AdminClinicDirectoryService.Messages.Forbidden, valid.Message);
        Assert.Null(valid.Value);
        Assert.Equal(ClinicManagementOutcome.Forbidden, invalid.Outcome);
        Assert.Null(invalid.Errors);
    }

    [Fact]
    public async Task A_clinic_manager_is_refused_even_for_their_own_clinic_list()
    {
        var world = await World.CreateSeededAsync();
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await List(world, "tripoli", caller: world.NadaId)).Outcome);
    }

    [Fact]
    public async Task Unknown_and_demoted_accounts_are_refused()
    {
        var world = await World.CreateSeededAsync();
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await List(world, caller: Guid.NewGuid())).Outcome);

        await using (var db = world.Context())
        {
            (await db.Users.SingleAsync(user => user.UserID == world.AdminId)).Role = DomainRules.Roles.ClinicAdmin;
            await db.SaveChangesAsync();
        }

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await List(world)).Outcome);
    }

    // Search.
    [Theory]
    [InlineData("cedar", new[] { "Cedar Nutrition", "Cedar Nutrition" })]
    [InlineData("CEDAR", new[] { "Cedar Nutrition", "Cedar Nutrition" })]
    [InlineData("  wellness ", new[] { "Beirut Wellness" })]
    [InlineData("diet center", new[] { "Tripoli Diet Center" })]
    [InlineData("%", new string[0])]
    [InlineData("_", new string[0])]
    [InlineData("nada", new string[0])]
    [InlineData("hadi@fr077.test", new string[0])]
    public async Task Searches_clinic_name_only_case_insensitively_and_literally(string search, string[] expected)
    {
        var world = await World.CreateSeededAsync();
        var list = (await List(world, search)).Value!;
        Assert.Equal(expected, list.Items.Select(item => item.Name));
        Assert.Equal(expected.Length, list.TotalCount);
    }

    [Fact]
    public async Task Blank_search_lists_every_clinic()
    {
        var world = await World.CreateSeededAsync();
        Assert.Equal(4, (await List(world, "   ")).Value!.TotalCount);
    }

    // Pagination.
    [Fact]
    public async Task Pages_are_stable_complete_and_totals_are_exact()
    {
        var world = await World.CreateAsync();
        var manager = await world.AddUserAsync("Many Clinics", "many@fr077.test", DomainRules.Roles.ClinicAdmin);
        for (var i = 0; i < 7; i++)
        {
            await world.AddClinicAsync($"Clinic {i % 3}", manager);
        }

        var pages = new List<AdminClinicListResponse>();
        for (var page = 1; page <= 3; page++)
        {
            pages.Add((await List(world, page: page, pageSize: 3)).Value!);
        }

        Assert.All(pages, page => Assert.Equal(7, page.TotalCount));
        Assert.All(pages, page => Assert.Equal(3, page.TotalPages));
        Assert.Equal([3, 3, 1], pages.Select(page => page.Items.Count));
        var all = (await List(world, pageSize: 100)).Value!.Items.Select(item => item.ClinicId).ToList();
        Assert.Equal(all, pages.SelectMany(page => page.Items).Select(item => item.ClinicId));
        Assert.Equal(7, all.Distinct().Count());
        Assert.Equal(all, (await List(world, pageSize: 100)).Value!.Items.Select(item => item.ClinicId));
    }

    [Fact]
    public async Task Paging_is_the_same_as_the_user_directory()
    {
        Assert.Equal(AdminUserDirectoryService.DefaultPageSize, AdminClinicDirectoryService.DefaultPageSize);
        Assert.Equal(AdminUserDirectoryService.MaxPageSize, AdminClinicDirectoryService.MaxPageSize);
        Assert.Equal(AdminUserDirectoryService.MaxPage, AdminClinicDirectoryService.MaxPage);
        Assert.Equal(AdminUserDirectoryService.MaxSearchLength, AdminClinicDirectoryService.MaxSearchLength);
        var world = await World.CreateSeededAsync();
        Assert.Equal(100, (await List(world, pageSize: 100)).Value!.PageSize);
        Assert.Equal(10_000, (await List(world, page: 10_000)).Value!.Page);
    }

    // Empty results.
    [Fact]
    public async Task Empty_results_return_an_empty_page()
    {
        var none = (await List(await World.CreateAsync())).Value!;
        Assert.Empty(none.Items);
        Assert.Equal(0, none.TotalCount);
        Assert.Equal(0, none.TotalPages);
        Assert.Equal(1, none.Page);

        var world = await World.CreateSeededAsync();
        var beyond = (await List(world, page: 5)).Value!;
        Assert.Empty(beyond.Items);
        Assert.Equal(4, beyond.TotalCount);
        Assert.Equal(5, beyond.Page);
        Assert.Empty((await List(world, "nothing like this")).Value!.Items);
    }

    // Invalid input.
    [Theory]
    [InlineData(null, 0, null, "page")]
    [InlineData(null, -1, null, "page")]
    [InlineData(null, 10_001, null, "page")]
    [InlineData(null, null, 0, "pageSize")]
    [InlineData(null, null, 101, "pageSize")]
    [InlineData("cedar\u0000", null, null, "search")]
    [InlineData("a\nb", null, null, "search")]
    public async Task Invalid_input_is_refused(string? search, int? page, int? pageSize, string field)
    {
        var world = await World.CreateSeededAsync();
        var result = await List(world, search, page, pageSize);
        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Equal(AdminClinicDirectoryService.Messages.Invalid, result.Message);
        Assert.Equal([field], result.Errors!.Keys);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Overlong_search_is_refused_and_the_limit_is_accepted()
    {
        var world = await World.CreateSeededAsync();
        Assert.Equal(ClinicManagementOutcome.Invalid, (await List(world, new string('a', 101))).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await List(world, new string('a', 100))).Outcome);
    }

    // Database failure.
    [Fact]
    public async Task Database_failures_are_reported_as_unavailable()
    {
        foreach (var failing in new ITrustedDatabase[]
        {
            new FailingDatabase(configured: false, () => throw new InvalidOperationException("not reached")),
            new FailingDatabase(configured: true, () => throw new NpgsqlException("connection refused")),
            new FailingDatabase(configured: true, () => throw new TimeoutException()),
            new FailingDatabase(configured: true, () => throw new InvalidOperationException("wrapped", new NpgsqlException("reset"))),
        })
        {
            var result = await new AdminClinicDirectoryService(failing).ListAsync(Guid.NewGuid(), null, null, null, CancellationToken.None);
            Assert.Equal(ClinicManagementOutcome.Unavailable, result.Outcome);
            Assert.Equal(AdminClinicDirectoryService.Messages.Unavailable, result.Message);
            Assert.Null(result.Value);
        }
    }

    [Fact]
    public async Task Endpoint_answers_503_when_the_trusted_database_is_unreachable()
    {
        var failing = new FailingDatabase(configured: true, () => throw new UserDatabaseUnavailableException("The trusted database could not be reached.", new TimeoutException()));
        var controller = World.ControllerFor(new AdminClinicDirectoryService(failing), Principal(Guid.NewGuid()));

        var result = Assert.IsAssignableFrom<ObjectResult>(await controller.List(null, null, null, CancellationToken.None));

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, result.StatusCode);
        Assert.Equal(AdminClinicDirectoryService.Messages.Unavailable, Assert.IsAssignableFrom<ProblemDetails>(result.Value).Title);
    }

    [Fact]
    public async Task Endpoint_answers_200_403_401_and_400()
    {
        var world = await World.CreateSeededAsync();

        var ok = Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).List("cedar", null, null, CancellationToken.None));
        Assert.Equal(2, Assert.IsType<AdminClinicListResponse>(ok.Value).TotalCount);

        // A Clinic Admin whose token claims Admin is still refused: only the stored role counts.
        var forbidden = Assert.IsType<ObjectResult>(await world.Controller(Principal(world.NadaId, claimedRole: DomainRules.Roles.Admin)).List(null, null, null, CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);

        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).List(null, null, null, CancellationToken.None));
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, world.AdminId.ToString())], "Cookies"));
        Assert.IsType<UnauthorizedResult>(await world.Controller(forged).List(null, null, null, CancellationToken.None));

        var invalid = Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).List(null, null, 500, CancellationToken.None));
        Assert.IsType<ValidationProblemDetails>(invalid.Value);
        Assert.Equal(StatusCodes.Status400BadRequest, invalid.StatusCode);
    }

    // Read-only, minimal fields, wiring.
    [Fact]
    public async Task Listing_changes_nothing_and_writes_no_audit_entry()
    {
        var world = await World.CreateSeededAsync();
        static async Task<string> Snapshot(World w)
        {
            await using var db = w.Context();
            return JsonSerializer.Serialize(new
            {
                Clinics = await db.Clinics.AsNoTracking().OrderBy(c => c.ClinicID).Select(c => new { c.ClinicID, c.ClinicName, c.Address, c.ManagerUserID, c.BillingStartMonth }).ToListAsync(),
                Users = await db.Users.AsNoTracking().OrderBy(u => u.UserID).Select(u => new { u.UserID, u.FullName, u.Email, u.Role, u.AccountStatus }).ToListAsync(),
                Audit = await db.AdminAuditLog.CountAsync(),
                Fees = await db.ClinicPlatformFees.CountAsync(),
            });
        }

        var before = await Snapshot(world);
        await List(world);
        await List(world, "cedar", page: 2, pageSize: 1);
        await List(world, pageSize: 0);
        await List(world, caller: world.NadaId);

        Assert.Equal(before, await Snapshot(world));
        await using var check = world.Context();
        Assert.Equal(0, await check.AdminAuditLog.CountAsync());
    }

    [Fact]
    public async Task Response_exposes_only_administrative_fields()
    {
        Assert.Equal(["Items", "Page", "PageSize", "TotalCount", "TotalPages"], typeof(AdminClinicListResponse).GetProperties().Select(p => p.Name));
        Assert.Equal(["ClinicId", "Name", "Manager", "ManagerStatus"], typeof(AdminClinicSummary).GetProperties().Select(p => p.Name));
        Assert.Equal(["UserId", "DisplayName", "Email"], typeof(AdminClinicManager).GetProperties().Select(p => p.Name));

        var world = await World.CreateSeededAsync();
        var json = JsonSerializer.Serialize((await List(world)).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("Hamra Street", json, StringComparison.Ordinal);
        Assert.DoesNotContain("billing", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("role", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"manager\":{\"userId\":", json, StringComparison.Ordinal);
        Assert.Contains("\"managerStatus\":\"Assigned\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_clinic_whose_manager_is_not_a_ClinicAdmin_is_shown_as_unassigned()
    {
        var world = await World.CreateSeededAsync();
        // The Part 8B placeholder (the creating System Administrator), and a manager who is no longer a ClinicAdmin.
        var placeholder = await world.AddClinicAsync("Placeholder Clinic", world.AdminId);
        var demoted = await world.AddUserAsync("Former Manager", "former@fr077.test", DomainRules.Roles.User);
        var former = await world.AddClinicAsync("Former Clinic", demoted);

        var items = (await List(world, pageSize: 100)).Value!.Items;

        foreach (var id in new[] { placeholder, former })
        {
            var item = Assert.Single(items, clinic => clinic.ClinicId == id);
            Assert.Null(item.Manager);
            Assert.Equal(AdminClinicManagerStatuses.Unassigned, item.ManagerStatus);
        }

        Assert.All(items.Where(clinic => clinic.ClinicId != placeholder && clinic.ClinicId != former),
            clinic => Assert.Equal(AdminClinicManagerStatuses.Assigned, clinic.ManagerStatus));
        Assert.DoesNotContain(items, clinic => clinic.Manager?.UserId == world.AdminId);
    }

    [Fact]
    public void Endpoint_is_get_only_with_no_identity_or_role_input()
    {
        var root = AdminAuditServiceTests.RepoRoot();
        var program = File.ReadAllText(Path.Combine(root, "Program.cs"));
        Assert.Contains("builder.Services.AddScoped<SmartNutrition.Admin.AdminClinicDirectoryService>();", program, StringComparison.Ordinal);

        var controller = typeof(AdminClinicsController);
        Assert.NotEmpty(controller.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true));
        Assert.Empty(controller.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true));
        Assert.Empty(controller.GetCustomAttributes(typeof(AllowSuspendedAccountAttribute), true));
        Assert.Equal("api/admin/clinics", Assert.Single(controller.GetCustomAttributes(typeof(RouteAttribute), true).Cast<RouteAttribute>()).Template);
        // Part 8B adds the POST action (AdminClinicCreationTests); the list is the only GET.
        var action = Assert.Single(controller.GetMethods(), method => method.GetCustomAttributes(typeof(HttpGetAttribute), true).Length > 0);
        Assert.Equal(nameof(AdminClinicsController.List), action.Name);
        Assert.Equal(["search", "page", "pageSize", "cancellationToken"], action.GetParameters().Select(parameter => parameter.Name));
        Assert.DoesNotContain(action.GetParameters(), parameter => parameter.GetCustomAttributes(typeof(FromBodyAttribute), true).Length > 0);

        var source = File.ReadAllText(Path.Combine(root, "Admin", "AdminClinicDirectoryService.cs"));
        foreach (var forbidden in new[] { "SaveChanges", "ExecuteSql", "ExecuteUpdate", "ExecuteDelete", "AdminAuditService", "RecordAsync", ".Add(", ".Remove(", "Address", "Profile", "Payment" })
        {
            var code = string.Join('\n', source.Split('\n').Where(line => !line.TrimStart().StartsWith("///", StringComparison.Ordinal) && !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            Assert.DoesNotContain(forbidden, code, StringComparison.Ordinal);
        }

        // No duplicate clinic model: the service reads the existing Clinics and Users sets.
        Assert.Contains("db.Clinics.AsNoTracking()", source, StringComparison.Ordinal);
        Assert.DoesNotContain("class Clinic ", source, StringComparison.Ordinal);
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

    private sealed class NotConfigured : ITrustedDatabase
    {
        public bool IsConfigured => false;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not configured");
    }

    private sealed class FailingDatabase(bool configured, Func<Task<UserDatabaseScope>> begin) : ITrustedDatabase
    {
        public bool IsConfigured => configured;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) => begin();
    }

    private sealed class SimpleProblemDetailsFactory : ProblemDetailsFactory
    {
        public override ProblemDetails CreateProblemDetails(HttpContext httpContext, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new() { Status = statusCode, Title = title };

        public override ValidationProblemDetails CreateValidationProblemDetails(HttpContext httpContext, ModelStateDictionary modelStateDictionary, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new(modelStateDictionary) { Status = statusCode, Title = title };
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-clinics-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();
        public Guid NadaId { get; private set; }
        public Guid HadiId { get; private set; }
        public Guid TripoliId { get; private set; }

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync("Admin Person", "admin@fr077.test", DomainRules.Roles.Admin, world.AdminId);
            return world;
        }

        /// <summary>4 clinics: Hadi manages two "Cedar Nutrition" clinics, Nada manages Tripoli, Rima manages Beirut Wellness.</summary>
        public static async Task<World> CreateSeededAsync()
        {
            var world = await CreateAsync();
            world.HadiId = await world.AddUserAsync("Hadi Manager", "hadi@fr077.test", DomainRules.Roles.ClinicAdmin);
            world.NadaId = await world.AddUserAsync("Nada Manager", "nada@fr077.test", DomainRules.Roles.ClinicAdmin);
            var rima = await world.AddUserAsync("Rima Manager", "rima@fr077.test", DomainRules.Roles.ClinicAdmin);
            await world.AddClinicAsync("Cedar Nutrition", world.HadiId, "Hamra Street");
            await world.AddClinicAsync("Cedar Nutrition", world.HadiId);
            world.TripoliId = await world.AddClinicAsync("Tripoli Diet Center", world.NadaId);
            await world.AddClinicAsync("Beirut Wellness", rima);
            return world;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        public AdminClinicDirectoryService Service() => new(this);

        public AdminClinicsController Controller(ClaimsPrincipal user) => ControllerFor(Service(), user);

        public static AdminClinicsController ControllerFor(AdminClinicDirectoryService service, ClaimsPrincipal user) =>
            // The Part 8B creation service is never called by the list (an unconfigured database would refuse it).
            new(service, new AdminClinicCreationService(new NotConfigured(), new AdminAuditService(new NotConfigured(), TimeProvider.System)), new AdminClinicManagerAssignmentService(new NotConfigured(), new AdminAuditService(new NotConfigured(), TimeProvider.System)), NullLogger<AdminClinicsController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
                ProblemDetailsFactory = new SimpleProblemDetailsFactory(),
            };

        public async Task<Guid> AddUserAsync(string name, string email, string role, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = userId, FullName = name, Email = email, Role = role, CreatedAt = Base });
            await db.SaveChangesAsync();
            return userId;
        }

        public async Task<Guid> AddClinicAsync(string name, Guid manager, string? address = null)
        {
            var clinicId = Guid.NewGuid();
            await using var db = Context();
            db.Clinics.Add(new Clinic { ClinicID = clinicId, ClinicName = name, ManagerUserID = manager, Address = address, BillingStartMonth = new DateOnly(2026, 12, 1) });
            await db.SaveChangesAsync();
            return clinicId;
        }
    }
}
