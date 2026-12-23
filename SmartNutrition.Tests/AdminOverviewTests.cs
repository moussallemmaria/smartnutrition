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

/// <summary>FR-077 Part 3: the read-only System Administrator overview.</summary>
public class AdminOverviewTests
{
    // 2026-12-20 12:00 UTC is 14:00 in Beirut: a Due fee with DueDate 2026-12-10 is overdue, one due 2026-12-25 is not.
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Admin_gets_correct_aggregate_counts()
    {
        var world = await World.CreateSeededAsync();

        var result = await world.Service().GetAsync(world.AdminId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var overview = result.Value!;
        Assert.Equal(Now.UtcDateTime, overview.GeneratedAt);
        Assert.Equal(7, overview.Users.Total);
        Assert.Equal(new Dictionary<string, int> { ["User"] = 3, ["Dietitian"] = 2, ["ClinicAdmin"] = 1, ["Admin"] = 1 }, overview.Users.ByStatus);
        Assert.Equal(2, overview.Dietitians.Total);
        Assert.Equal(new Dictionary<string, int> { ["Pending"] = 1, ["Verified"] = 1, ["Rejected"] = 0 }, overview.Dietitians.ByStatus);
        Assert.Equal(1, overview.Clinics);
        Assert.Equal(3, overview.Appointments.Total);
        Assert.Equal(2, overview.Appointments.ByStatus["Booked"]);
        Assert.Equal(1, overview.Appointments.ByStatus["Cancelled"]);
        Assert.Equal(0, overview.Appointments.ByStatus["Completed"]);
        Assert.Equal(DomainRules.AppointmentStatuses.All, overview.Appointments.ByStatus.Keys);
        Assert.Equal(3, overview.Payments.Total);
        Assert.Equal(2, overview.Payments.ByStatus["Succeeded"]);
        Assert.Equal(1, overview.Payments.ByStatus["Pending"]);
        Assert.Equal(DomainRules.PaymentStatuses.All, overview.Payments.ByStatus.Keys);
        Assert.Equal(1, overview.PendingDietitianApplications);
        Assert.Equal(3, overview.ClinicPlatformFees.Total);
        Assert.Equal(new Dictionary<string, int> { ["Due"] = 2, ["Paid"] = 1, ["Waived"] = 0, ["Overdue"] = 1 }, overview.ClinicPlatformFees.ByStatus);
        Assert.Equal(3, overview.Notifications.Total);
        Assert.Equal(2, overview.Notifications.Sent);
        Assert.Equal(1, overview.Notifications.NotSent);
    }

    [Fact]
    public async Task Empty_platform_reports_zeroes_for_every_known_value()
    {
        var world = await World.CreateAsync();

        var overview = (await world.Service().GetAsync(world.AdminId, CancellationToken.None)).Value!;

        Assert.Equal(1, overview.Users.Total);
        Assert.All(overview.Payments.ByStatus.Values, count => Assert.Equal(0, count));
        Assert.Equal(0, overview.ClinicPlatformFees.ByStatus["Overdue"]);
        Assert.Equal(0, overview.Notifications.Total);
    }

    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    public async Task Every_other_role_is_refused(string role)
    {
        var world = await World.CreateSeededAsync();
        var userId = await world.AddUserAsync(role);

        var result = await world.Service().GetAsync(userId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Forbidden, result.Outcome);
        Assert.Null(result.Value);
        Assert.Equal(AdminOverviewService.Messages.Forbidden, result.Message);
    }

    [Fact]
    public async Task Unknown_and_demoted_accounts_are_refused()
    {
        var world = await World.CreateAsync();
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await world.Service().GetAsync(Guid.NewGuid(), CancellationToken.None)).Outcome);

