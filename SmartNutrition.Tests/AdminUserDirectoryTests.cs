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

/// <summary>FR-077 Part 4: the read-only, Admin-only user directory.</summary>
public class AdminUserDirectoryTests
{
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Task<ClinicManagementResult<AdminUserListResponse>> List(
        World world, string? search = null, string? role = null, string? status = null, int? page = null, int? pageSize = null, Guid? caller = null) =>
        world.Service().ListAsync(caller ?? world.AdminId, search, role, status, page, pageSize, CancellationToken.None);

    [Fact]
    public async Task Lists_every_user_newest_first_with_only_administrative_fields()
    {
        var world = await World.CreateSeededAsync();

        var result = await List(world);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var list = result.Value!;
        Assert.Equal(6, list.TotalCount);
        Assert.Equal(1, list.Page);
        Assert.Equal(AdminUserDirectoryService.DefaultPageSize, list.PageSize);
        Assert.Equal(1, list.TotalPages);
        Assert.Equal(list.Items.OrderByDescending(item => item.RegisteredAt).Select(item => item.UserId), list.Items.Select(item => item.UserId));
        var maria = Assert.Single(list.Items, item => item.DisplayName == "Maria Haddad");
        Assert.Equal("maria.haddad@fr077.test", maria.Email);
        Assert.Equal(DomainRules.Roles.Dietitian, maria.Role);
        Assert.Equal(AdminUserDirectoryService.AccountStatuses.Active, maria.AccountStatus);
        Assert.Equal(Base.AddDays(3), maria.RegisteredAt);
        Assert.Equal(DateTimeKind.Utc, maria.RegisteredAt.Kind);
    }

    [Theory]
    [InlineData("maria", new[] { "Maria Haddad" })]
    [InlineData("HADDAD", new[] { "Maria Haddad", "Omar Haddad" })]
    [InlineData("omar.h@", new[] { "Omar Haddad" })]
    [InlineData("  sara  ", new[] { "Sara Khoury" })]
    [InlineData("fr077.test", new[] { "Admin Person", "Clinic Manager", "Maria Haddad", "Omar Haddad", "Rami Nassar", "Sara Khoury" })]
    [InlineData("%", new string[0])]
    [InlineData("_", new string[0])]
    [InlineData("nobody", new string[0])]
    public async Task Searches_name_or_email_case_insensitively_and_literally(string search, string[] expected)
    {
        var world = await World.CreateSeededAsync();

        var list = (await List(world, search)).Value!;

        Assert.Equal(expected.OrderBy(name => name), list.Items.Select(item => item.DisplayName).OrderBy(name => name));
        Assert.Equal(expected.Length, list.TotalCount);
    }

    [Fact]
    public async Task Blank_search_lists_everyone()
    {
        var world = await World.CreateSeededAsync();
        Assert.Equal(6, (await List(world, "   ")).Value!.TotalCount);
    }

    [Theory]
    [InlineData(DomainRules.Roles.User, 3)]
    [InlineData(DomainRules.Roles.Dietitian, 1)]
    [InlineData(DomainRules.Roles.ClinicAdmin, 1)]
    [InlineData(DomainRules.Roles.Admin, 1)]
    public async Task Filters_by_stored_role(string role, int count)
    {
        var world = await World.CreateSeededAsync();

        var list = (await List(world, role: role)).Value!;

        Assert.Equal(count, list.TotalCount);
        Assert.All(list.Items, item => Assert.Equal(role, item.Role));
    }

    [Fact]
    public async Task Filters_by_account_status_from_open_deletion_requests()
    {
        var world = await World.CreateSeededAsync();

        var requested = (await List(world, status: "DeletionRequested")).Value!;
        var active = (await List(world, status: "Active")).Value!;

        // Rami has a Pending request, Sara a Failed (still open) one; Omar's request was Cancelled.
        Assert.Equal(["Rami Nassar", "Sara Khoury"], requested.Items.Select(item => item.DisplayName).OrderBy(name => name));
        Assert.All(requested.Items, item => Assert.Equal("DeletionRequested", item.AccountStatus));
        Assert.Equal(4, active.TotalCount);
        Assert.Contains(active.Items, item => item.DisplayName == "Omar Haddad");
        Assert.All(active.Items, item => Assert.Equal("Active", item.AccountStatus));
    }

