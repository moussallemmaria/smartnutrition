using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-078: a System Administrator reviews dietitians and decides Pending ones. In-memory fixtures only.</summary>
public class AdminDietitianVerificationTests
{
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // Listing.
    [Fact]
    public async Task Admin_lists_every_dietitian_Pending_first_with_review_details()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().ListAsync(world.AdminId, null, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var list = result.Value!;
        Assert.Equal(3, list.PendingCount);
        Assert.Equal(6, list.Items.Count);
        Assert.All(list.Items.Take(3), item => Assert.Equal("Pending", item.VerificationStatus));
        Assert.Equal(["Amal Pending", "Sami Suspended", "Wrong Role"], list.Items.Take(3).Select(item => item.FullName));

        var amal = list.Items.Single(item => item.DietitianId == world.PendingId);
        Assert.True(amal.CanDecide);
        Assert.Equal("amal@fr078.test", amal.Email);
        Assert.Equal("Sports Nutrition", amal.Specialization);
        Assert.Equal(["Arabic", "English"], amal.Languages);
        Assert.Equal("Cedar Clinic", amal.ClinicName);
        Assert.True(amal.OffersOnline);
        Assert.Equal(40m, amal.ConsultationPrice);
        Assert.Equal("USD", amal.ConsultationCurrency);

        Assert.False(list.Items.Single(item => item.DietitianId == world.SuspendedPendingId).CanDecide);
        Assert.False(list.Items.Single(item => item.DietitianId == world.WrongRolePendingId).CanDecide);
        Assert.False(list.Items.Single(item => item.DietitianId == world.VerifiedId).CanDecide);
        Assert.False(list.Items.Single(item => item.DietitianId == world.RejectedId).CanDecide);
    }

    [Theory]
    [InlineData("Pending", 3)]
    [InlineData("verified", 2)]
    [InlineData("Rejected", 1)]
    public async Task The_status_filter_uses_only_the_existing_statuses(string status, int expected)
    {
        var world = await World.CreateAsync();

        var result = await world.Service().ListAsync(world.AdminId, status, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal(expected, result.Value!.Items.Count);
        Assert.Equal(3, result.Value.PendingCount);
    }

    [Fact]
    public async Task An_unknown_status_filter_is_refused()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().ListAsync(world.AdminId, "Approved", CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Equal(AdminDietitianVerificationService.Messages.StatusInvalid, result.Message);
    }

    [Fact]
    public async Task The_list_never_contains_credentials_or_medical_data()
    {
        var world = await World.CreateAsync();

        var json = JsonSerializer.Serialize((await world.Service().ListAsync(world.AdminId, null, CancellationToken.None)).Value);

        foreach (var forbidden in new[] { "Password", "Token", "Weight", "Medical", "Allerg", "Payment" })
        {
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
        }
    }

    // Decisions.
    [Fact]
    public async Task Admin_verifies_a_Pending_dietitian_and_the_audit_entry_is_saved_with_it()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().VerifyAsync(AdminActor.ForTests(world.AdminId), world.PendingId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal("Verified", result.Value!.VerificationStatus);
        Assert.False(result.Value.CanDecide);
        Assert.Equal(1, world.Commits);
        Assert.Equal(1, world.SavesWithDietitianAndAudit);
        Assert.Equal(0, world.SavesWithDietitianOnly);

        await using var db = world.Context();
        Assert.Equal("Verified", (await db.Dietitians.SingleAsync(d => d.DietitianID == world.PendingId)).VerificationStatus);
        var entry = await db.AdminAuditLog.SingleAsync();
        Assert.Equal(world.AdminId, entry.ActorUserID);
        Assert.Equal(AdminDietitianVerificationService.VerifyAction, entry.Action);
        Assert.Equal(DomainRules.AdminAudit.User, entry.ResourceType);
        Assert.Equal(world.PendingId.ToString("D"), entry.ResourceID);
        Assert.Equal("Pending", JsonNode.Parse(entry.BeforeValues!)!["VerificationStatus"]!.GetValue<string>());
        Assert.Equal("Verified", JsonNode.Parse(entry.AfterValues!)!["VerificationStatus"]!.GetValue<string>());
    }

    [Fact]
    public async Task Admin_rejects_a_Pending_dietitian_and_the_audit_entry_is_saved_with_it()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().RejectAsync(AdminActor.ForTests(world.AdminId), world.PendingId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal("Rejected", result.Value!.VerificationStatus);
        await using var db = world.Context();
        Assert.Equal("Rejected", (await db.Dietitians.SingleAsync(d => d.DietitianID == world.PendingId)).VerificationStatus);
        var entry = await db.AdminAuditLog.SingleAsync();
        Assert.Equal(AdminDietitianVerificationService.RejectAction, entry.Action);
        Assert.Equal("Rejected", JsonNode.Parse(entry.AfterValues!)!["VerificationStatus"]!.GetValue<string>());
    }

    [Fact]
    public async Task Only_the_verification_status_changes_and_no_role_clinic_or_price_changes()
    {
        var world = await World.CreateAsync();
        static async Task<string> Snapshot(World w)
        {
            await using var db = w.Context();
            return JsonSerializer.Serialize(new
            {
                Users = await db.Users.AsNoTracking().OrderBy(u => u.UserID).Select(u => new { u.UserID, u.Role, u.AccountStatus }).ToListAsync(),
                Dietitians = await db.Dietitians.AsNoTracking().OrderBy(d => d.DietitianID)
                    .Select(d => new { d.DietitianID, d.ClinicID, d.ConsultationPrice, d.ConsultationCurrency, d.Specialization, d.OffersOnline, d.OffersInPerson }).ToListAsync(),
            });
        }

        var before = await Snapshot(world);
        await world.Service().VerifyAsync(AdminActor.ForTests(world.AdminId), world.PendingId, CancellationToken.None);
        Assert.Equal(before, await Snapshot(world));
    }

    [Fact]
    public async Task Decided_statuses_never_change_again()
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        var admin = AdminActor.ForTests(world.AdminId);

        foreach (var (id, message) in new[]
        {
            (world.VerifiedId, AdminDietitianVerificationService.Messages.AlreadyVerified),
            (world.RejectedId, AdminDietitianVerificationService.Messages.AlreadyRejected),
        })
        {
            var verify = await service.VerifyAsync(admin, id, CancellationToken.None);
            var reject = await service.RejectAsync(admin, id, CancellationToken.None);
            Assert.Equal(ClinicManagementOutcome.Conflict, verify.Outcome);
            Assert.Equal(ClinicManagementOutcome.Conflict, reject.Outcome);
            Assert.Equal(message, verify.Message);
        }

        // A second decision on the same dietitian is refused too.
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.VerifyAsync(admin, world.PendingId, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Conflict, (await service.RejectAsync(admin, world.PendingId, CancellationToken.None)).Outcome);
        await using var db = world.Context();
        Assert.Equal(1, await db.AdminAuditLog.CountAsync());
        Assert.Equal("Verified", (await db.Dietitians.SingleAsync(d => d.DietitianID == world.PendingId)).VerificationStatus);
    }

