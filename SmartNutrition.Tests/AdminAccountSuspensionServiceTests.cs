using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Admin;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 6A: self-suspension and last-active-Admin rules in the service layer (in memory).</summary>
public class AdminAccountSuspensionServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Exactly_one_admin_cannot_suspend_themselves_and_nothing_changes()
    {
        var world = await World.CreateAsync(admins: 1);
        var admin = world.Admins[0];

        var result = await world.Service().SuspendAsync(AdminActor.ForTests(admin), admin, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(AdminAccountSuspensionService.Messages.Self, result.Message);
        Assert.Equal(DomainRules.AccountStatuses.Active, (await world.UserAsync(admin)).AccountStatus);
        Assert.Equal(0, await world.AuditCountAsync());
        Assert.Equal(0, world.Commits);
    }

    [Fact]
    public async Task Exactly_one_admin_can_still_suspend_and_reactivate_other_accounts()
    {
        var world = await World.CreateAsync(admins: 1);
        var user = await world.AddUserAsync(DomainRules.Roles.User);
        var actor = AdminActor.ForTests(world.Admins[0]);

        var suspended = await world.Service().SuspendAsync(actor, user, CancellationToken.None);
        var reactivated = await world.Service().ReactivateAsync(actor, user, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, suspended.Outcome);
        Assert.Equal(DomainRules.AccountStatuses.Suspended, suspended.Value!.AccountStatus);
        Assert.Equal(world.Admins[0], suspended.Value.SuspendedByUserId);
        Assert.Equal(Now.UtcDateTime, suspended.Value.SuspendedAt);
        Assert.Equal(ClinicManagementOutcome.Ok, reactivated.Outcome);
        var stored = await world.UserAsync(user);
        Assert.Equal(DomainRules.AccountStatuses.Active, stored.AccountStatus);
        Assert.Null(stored.SuspendedAt);
        Assert.Null(stored.SuspendedByUserID);
        Assert.Equal(DomainRules.Roles.User, stored.Role);
        Assert.Equal(2, world.Commits);
    }

    [Fact]
    public async Task One_admin_can_suspend_another_when_an_active_admin_remains()
    {
        var world = await World.CreateAsync(admins: 2);
        var (first, second) = (world.Admins[0], world.Admins[1]);

        var result = await world.Service().SuspendAsync(AdminActor.ForTests(first), second, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var stored = await world.UserAsync(second);
        Assert.Equal(DomainRules.AccountStatuses.Suspended, stored.AccountStatus);
        Assert.Equal(DomainRules.Roles.Admin, stored.Role);
        Assert.Equal(first, stored.SuspendedByUserID);
        Assert.Equal(1, await world.ActiveAdminCountAsync());
    }

    [Fact]
    public async Task With_multiple_admins_self_suspension_is_still_refused()
    {
        var world = await World.CreateAsync(admins: 3);

        var result = await world.Service().SuspendAsync(AdminActor.ForTests(world.Admins[1]), world.Admins[1], CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(AdminAccountSuspensionService.Messages.Self, result.Message);
        Assert.Equal(3, await world.ActiveAdminCountAsync());
    }

    [Fact]
    public async Task The_last_active_admin_can_never_be_suspended()
    {
        // Two admins: the first suspends the second; the first is now the last active admin.
        var world = await World.CreateAsync(admins: 2);
        var (first, second) = (world.Admins[0], world.Admins[1]);
        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().SuspendAsync(AdminActor.ForTests(first), second, CancellationToken.None)).Outcome);

        // The suspended admin cannot act, and the last active admin cannot suspend themselves.
        var bySuspended = await world.Service().SuspendAsync(AdminActor.ForTests(second), first, CancellationToken.None);
        var bySelf = await world.Service().SuspendAsync(AdminActor.ForTests(first), first, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Forbidden, bySuspended.Outcome);
        Assert.Equal(ClinicManagementOutcome.Conflict, bySelf.Outcome);
        Assert.Equal(1, await world.ActiveAdminCountAsync());
        Assert.Equal(DomainRules.AccountStatuses.Active, (await world.UserAsync(first)).AccountStatus);
    }

    [Fact]
    public async Task Last_admin_count_excludes_the_target_and_suspended_admins()
    {
        // The count the last-admin rule uses. Through the service the actor is itself an active admin, so the rule
        // only decides under concurrency (two admins suspending each other); the database enforces it then too.
        var world = await World.CreateAsync(admins: 2);
        var (first, second) = (world.Admins[0], world.Admins[1]);
        await world.AddUserAsync(DomainRules.Roles.ClinicAdmin);
        await using (var db = world.Context())
        {
            Assert.Equal(1, await AdminAccountSuspensionService.CountOtherActiveAdminsAsync(db, first, relational: false, CancellationToken.None));
        }

        await world.Service().SuspendAsync(AdminActor.ForTests(first), second, CancellationToken.None);
        await using (var db = world.Context())
        {
            Assert.Equal(0, await AdminAccountSuspensionService.CountOtherActiveAdminsAsync(db, first, relational: false, CancellationToken.None));
            Assert.Equal(1, await AdminAccountSuspensionService.CountOtherActiveAdminsAsync(db, second, relational: false, CancellationToken.None));
        }
    }

    [Fact]
    public async Task No_one_can_suspend_the_last_active_admin()
    {
        var world = await World.CreateAsync(admins: 3);
        var (a, b, c) = (world.Admins[0], world.Admins[1], world.Admins[2]);
        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().SuspendAsync(AdminActor.ForTests(a), b, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().SuspendAsync(AdminActor.ForTests(a), c, CancellationToken.None)).Outcome);

        Assert.Equal(1, await world.ActiveAdminCountAsync());
        // Nobody can now suspend a: b and c are suspended (cannot act), a cannot suspend itself.
        foreach (var actor in new[] { a, b, c })
        {
            var result = await world.Service().SuspendAsync(AdminActor.ForTests(actor), a, CancellationToken.None);
            Assert.NotEqual(ClinicManagementOutcome.Ok, result.Outcome);
        }

        Assert.Equal(1, await world.ActiveAdminCountAsync());
    }

    [Fact]
    public async Task Reactivation_restores_a_suspended_admin_who_can_then_act_again()
    {
        var world = await World.CreateAsync(admins: 2);
        var (first, second) = (world.Admins[0], world.Admins[1]);
        await world.Service().SuspendAsync(AdminActor.ForTests(first), second, CancellationToken.None);

        var reactivated = await world.Service().ReactivateAsync(AdminActor.ForTests(first), second, CancellationToken.None);
        var actsAgain = await world.Service().SuspendAsync(AdminActor.ForTests(second), first, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, reactivated.Outcome);
        Assert.Equal(DomainRules.Roles.Admin, reactivated.Value!.Role);
        Assert.Equal(ClinicManagementOutcome.Ok, actsAgain.Outcome);
        Assert.Equal(1, await world.ActiveAdminCountAsync());
    }

    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    public async Task Non_admin_actors_cannot_suspend_or_reactivate(string role)
    {
        var world = await World.CreateAsync(admins: 1);
        var caller = await world.AddUserAsync(role);
        var target = await world.AddUserAsync(DomainRules.Roles.User);

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await world.Service().SuspendAsync(AdminActor.ForTests(caller), target, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await world.Service().SuspendAsync(AdminActor.ForTests(caller), world.Admins[0], CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await world.Service().ReactivateAsync(AdminActor.ForTests(caller), target, CancellationToken.None)).Outcome);
        Assert.Equal(0, await world.AuditCountAsync());
    }

    [Fact]
    public async Task Unknown_target_and_repeated_changes_are_refused_without_writes()
    {
        var world = await World.CreateAsync(admins: 1);
        var actor = AdminActor.ForTests(world.Admins[0]);
        var user = await world.AddUserAsync(DomainRules.Roles.User);

        Assert.Equal(ClinicManagementOutcome.NotFound, (await world.Service().SuspendAsync(actor, Guid.NewGuid(), CancellationToken.None)).Outcome);
        Assert.Equal(AdminAccountSuspensionService.Messages.NotSuspended, (await world.Service().ReactivateAsync(actor, user, CancellationToken.None)).Message);
        await world.Service().SuspendAsync(actor, user, CancellationToken.None);
        Assert.Equal(AdminAccountSuspensionService.Messages.AlreadySuspended, (await world.Service().SuspendAsync(actor, user, CancellationToken.None)).Message);
        Assert.Equal(1, await world.AuditCountAsync());
    }

    [Fact]
    public async Task Each_change_is_audited_with_status_and_role_only()
    {
        var world = await World.CreateAsync(admins: 2);
        var actor = AdminActor.ForTests(world.Admins[0]);
        var target = world.Admins[1];

        await world.Service().SuspendAsync(actor, target, CancellationToken.None);
        await world.Service().ReactivateAsync(actor, target, CancellationToken.None);

        await using var db = world.Context();
        var entries = await db.AdminAuditLog.OrderBy(entry => entry.Action == "user.reactivate").ToListAsync();
        Assert.Equal(["user.suspend", "user.reactivate"], entries.Select(entry => entry.Action));
        Assert.All(entries, entry =>
        {
            Assert.Equal(world.Admins[0], entry.ActorUserID);
            Assert.Equal(DomainRules.AdminAudit.User, entry.ResourceType);
            Assert.Equal(target.ToString("D"), entry.ResourceID);
        });
        Assert.Equal("""{"AccountStatus":"Active","Role":"Admin"}""", entries[0].BeforeValues);
        Assert.Equal("""{"AccountStatus":"Suspended","Role":"Admin"}""", entries[0].AfterValues);
        Assert.Equal("""{"AccountStatus":"Suspended","Role":"Admin"}""", entries[1].BeforeValues);
        Assert.Equal("""{"AccountStatus":"Active","Role":"Admin"}""", entries[1].AfterValues);
        foreach (var json in entries.SelectMany(entry => new[] { entry.BeforeValues!, entry.AfterValues! }))
        {
            Assert.Equal(["AccountStatus", "Role"], JsonDocument.Parse(json).RootElement.EnumerateObject().Select(p => p.Name));
        }
    }

    [Fact]
    public void Workflow_stays_off_until_part6c_and_uses_the_database_lock_key()
    {
        var root = AdminAuditServiceTests.RepoRoot();
        var program = File.ReadAllText(Path.Combine(root, "Program.cs"));
        Assert.Contains("builder.Services.AddSingleton(new SmartNutrition.Admin.AdminAccountSuspensionGate(Enabled: false));", program, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(program, "AdminAccountSuspensionGate"));
        var users = Directory.GetFiles(Path.Combine(root, "Controllers"), "*.cs")
            .Where(file => File.ReadAllText(file).Contains("AdminAccountSuspensionService", StringComparison.Ordinal))
            .Select(Path.GetFileName);
        Assert.Equal(["AdminAccountStatusController.cs"], users);

        var script = File.ReadAllText(Path.Combine(root, "Scripts", "ApplyAdminSuspensionSafeguards.sql"));
        Assert.Contains($"pg_advisory_xact_lock({AdminAccountSuspensionService.SuspensionLockKey})", script, StringComparison.Ordinal);
        var source = File.ReadAllText(Path.Combine(root, "Admin", "AdminAccountSuspensionService.cs"));
        Assert.Contains("SELECT pg_advisory_xact_lock({SuspensionLockKey})", source, StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE", source, StringComparison.Ordinal);
        // The role is never written by the service.
        Assert.DoesNotMatch(new System.Text.RegularExpressions.Regex(@"\.Role\s*=[^=]"), source);
    }

    internal sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-6a-" + Guid.NewGuid().ToString("N");

        public List<Guid> Admins { get; } = [];

        public int Commits { get; private set; }

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync(int admins)
        {
            var world = new World();
            for (var i = 0; i < admins; i++)
            {
                world.Admins.Add(await world.AddUserAsync(DomainRules.Roles.Admin));
            }

            return world;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context(), _ =>
            {
                Commits++;
                return Task.CompletedTask;
            }));

        public AdminAccountSuspensionService Service() => new(this, new AdminAuditService(this, new Clock()), new Clock());

        public async Task<User> UserAsync(Guid id)
        {
            await using var db = Context();
            return await db.Users.AsNoTracking().SingleAsync(user => user.UserID == id);
        }

        public async Task<int> AuditCountAsync()
        {
            await using var db = Context();
            return await db.AdminAuditLog.CountAsync();
        }

        public async Task<int> ActiveAdminCountAsync()
        {
            await using var db = Context();
            return await db.Users.CountAsync(user => user.Role == DomainRules.Roles.Admin && user.AccountStatus == DomainRules.AccountStatuses.Active);
        }

        public async Task<Guid> AddUserAsync(string role)
        {
            var id = Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = id, FullName = role + " Person", Email = $"{id:N}@fr077.test", Role = role, CreatedAt = Now.UtcDateTime });
            await db.SaveChangesAsync();
            return id;
        }
    }
}