        await using (var db = world.Context())
        {
            (await db.Users.SingleAsync(user => user.UserID == world.AdminId)).Role = DomainRules.Roles.ClinicAdmin;
            await db.SaveChangesAsync();
        }

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await world.Service().GetAsync(world.AdminId, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Unconfigured_trusted_database_is_unavailable()
    {
        var world = await World.CreateAsync();
        world.Configured = false;

        Assert.Equal(ClinicManagementOutcome.Unavailable, (await world.Service().GetAsync(world.AdminId, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Endpoint_returns_200_for_the_admin_identity_from_the_token()
    {
        var world = await World.CreateSeededAsync();

        var ok = Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Get(CancellationToken.None));

        Assert.Equal(7, Assert.IsType<AdminOverviewResponse>(ok.Value).Users.Total);
    }

    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    public async Task Endpoint_returns_403_for_other_roles_even_with_a_client_admin_role_claim(string role)
    {
        var world = await World.CreateSeededAsync();
        var userId = await world.AddUserAsync(role);

        // A role claim saying Admin is ignored: only the stored role counts.
        var result = await world.Controller(Principal(userId, extraRole: DomainRules.Roles.Admin)).Get(CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, problem.StatusCode);
        Assert.IsNotType<AdminOverviewResponse>(problem.Value);
    }

    [Fact]
    public async Task Endpoint_returns_401_without_a_validated_identity()
    {
        var world = await World.CreateSeededAsync();

        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).Get(CancellationToken.None));
        // An identity from another scheme carrying the admin's id is not accepted either.
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, world.AdminId.ToString())], "Cookies"));
        Assert.IsType<UnauthorizedResult>(await world.Controller(forged).Get(CancellationToken.None));
    }

    [Fact]
    public void Response_contains_only_counts()
    {
        // Every leaf of the response is an integer count, a status-keyed count map, or the generation time.
        static void Check(Type type)
        {
            foreach (var property in type.GetProperties())
            {
                var t = property.PropertyType;
                if (t == typeof(int) || t == typeof(IReadOnlyDictionary<string, int>) || (type == typeof(AdminOverviewResponse) && property.Name == "GeneratedAt"))
                {
                    continue;
                }

                Assert.True(t == typeof(CountBreakdown) || t == typeof(NotificationCounts), $"{type.Name}.{property.Name} is {t.Name}");
                Check(t);
            }
        }

        Check(typeof(AdminOverviewResponse));
        Assert.DoesNotContain(typeof(AdminOverviewResponse).GetProperties(), property => property.Name.Contains("Activity", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Serialized_overview_contains_no_personal_or_payment_data()
    {
        var world = await World.CreateSeededAsync();

        var json = JsonSerializer.Serialize((await world.Service().GetAsync(world.AdminId, CancellationToken.None)).Value);

        foreach (var secret in new[] { "@fr077.test", "Person", "Reminder text", "North Clinic", "123.45", "ref-secret", "Applicant" })
        {
            Assert.DoesNotContain(secret, json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Service_and_endpoint_are_registered_admin_only_and_read_only()
    {
        var program = File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Program.cs"));
        Assert.Contains("builder.Services.AddScoped<SmartNutrition.Admin.AdminOverviewService>();", program, StringComparison.Ordinal);

        var controller = typeof(AdminOverviewController);
        Assert.NotEmpty(controller.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true));
        var route = Assert.Single(controller.GetCustomAttributes(typeof(RouteAttribute), true).Cast<RouteAttribute>());
        Assert.Equal("api/admin/overview", route.Template);
        var actions = controller.GetMethods().Where(method => method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), true).Length > 0).ToArray();
        var action = Assert.Single(actions);
        Assert.NotEmpty(action.GetCustomAttributes(typeof(HttpGetAttribute), true));
        // Read-only: the service never touches the audit log or any write path.
        var source = File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Admin", "AdminOverviewService.cs"));
        Assert.DoesNotContain("SaveChanges", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ExecuteSql", source, StringComparison.Ordinal);
        Assert.DoesNotContain("AdminAuditLog", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ActivityLogs", source, StringComparison.Ordinal);
    }

    /// <summary>
    /// The real query against the isolated project through the trusted login, in a rolled-back transaction: the
    /// totals equal plain COUNT(*) of each table (no RLS-hidden rows). Returns early without the isolated
    /// configuration unless FR077_REQUIRE_DB=1.
    /// </summary>
    [Fact]
    public async Task Overview_matches_table_counts_in_the_isolated_database()
    {
        if (!IsolatedTrusted.TryConnectionString(out var cs)) return;
        await using var connection = new NpgsqlConnection(cs);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection).Options);
        db.Database.UseTransaction(transaction);
        var trusted = new SingleScope(UserDatabaseScope.ForTests(db));
        var admin = await db.Users.AsNoTracking().Where(user => user.Role == DomainRules.Roles.Admin).Select(user => user.UserID).FirstAsync();

        var result = await new AdminOverviewService(trusted, TimeProvider.System).GetAsync(admin, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var overview = result.Value!;
        // The service disposed its context; count on a second one in the same transaction.
        await using var counts = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection).Options);
        counts.Database.UseTransaction(transaction);
        async Task<int> Count(string sql) => await counts.Database.SqlQueryRaw<int>(sql).SingleAsync();
        Assert.Equal(await Count("SELECT count(*)::int AS \"Value\" FROM public.\"Users\""), overview.Users.Total);
        Assert.Equal(await Count("SELECT count(*)::int AS \"Value\" FROM public.\"Dietitians\""), overview.Dietitians.Total);
        Assert.Equal(await Count("SELECT count(*)::int AS \"Value\" FROM public.\"Clinics\""), overview.Clinics);
        Assert.Equal(await Count("SELECT count(*)::int AS \"Value\" FROM public.\"Appointments\""), overview.Appointments.Total);
        Assert.Equal(await Count("SELECT count(*)::int AS \"Value\" FROM public.\"Payments\""), overview.Payments.Total);
        Assert.Equal(await Count("SELECT count(*)::int AS \"Value\" FROM public.\"DietitianApplications\" WHERE \"Status\" = 'Pending'"), overview.PendingDietitianApplications);
        Assert.Equal(await Count("SELECT count(*)::int AS \"Value\" FROM public.\"ClinicPlatformFees\""), overview.ClinicPlatformFees.Total);
        Assert.Equal(await Count("SELECT count(*)::int AS \"Value\" FROM public.\"Notifications\""), overview.Notifications.Total);
        Assert.Equal(overview.Users.Total, overview.Users.ByStatus.Values.Sum());
        Assert.Equal(overview.Payments.Total, overview.Payments.ByStatus.Values.Sum());
        await transaction.RollbackAsync();
    }

    private static ClaimsPrincipal Principal(Guid userId, string? extraRole = null)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };
        if (extraRole is not null)
        {
            claims.Add(new Claim(ClaimTypes.Role, extraRole));
            claims.Add(new Claim("app_role", extraRole));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, SupabaseAccessTokenValidator.AuthenticationType));
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class SingleScope(UserDatabaseScope scope) : ITrustedDatabase
    {
        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) => Task.FromResult(scope);
    }

    private sealed class SimpleProblemDetailsFactory : ProblemDetailsFactory
    {
        public override ProblemDetails CreateProblemDetails(HttpContext httpContext, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new() { Status = statusCode, Title = title, Type = type, Detail = detail, Instance = instance };

        public override ValidationProblemDetails CreateValidationProblemDetails(HttpContext httpContext, ModelStateDictionary modelStateDictionary, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new(modelStateDictionary) { Status = statusCode, Title = title };
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-overview-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();

        public bool Configured { get; set; } = true;

        public bool IsConfigured => Configured;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync(DomainRules.Roles.Admin, world.AdminId);
            return world;
        }

        /// <summary>7 users (3 User, 2 Dietitian, 1 ClinicAdmin, 1 Admin), 1 clinic, and records of every kind.</summary>
        public static async Task<World> CreateSeededAsync()
        {
            var world = await CreateAsync();
            var users = new[]
            {
                await world.AddUserAsync(DomainRules.Roles.User),
                await world.AddUserAsync(DomainRules.Roles.User),
                await world.AddUserAsync(DomainRules.Roles.User),
            };
            var manager = await world.AddUserAsync(DomainRules.Roles.ClinicAdmin);
            var verified = await world.AddUserAsync(DomainRules.Roles.Dietitian);
            var pending = await world.AddUserAsync(DomainRules.Roles.Dietitian);
            var clinicId = Guid.NewGuid();
            await using var db = world.Context();
            db.Clinics.Add(new Clinic { ClinicID = clinicId, ClinicName = "North Clinic", ManagerUserID = manager, BillingStartMonth = new DateOnly(2026, 10, 1) });
            db.Dietitians.Add(new Dietitian { DietitianID = verified, Specialization = "Sports", VerificationStatus = "Verified", ClinicID = clinicId });
            db.Dietitians.Add(new Dietitian { DietitianID = pending, Specialization = "Clinical", VerificationStatus = "Pending" });
            db.DietitianApplications.Add(new DietitianApplication { ApplicationID = Guid.NewGuid(), ApplicantUserID = users[0], FullName = "Applicant Person", Email = "a@fr077.test", Specialization = "x", Status = "Pending" });
            db.DietitianApplications.Add(new DietitianApplication { ApplicationID = Guid.NewGuid(), ApplicantUserID = users[1], FullName = "Applicant Person", Email = "b@fr077.test", Specialization = "x", Status = "Rejected" });
            foreach (var (status, user) in new[] { ("Booked", users[0]), ("Booked", users[1]), ("Cancelled", users[2]) })
            {
                db.Appointments.Add(new Appointment { AppointmentID = Guid.NewGuid(), UserID = user, DietitianID = verified, StartsAt = Now.UtcDateTime, EndsAt = Now.UtcDateTime.AddHours(1), Status = status, ConsultationCurrency = "USD" });
            }

            foreach (var status in new[] { "Succeeded", "Succeeded", "Pending" })
            {
                db.Payments.Add(new Payment { PaymentID = Guid.NewGuid(), UserID = users[0], Amount = 123.45m, Currency = "USD", Method = "Card", Purpose = "Deposit", Status = status, ProviderReference = "ref-secret", CreatedAt = Now.UtcDateTime });
            }

            foreach (var (status, due) in new[] { ("Due", new DateOnly(2026, 12, 10)), ("Due", new DateOnly(2026, 12, 25)), ("Paid", new DateOnly(2026, 11, 10)) })
            {
                db.ClinicPlatformFees.Add(new ClinicPlatformFee { FeeID = Guid.NewGuid(), ClinicID = clinicId, PeriodStart = new DateOnly(due.Year, due.Month, 1), PeriodEnd = new DateOnly(due.Year, due.Month, 1).AddMonths(1).AddDays(-1), Amount = 123.45m, Currency = "USD", Status = status, DueDate = due, CreatedAt = Now.UtcDateTime });
            }

            foreach (var sent in new DateTime?[] { Now.UtcDateTime, Now.UtcDateTime, null })
            {
                db.Notifications.Add(new Notification { NotificationID = Guid.NewGuid(), UserID = users[0], Message = "Reminder text", NotificationType = "AppointmentReminder", SentAt = sent });
            }

            db.ActivityLogs.Add(new ActivityLog { ActivityID = Guid.NewGuid(), UserID = users[0] });
            await db.SaveChangesAsync();
            return world;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        public AdminOverviewService Service() => new(this, new Clock());

        public AdminOverviewController Controller(ClaimsPrincipal user) =>
            new(Service(), NullLogger<AdminOverviewController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
                ProblemDetailsFactory = new SimpleProblemDetailsFactory(),
            };

        public async Task<Guid> AddUserAsync(string role, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = userId, FullName = role + " Person", Email = $"{userId:N}@fr077.test", Role = role, CreatedAt = Now.UtcDateTime });
            await db.SaveChangesAsync();
            return userId;
        }
    }
}