    [Fact]
    public async Task Suspended_wrong_role_unknown_and_empty_targets_are_refused_and_nothing_changes()
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        var admin = AdminActor.ForTests(world.AdminId);

        var suspended = await service.VerifyAsync(admin, world.SuspendedPendingId, CancellationToken.None);
        var wrongRole = await service.VerifyAsync(admin, world.WrongRolePendingId, CancellationToken.None);
        var unknown = await service.VerifyAsync(admin, Guid.NewGuid(), CancellationToken.None);
        var plainUser = await service.VerifyAsync(admin, world.PlainUserId, CancellationToken.None);
        var empty = await service.VerifyAsync(admin, Guid.Empty, CancellationToken.None);

        Assert.Equal((ClinicManagementOutcome.Conflict, AdminDietitianVerificationService.Messages.Suspended), (suspended.Outcome, suspended.Message));
        Assert.Equal((ClinicManagementOutcome.Conflict, AdminDietitianVerificationService.Messages.NotDietitian), (wrongRole.Outcome, wrongRole.Message));
        Assert.Equal(ClinicManagementOutcome.NotFound, unknown.Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, plainUser.Outcome);
        Assert.Equal(ClinicManagementOutcome.Invalid, empty.Outcome);
        await world.AssertUnchangedAsync();
    }

    // Authorization.
    [Fact]
    public async Task Non_admin_roles_cannot_list_or_decide()
    {
        var world = await World.CreateAsync();
        var service = world.Service();

        foreach (var caller in new[] { world.PlainUserId, world.PendingId, world.VerifiedId, world.ClinicAdminId, world.SuspendedAdminId, Guid.NewGuid() })
        {
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListAsync(caller, null, CancellationToken.None)).Outcome);
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.VerifyAsync(AdminActor.ForTests(caller), world.PendingId, CancellationToken.None)).Outcome);
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.RejectAsync(AdminActor.ForTests(caller), world.PendingId, CancellationToken.None)).Outcome);
        }

        // A Pending dietitian cannot verify itself, and a validation message reveals nothing before the role check.
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListAsync(world.PlainUserId, "bogus", CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.VerifyAsync(AdminActor.ForTests(world.PlainUserId), Guid.Empty, CancellationToken.None)).Outcome);
        await world.AssertUnchangedAsync();
    }

    [Fact]
    public async Task Controller_trusts_only_the_token_identity_and_the_stored_role()
    {
        var world = await World.CreateAsync();
        async Task<int?> VerifyStatus(ClaimsPrincipal user, Guid target) =>
            (await world.Controller(user).Verify(target, CancellationToken.None)) switch
            {
                ObjectResult result => result.StatusCode,
                StatusCodeResult result => result.StatusCode,
                var other => throw new InvalidOperationException(other.GetType().Name),
            };

        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).List(null, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).Verify(world.PendingId, CancellationToken.None));

        // The Pending dietitian claims the Admin role in its token: the stored role decides (403).
        Assert.Equal(403, await VerifyStatus(Principal(world.PendingId, DomainRules.Roles.Admin), world.PendingId));
        Assert.Equal(403, await VerifyStatus(Principal(world.ClinicAdminId, DomainRules.Roles.Admin), world.PendingId));
        await world.AssertUnchangedAsync();

        Assert.Equal(200, await VerifyStatus(Principal(world.AdminId), world.PendingId));
        Assert.Equal(409, await VerifyStatus(Principal(world.AdminId), world.PendingId));
        Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).List("Pending", CancellationToken.None));
    }

    [Fact]
    public void Decision_endpoints_take_no_body_so_no_status_role_or_identity_can_be_supplied()
    {
        foreach (var name in new[] { nameof(AdminDietitianVerificationController.Verify), nameof(AdminDietitianVerificationController.Reject) })
        {
            var parameters = typeof(AdminDietitianVerificationController).GetMethod(name)!.GetParameters();
            Assert.Equal([typeof(Guid), typeof(CancellationToken)], parameters.Select(p => p.ParameterType));
            Assert.DoesNotContain(parameters, p => p.GetCustomAttribute<FromBodyAttribute>() is not null);
        }

        Assert.NotNull(typeof(AdminDietitianVerificationController).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>());
        Assert.Null(typeof(AdminDietitianVerificationController).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>());
        Assert.Contains(AdminDietitianVerificationService.Verified, DomainRules.VerificationStatuses.All);
        Assert.Contains(AdminDietitianVerificationService.Rejected, DomainRules.VerificationStatuses.All);
        Assert.Contains(AdminDietitianVerificationService.Pending, DomainRules.VerificationStatuses.All);
    }

    // Failure handling.
    [Fact]
    public async Task If_the_audit_entry_cannot_be_saved_the_status_is_not_changed()
    {
        var world = await World.CreateAsync();
        world.FailAudit = () => throw new DbUpdateException("audit refused");

        var result = await world.Service().VerifyAsync(AdminActor.ForTests(world.AdminId), world.PendingId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Unavailable, result.Outcome);
        Assert.Equal(0, world.Commits);
        Assert.Equal(0, world.SavesWithDietitianOnly);
    }

    [Fact]
    public async Task An_unreachable_or_unconfigured_database_reports_unavailable()
    {
        var world = await World.CreateAsync();
        world.FailBegin = true;
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await world.Service().ListAsync(world.AdminId, null, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await world.Service().VerifyAsync(AdminActor.ForTests(world.AdminId), world.PendingId, CancellationToken.None)).Outcome);

        var unconfigured = new AdminDietitianVerificationService(new Unconfigured(), new AdminAuditService(new Unconfigured(), TimeProvider.System));
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await unconfigured.ListAsync(world.AdminId, null, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await unconfigured.RejectAsync(AdminActor.ForTests(world.AdminId), world.PendingId, CancellationToken.None)).Outcome);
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

    private sealed class Unconfigured : ITrustedDatabase
    {
        public bool IsConfigured => false;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not configured");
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
            var dietitian = tracker.Entries<Dietitian>().Any(entry => entry.State == EntityState.Modified);
            var audit = tracker.Entries<AdminAuditEntry>().Any(entry => entry.State == EntityState.Added);
            if (audit && world.FailAudit is { } fail)
            {
                fail();
            }

            if (dietitian && audit) world.SavesWithDietitianAndAudit++;
            else if (dietitian) world.SavesWithDietitianOnly++;
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr078-verification-" + Guid.NewGuid().ToString("N");
        private string _initial = string.Empty;

        public Guid AdminId { get; } = Guid.NewGuid();
        public Guid SuspendedAdminId { get; private set; }
        public Guid ClinicAdminId { get; private set; }
        public Guid PlainUserId { get; private set; }
        public Guid PendingId { get; private set; }
        public Guid SuspendedPendingId { get; private set; }
        public Guid WrongRolePendingId { get; private set; }
        public Guid VerifiedId { get; private set; }
        public Guid OtherVerifiedId { get; private set; }
        public Guid RejectedId { get; private set; }
        public Action? FailAudit { get; set; }
        public bool FailBegin { get; set; }
        public int SavesWithDietitianAndAudit { get; set; }
        public int SavesWithDietitianOnly { get; set; }
        public int Commits { get; private set; }

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync("Admin Person", "admin@fr078.test", DomainRules.Roles.Admin, id: world.AdminId);
            world.SuspendedAdminId = await world.AddUserAsync("Suspended Admin", "sa@fr078.test", DomainRules.Roles.Admin, DomainRules.AccountStatuses.Suspended);
            world.ClinicAdminId = await world.AddUserAsync("Clinic Admin", "ca@fr078.test", DomainRules.Roles.ClinicAdmin);
            world.PlainUserId = await world.AddUserAsync("Plain User", "user@fr078.test", DomainRules.Roles.User);
            world.PendingId = await world.AddUserAsync("Amal Pending", "amal@fr078.test", DomainRules.Roles.Dietitian);
            world.SuspendedPendingId = await world.AddUserAsync("Sami Suspended", "sami@fr078.test", DomainRules.Roles.Dietitian, DomainRules.AccountStatuses.Suspended);
            world.WrongRolePendingId = await world.AddUserAsync("Wrong Role", "wrong@fr078.test", DomainRules.Roles.User);
            world.VerifiedId = await world.AddUserAsync("Vera Verified", "vera@fr078.test", DomainRules.Roles.Dietitian);
            world.OtherVerifiedId = await world.AddUserAsync("Victor Verified", "victor@fr078.test", DomainRules.Roles.Dietitian);
            world.RejectedId = await world.AddUserAsync("Rita Rejected", "rita@fr078.test", DomainRules.Roles.Dietitian);
            var clinicId = Guid.NewGuid();
            await using (var db = world.Context())
            {
                db.Clinics.Add(new Clinic { ClinicID = clinicId, ClinicName = "Cedar Clinic", ManagerUserID = world.ClinicAdminId, BillingStartMonth = new DateOnly(2027, 1, 1) });
                db.Dietitians.Add(new Dietitian
                {
                    DietitianID = world.PendingId, VerificationStatus = "Pending", Specialization = "Sports Nutrition", ClinicID = clinicId,
                    OffersOnline = true, ConsultationPrice = 40m, ConsultationCurrency = "USD",
                });
                db.DietitianLanguages.Add(new DietitianLanguage { DietitianID = world.PendingId, LanguageName = "English" });
                db.DietitianLanguages.Add(new DietitianLanguage { DietitianID = world.PendingId, LanguageName = "Arabic" });
                db.Dietitians.Add(new Dietitian { DietitianID = world.SuspendedPendingId, VerificationStatus = "Pending" });
                db.Dietitians.Add(new Dietitian { DietitianID = world.WrongRolePendingId, VerificationStatus = "Pending" });
                db.Dietitians.Add(new Dietitian { DietitianID = world.VerifiedId, VerificationStatus = "Verified" });
                db.Dietitians.Add(new Dietitian { DietitianID = world.OtherVerifiedId, VerificationStatus = "Verified" });
                db.Dietitians.Add(new Dietitian { DietitianID = world.RejectedId, VerificationStatus = "Rejected" });
                await db.SaveChangesAsync();
            }

            world.SavesWithDietitianAndAudit = 0;
            world.SavesWithDietitianOnly = 0;
            world._initial = await world.StateAsync();
            return world;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).AddInterceptors(new SaveObserver(this)).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken)
        {
            if (FailBegin)
            {
                throw new UserDatabaseUnavailableException("The trusted database could not be reached.", new TimeoutException());
            }

            return Task.FromResult(UserDatabaseScope.ForTests(Context(), _ =>
            {
                Commits++;
                return Task.CompletedTask;
            }));
        }

        public AdminDietitianVerificationService Service() => new(this, new AdminAuditService(this, TimeProvider.System));

        public AdminDietitianVerificationController Controller(ClaimsPrincipal user) =>
            new(Service(), NullLogger<AdminDietitianVerificationController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
                ProblemDetailsFactory = new SimpleProblemDetailsFactory(),
            };

        public async Task<Guid> AddUserAsync(string name, string email, string role, string status = DomainRules.AccountStatuses.Active, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = userId, FullName = name, Email = email, Role = role, CreatedAt = Base, AccountStatus = status });
            await db.SaveChangesAsync();
            return userId;
        }

        private async Task<string> StateAsync()
        {
            await using var db = Context();
            return JsonSerializer.Serialize(new
            {
                Dietitians = await db.Dietitians.AsNoTracking().OrderBy(d => d.DietitianID).Select(d => new { d.DietitianID, d.VerificationStatus }).ToListAsync(),
                Audit = await db.AdminAuditLog.CountAsync(),
            });
        }

        public async Task AssertUnchangedAsync()
        {
            Assert.Equal(_initial, await StateAsync());
            Assert.Equal(0, SavesWithDietitianAndAudit + SavesWithDietitianOnly);
        }
    }
}