    [Fact]
    public async Task Suspension_takes_precedence_over_an_open_deletion_request()
    {
        var world = await World.CreateWithSuspensionsAsync();

        var all = (await List(world)).Value!;

        // Lina: Suspended with a Pending deletion request; Karim: Suspended only; Rami: DeletionRequested only.
        Assert.Equal("Suspended", Assert.Single(all.Items, item => item.DisplayName == "Lina Saad").AccountStatus);
        Assert.Equal("Suspended", Assert.Single(all.Items, item => item.DisplayName == "Karim Aoun").AccountStatus);
        Assert.Equal("DeletionRequested", Assert.Single(all.Items, item => item.DisplayName == "Rami Nassar").AccountStatus);
        // The stored role is shown unchanged for a suspended account.
        Assert.Equal(DomainRules.Roles.Dietitian, Assert.Single(all.Items, item => item.DisplayName == "Karim Aoun").Role);
    }

    [Fact]
    public async Task Status_filters_partition_accounts_with_suspension_first()
    {
        var world = await World.CreateWithSuspensionsAsync();

        var suspended = (await List(world, status: "Suspended")).Value!;
        var requested = (await List(world, status: "DeletionRequested")).Value!;
        var active = (await List(world, status: "Active")).Value!;
        var total = (await List(world)).Value!.TotalCount;

        Assert.Equal(["Karim Aoun", "Lina Saad"], suspended.Items.Select(item => item.DisplayName).OrderBy(name => name));
        Assert.Equal(["Rami Nassar", "Sara Khoury"], requested.Items.Select(item => item.DisplayName).OrderBy(name => name));
        Assert.DoesNotContain(active.Items, item => item.DisplayName is "Lina Saad" or "Karim Aoun");
        Assert.Equal(total, suspended.TotalCount + requested.TotalCount + active.TotalCount);
        Assert.All(suspended.Items, item => Assert.Equal("Suspended", item.AccountStatus));
    }

    [Fact]
    public async Task Suspension_filter_combines_with_search_and_role()
    {
        var world = await World.CreateWithSuspensionsAsync();

        Assert.Equal("Lina Saad", Assert.Single((await List(world, search: "saad", status: "Suspended")).Value!.Items).DisplayName);
        Assert.Equal("Karim Aoun", Assert.Single((await List(world, role: DomainRules.Roles.Dietitian, status: "Suspended")).Value!.Items).DisplayName);
        Assert.Empty((await List(world, search: "saad", status: "DeletionRequested")).Value!.Items);
    }

    [Fact]
    public async Task Filters_combine_with_search()
    {
        var world = await World.CreateSeededAsync();

        var list = (await List(world, search: "haddad", role: DomainRules.Roles.User, status: "Active")).Value!;

        Assert.Equal("Omar Haddad", Assert.Single(list.Items).DisplayName);
    }

    [Fact]
    public async Task Pages_are_stable_and_complete()
    {
        var world = await World.CreateSeededAsync();

        var first = (await List(world, pageSize: 4)).Value!;
        var second = (await List(world, page: 2, pageSize: 4)).Value!;
        var beyond = (await List(world, page: 3, pageSize: 4)).Value!;

        Assert.Equal(4, first.Items.Count);
        Assert.Equal(2, second.Items.Count);
        Assert.Equal(2, first.TotalPages);
        Assert.Equal(6, second.TotalCount);
        Assert.Empty(first.Items.Select(item => item.UserId).Intersect(second.Items.Select(item => item.UserId)));
        Assert.Equal((await List(world)).Value!.Items.Select(item => item.UserId), first.Items.Concat(second.Items).Select(item => item.UserId));
        Assert.Empty(beyond.Items);
        Assert.Equal(6, beyond.TotalCount);
    }

    [Fact]
    public async Task Same_registration_time_is_ordered_by_id()
    {
        var world = await World.CreateAsync();
        var ids = new[] { await world.AddUserAsync("Twin A", "a@fr077.test", DomainRules.Roles.User, Base), await world.AddUserAsync("Twin B", "b@fr077.test", DomainRules.Roles.User, Base) };

        var list = (await List(world, search: "twin", pageSize: 1)).Value!;
        var next = (await List(world, search: "twin", page: 2, pageSize: 1)).Value!;

        Assert.Equal(ids.Order().ToArray(), new[] { list.Items[0].UserId, next.Items[0].UserId });
    }

    [Fact]
    public async Task Empty_results_return_an_empty_page()
    {
        var world = await World.CreateAsync();

        var list = (await List(world, search: "zzz")).Value!;

        Assert.Empty(list.Items);
        Assert.Equal(0, list.TotalCount);
        Assert.Equal(0, list.TotalPages);
        Assert.Equal(1, list.Page);
    }

    [Theory]
    [InlineData(null, "admin", null, null, null, "role")]
    [InlineData(null, "SuperAdmin", null, null, null, "role")]
    [InlineData(null, null, "Blocked", null, null, "status")]
    [InlineData(null, null, "suspended", null, null, "status")]
    [InlineData(null, null, "active", null, null, "status")]
    [InlineData(null, null, null, 0, null, "page")]
    [InlineData(null, null, null, -1, null, "page")]
    [InlineData(null, null, null, 10_001, null, "page")]
    [InlineData(null, null, null, null, 0, "pageSize")]
    [InlineData(null, null, null, null, 101, "pageSize")]
    [InlineData("tab\tbed", null, null, null, null, "search")]
    public async Task Invalid_input_is_refused(string? search, string? role, string? status, int? page, int? pageSize, string field)
    {
        var world = await World.CreateSeededAsync();

        var result = await List(world, search, role, status, page, pageSize);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(field));
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Overlong_search_is_refused()
    {
        var world = await World.CreateAsync();
        Assert.Equal(ClinicManagementOutcome.Invalid, (await List(world, new string('a', 101))).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await List(world, new string('a', 100))).Outcome);
    }

    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    public async Task Other_roles_are_refused_before_validation(string role)
    {
        var world = await World.CreateSeededAsync();
        var caller = await world.AddUserAsync("Caller", "caller@fr077.test", role, Base);

        var valid = await List(world, caller: caller);
        var invalid = await List(world, role: "nonsense", caller: caller);

        Assert.Equal(ClinicManagementOutcome.Forbidden, valid.Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, invalid.Outcome);
        Assert.Null(invalid.Errors);
    }

    [Fact]
    public async Task Unknown_and_demoted_accounts_are_refused()
    {
        var world = await World.CreateAsync();
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await List(world, caller: Guid.NewGuid())).Outcome);

        await using (var db = world.Context())
        {
            (await db.Users.SingleAsync(user => user.UserID == world.AdminId)).Role = DomainRules.Roles.User;
            await db.SaveChangesAsync();
        }

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await List(world)).Outcome);
    }

    [Fact]
    public async Task Listing_changes_no_user_record()
    {
        var world = await World.CreateSeededAsync();
        static async Task<string> Snapshot(World w)
        {
            await using var db = w.Context();
            return JsonSerializer.Serialize(await db.Users.AsNoTracking().OrderBy(u => u.UserID).Select(u => new { u.UserID, u.FullName, u.Email, u.Role, u.CreatedAt }).ToListAsync());
        }

        var caller = await world.AddUserAsync("X", "x@fr077.test", DomainRules.Roles.User, Base);
        var before = await Snapshot(world);

        await List(world, search: "haddad", role: DomainRules.Roles.User);
        await List(world, status: "DeletionRequested", page: 2, pageSize: 1);
        await List(world, caller: caller);

        Assert.Equal(before, await Snapshot(world));
    }

    [Fact]
    public void Response_exposes_only_the_six_administrative_fields()
    {
        Assert.Equal(
            ["UserId", "DisplayName", "Email", "Role", "AccountStatus", "RegisteredAt"],
            typeof(AdminUserSummary).GetProperties().Select(property => property.Name));
        Assert.Equal(
            ["Items", "Page", "PageSize", "TotalCount", "TotalPages"],
            typeof(AdminUserListResponse).GetProperties().Select(property => property.Name));
    }

    [Fact]
    public async Task Endpoint_answers_200_403_401_and_400()
    {
        var world = await World.CreateSeededAsync();
        var clinicAdmin = await world.AddUserAsync("Manager Two", "m2@fr077.test", DomainRules.Roles.ClinicAdmin, Base);

        var ok = Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).List("maria", null, null, null, null, CancellationToken.None));
        Assert.Equal(1, Assert.IsType<AdminUserListResponse>(ok.Value).TotalCount);

        // A Clinic Admin whose token claims Admin is still refused: only the stored role counts.
        var forbidden = Assert.IsType<ObjectResult>(await world.Controller(Principal(clinicAdmin, claimedRole: DomainRules.Roles.Admin)).List(null, null, null, null, null, CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);

        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).List(null, null, null, null, null, CancellationToken.None));
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, world.AdminId.ToString())], "Cookies"));
        Assert.IsType<UnauthorizedResult>(await world.Controller(forged).List(null, null, null, null, null, CancellationToken.None));

        var invalid = Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).List(null, null, null, null, 500, CancellationToken.None));
        Assert.IsType<ValidationProblemDetails>(invalid.Value);
        Assert.Equal(StatusCodes.Status400BadRequest, invalid.StatusCode);
    }

    [Fact]
    public void Endpoint_is_get_only_with_no_identity_or_role_input()
    {
        var program = File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Program.cs"));
        Assert.Contains("builder.Services.AddScoped<SmartNutrition.Admin.AdminUserDirectoryService>();", program, StringComparison.Ordinal);

        var controller = typeof(AdminUsersController);
        Assert.NotEmpty(controller.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true));
        Assert.Equal("api/admin/users", Assert.Single(controller.GetCustomAttributes(typeof(RouteAttribute), true).Cast<RouteAttribute>()).Template);
        var action = Assert.Single(controller.GetMethods(), method => method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), true).Length > 0);
        Assert.NotEmpty(action.GetCustomAttributes(typeof(HttpGetAttribute), true));
        // Only query filters; no body, no caller id, no role assignment.
        Assert.Equal(["search", "role", "status", "page", "pageSize", "cancellationToken"], action.GetParameters().Select(parameter => parameter.Name));
        Assert.DoesNotContain(action.GetParameters(), parameter => parameter.GetCustomAttributes(typeof(FromBodyAttribute), true).Length > 0);
        var source = File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Admin", "AdminUserDirectoryService.cs"));
        Assert.DoesNotContain("SaveChanges", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ExecuteSql", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Profile", source, StringComparison.Ordinal);
    }

    /// <summary>
    /// The real query on the isolated project through the trusted login, in a rolled-back transaction: the total and
    /// the role and status splits equal direct counts. Returns early without the configuration unless FR077_REQUIRE_DB=1.
    /// </summary>
    [Fact]
    public async Task Directory_matches_table_counts_in_the_isolated_database()
    {
        if (!IsolatedTrusted.TryConnectionString(out var cs)) return;
        await using var connection = new NpgsqlConnection(cs);
        await connection.OpenAsync();
        // The directory reads Users.AccountStatus (FR-077 Part 5). Until Scripts/ApplyUserAccountSuspension.sql is
        // applied this test cannot run; FR077_REQUIRE_SUSPENSION_SCHEMA=1 makes that a failure.
        await using (var probe = new NpgsqlCommand("SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Users' AND column_name = 'AccountStatus'", connection))
        {
            if ((long)(await probe.ExecuteScalarAsync())! == 0)
            {
                Assert.False(Environment.GetEnvironmentVariable("FR077_REQUIRE_SUSPENSION_SCHEMA") == "1", "Users.AccountStatus is not installed.");
                return;
            }
        }

        await using var transaction = await connection.BeginTransactionAsync();
        ApplicationDbContext NewContext()
        {
            var context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection).Options);
            context.Database.UseTransaction(transaction);
            return context;
        }

        await using var counts = NewContext();
        var admin = await counts.Users.AsNoTracking().Where(user => user.Role == DomainRules.Roles.Admin).Select(user => user.UserID).FirstAsync();
        async Task<int> Count(string sql) => await counts.Database.SqlQueryRaw<int>(sql).SingleAsync();
        async Task<AdminUserListResponse> Run(string? search = null, string? role = null, string? status = null, int? page = null, int? size = null)
        {
            var result = await new AdminUserDirectoryService(new SingleScope(UserDatabaseScope.ForTests(NewContext())))
                .ListAsync(admin, search, role, status, page, size, CancellationToken.None);
            Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
            return result.Value!;
        }

        var all = await Run(size: 100);
        Assert.Equal(await Count("SELECT count(*)::int AS \"Value\" FROM public.\"Users\""), all.TotalCount);
        Assert.Equal(all.TotalCount, all.Items.Count);
        foreach (var role in DomainRules.Roles.All)
        {
            Assert.Equal(all.Items.Count(item => item.Role == role), (await Run(role: role)).TotalCount);
        }

        var requested = await Count("SELECT count(DISTINCT u.\"UserID\")::int AS \"Value\" FROM public.\"Users\" u JOIN public.\"AccountDeletionRequests\" r ON r.\"UserID\" = u.\"UserID\" WHERE r.\"Status\" IN ('Unreviewed','Pending','Processing','Failed')");
        var suspendedCount = await Count("SELECT count(*)::int AS \"Value\" FROM public.\"Users\" WHERE \"AccountStatus\" = 'Suspended'");
        var requestedOnly = await Count("SELECT count(DISTINCT u.\"UserID\")::int AS \"Value\" FROM public.\"Users\" u JOIN public.\"AccountDeletionRequests\" r ON r.\"UserID\" = u.\"UserID\" WHERE u.\"AccountStatus\" <> 'Suspended' AND r.\"Status\" IN ('Unreviewed','Pending','Processing','Failed')");
        Assert.True(requestedOnly <= requested);
        Assert.Equal(suspendedCount, (await Run(status: "Suspended")).TotalCount);
        Assert.Equal(requestedOnly, (await Run(status: "DeletionRequested")).TotalCount);
        Assert.Equal(all.TotalCount - requestedOnly - suspendedCount, (await Run(status: "Active")).TotalCount);
        Assert.Equal(all.Items.Take(2).Select(item => item.UserId), (await Run(size: 2)).Items.Select(item => item.UserId));
        var sample = all.Items[0];
        Assert.Contains((await Run(search: sample.Email.ToUpperInvariant(), size: 100)).Items, item => item.UserId == sample.UserId);
        Assert.Equal(0, (await Run(search: "%")).TotalCount - await Count("SELECT count(*)::int AS \"Value\" FROM public.\"Users\" WHERE strpos(\"FullName\", '%') > 0 OR strpos(\"Email\", '%') > 0"));
        await transaction.RollbackAsync();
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

    private sealed class SingleScope(UserDatabaseScope scope) : ITrustedDatabase
    {
        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) => Task.FromResult(scope);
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
        private readonly string _name = "fr077-users-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync("Admin Person", "admin@fr077.test", DomainRules.Roles.Admin, Base, world.AdminId);
            return world;
        }

        /// <summary>6 users: Admin, ClinicAdmin, Dietitian Maria, and Users Omar (cancelled deletion), Rami (pending), Sara (failed).</summary>
        public static async Task<World> CreateSeededAsync()
        {
            var world = await CreateAsync();
            await world.AddUserAsync("Clinic Manager", "manager@fr077.test", DomainRules.Roles.ClinicAdmin, Base.AddDays(2));
            await world.AddUserAsync("Maria Haddad", "maria.haddad@fr077.test", DomainRules.Roles.Dietitian, Base.AddDays(3));
            var omar = await world.AddUserAsync("Omar Haddad", "omar.h@fr077.test", DomainRules.Roles.User, Base.AddDays(4));
            var rami = await world.AddUserAsync("Rami Nassar", "rami@fr077.test", DomainRules.Roles.User, Base.AddDays(5));
            var sara = await world.AddUserAsync("Sara Khoury", "sara.k@fr077.test", DomainRules.Roles.User, Base.AddDays(6));
            await using var db = world.Context();
            foreach (var (user, status) in new[] { (omar, DeletionRequestStatuses.Cancelled), (rami, DeletionRequestStatuses.Pending), (sara, DeletionRequestStatuses.Failed) })
            {
                db.AccountDeletionRequests.Add(new AccountDeletionRequest { DeletionRequestID = Guid.NewGuid(), UserID = user, RequestedAt = Base, Status = status });
            }

            await db.SaveChangesAsync();
            return world;
        }

        /// <summary>The seeded six plus Lina (Suspended, Pending deletion request) and Karim (Dietitian, Suspended).</summary>
        public static async Task<World> CreateWithSuspensionsAsync()
        {
            var world = await CreateSeededAsync();
            var lina = await world.AddUserAsync("Lina Saad", "lina@fr077.test", DomainRules.Roles.User, Base.AddDays(7));
            var karim = await world.AddUserAsync("Karim Aoun", "karim@fr077.test", DomainRules.Roles.Dietitian, Base.AddDays(8));
            await using var db = world.Context();
            foreach (var user in await db.Users.Where(item => item.UserID == lina || item.UserID == karim).ToListAsync())
            {
                user.AccountStatus = DomainRules.AccountStatuses.Suspended;
                user.SuspendedAt = Base.AddDays(9);
                user.SuspendedByUserID = world.AdminId;
            }

            db.AccountDeletionRequests.Add(new AccountDeletionRequest { DeletionRequestID = Guid.NewGuid(), UserID = lina, RequestedAt = Base, Status = DeletionRequestStatuses.Pending });
            await db.SaveChangesAsync();
            return world;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        public AdminUserDirectoryService Service() => new(this);

        public AdminUsersController Controller(ClaimsPrincipal user) =>
            new(Service(), NullLogger<AdminUsersController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
                ProblemDetailsFactory = new SimpleProblemDetailsFactory(),
            };

        public async Task<Guid> AddUserAsync(string name, string email, string role, DateTime createdAt, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = userId, FullName = name, Email = email, Role = role, CreatedAt = createdAt });
            await db.SaveChangesAsync();
            return userId;
        }
    }
}
