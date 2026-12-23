using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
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

/// <summary>FR-077 Part 8C: a System Administrator makes an existing ClinicAdmin the manager of a clinic.</summary>
public class AdminClinicManagerAssignmentTests
{
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static AdminAssignClinicManagerRequest Request(Guid? manager) => new() { ManagerUserId = manager };

    private static Task<ClinicManagementResult<AdminClinicSummary>> Assign(World world, Guid clinicId, Guid? manager, Guid? caller = null) =>
        world.Service().AssignAsync(AdminActor.ForTests(caller ?? world.AdminId), clinicId, Request(manager), CancellationToken.None);

    // Successful assignment.
    [Fact]
    public async Task An_unassigned_clinic_gets_an_existing_active_ClinicAdmin_as_manager()
    {
        var world = await World.CreateAsync();

        var result = await Assign(world, world.PlaceholderClinicId, world.NadaId);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var summary = result.Value!;
        Assert.Equal(world.PlaceholderClinicId, summary.ClinicId);
        Assert.Equal("New Clinic", summary.Name);
        Assert.Equal(AdminClinicManagerStatuses.Assigned, summary.ManagerStatus);
        Assert.Equal(world.NadaId, summary.Manager!.UserId);
        Assert.Equal("Nada Manager", summary.Manager.DisplayName);
        Assert.Equal("nada@fr077.test", summary.Manager.Email);

        await using var db = world.Context();
        Assert.Equal(world.NadaId, (await db.Clinics.AsNoTracking().SingleAsync(c => c.ClinicID == world.PlaceholderClinicId)).ManagerUserID);

        // The directory now shows the clinic as Assigned to Nada.
        var listed = Assert.Single((await new AdminClinicDirectoryService(world).ListAsync(world.AdminId, "new clinic", null, null, CancellationToken.None)).Value!.Items);
        Assert.Equal(AdminClinicManagerStatuses.Assigned, listed.ManagerStatus);
        Assert.Equal(world.NadaId, listed.Manager!.UserId);
    }

    [Fact]
    public async Task The_new_manager_gains_the_FR071_clinic_and_the_placeholder_admin_gains_nothing()
    {
        var world = await World.CreateAsync();
        var clinics = new ClinicManagementService(world, TimeProvider.System);
        Assert.Empty((await clinics.ListAsync(world.NadaId, CancellationToken.None)).Value!.Clinics);

        await Assign(world, world.PlaceholderClinicId, world.NadaId);

        Assert.Equal([world.PlaceholderClinicId], (await clinics.ListAsync(world.NadaId, CancellationToken.None)).Value!.Clinics.Select(c => c.ClinicId));
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await clinics.ListAsync(world.AdminId, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task An_assigned_clinic_can_be_moved_to_another_ClinicAdmin()
    {
        var world = await World.CreateAsync();
        await Assign(world, world.PlaceholderClinicId, world.NadaId);

        var moved = await Assign(world, world.PlaceholderClinicId, world.HadiId);

        Assert.Equal(ClinicManagementOutcome.Ok, moved.Outcome);
        Assert.Equal(world.HadiId, moved.Value!.Manager!.UserId);
    }

    [Fact]
    public async Task Only_the_manager_changes_and_billing_fees_and_dietitians_are_untouched()
    {
        var world = await World.CreateAsync();
        static async Task<string> Snapshot(World w)
        {
            await using var db = w.Context();
            return JsonSerializer.Serialize(new
            {
                Clinics = await db.Clinics.AsNoTracking().OrderBy(c => c.ClinicID).Select(c => new { c.ClinicID, c.ClinicName, c.Address, c.BillingStartMonth }).ToListAsync(),
                Fees = await db.ClinicPlatformFees.AsNoTracking().OrderBy(f => f.FeeID).Select(f => new { f.FeeID, f.ClinicID, f.Status, f.Amount }).ToListAsync(),
                Dietitians = await db.Dietitians.AsNoTracking().OrderBy(d => d.DietitianID).Select(d => new { d.DietitianID, d.ClinicID }).ToListAsync(),
            });
        }

        var before = await Snapshot(world);
        Assert.Equal(ClinicManagementOutcome.Ok, (await Assign(world, world.PlaceholderClinicId, world.NadaId)).Outcome);
        Assert.Equal(before, await Snapshot(world));
    }

    // No role changes.
    [Fact]
    public async Task No_role_or_account_status_ever_changes()
    {
        var world = await World.CreateAsync();
        static async Task<string> Accounts(World w)
        {
            await using var db = w.Context();
            return JsonSerializer.Serialize(await db.Users.AsNoTracking().OrderBy(u => u.UserID).Select(u => new { u.UserID, u.Role, u.AccountStatus }).ToListAsync());
        }

        var before = await Accounts(world);
        await Assign(world, world.PlaceholderClinicId, world.NadaId);
        foreach (var target in new[] { world.PlainUserId, world.DietitianId, world.OtherAdminId, world.SuspendedClinicAdminId, Guid.NewGuid() })
        {
            await Assign(world, world.PlaceholderClinicId, target);
        }

        Assert.Equal(before, await Accounts(world));
    }

    // Invalid targets.
    [Fact]
    public async Task User_Dietitian_and_Admin_targets_are_refused_and_nothing_changes()
    {
        var world = await World.CreateAsync();
        foreach (var target in new[] { world.PlainUserId, world.DietitianId, world.OtherAdminId, world.AdminId })
        {
            var result = await Assign(world, world.PlaceholderClinicId, target);
            Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
            Assert.Equal(AdminClinicManagerAssignmentService.Messages.NotClinicAdmin, result.Message);
        }

        await world.AssertUnchangedAsync();
    }

    [Fact]
    public async Task A_suspended_ClinicAdmin_is_refused()
    {
        var world = await World.CreateAsync();
        var result = await Assign(world, world.PlaceholderClinicId, world.SuspendedClinicAdminId);
        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(AdminClinicManagerAssignmentService.Messages.Suspended, result.Message);
        await world.AssertUnchangedAsync();
    }

    [Fact]
    public async Task Assigning_the_current_manager_again_is_refused()
    {
        var world = await World.CreateAsync();
        await Assign(world, world.PlaceholderClinicId, world.NadaId);
        var again = await Assign(world, world.PlaceholderClinicId, world.NadaId);
        Assert.Equal(ClinicManagementOutcome.Conflict, again.Outcome);
        Assert.Equal(AdminClinicManagerAssignmentService.Messages.AlreadyManager, again.Message);
        await using var db = world.Context();
        Assert.Equal(1, await db.AdminAuditLog.CountAsync());
    }

    // Unknown clinic and user.
    [Fact]
    public async Task Unknown_clinic_and_unknown_user_are_not_found()
    {
        var world = await World.CreateAsync();

        var clinic = await Assign(world, Guid.NewGuid(), world.NadaId);
        var user = await Assign(world, world.PlaceholderClinicId, Guid.NewGuid());

        Assert.Equal(ClinicManagementOutcome.NotFound, clinic.Outcome);
        Assert.Equal(AdminClinicManagerAssignmentService.Messages.ClinicNotFound, clinic.Message);
        Assert.Equal(ClinicManagementOutcome.NotFound, user.Outcome);
        Assert.Equal(AdminClinicManagerAssignmentService.Messages.UserNotFound, user.Message);
        await world.AssertUnchangedAsync();
    }

    [Fact]
    public async Task Missing_or_empty_ids_are_invalid()
    {
        var world = await World.CreateAsync();

        var noManager = await Assign(world, world.PlaceholderClinicId, null);
        var emptyManager = await Assign(world, world.PlaceholderClinicId, Guid.Empty);
        var emptyClinic = await Assign(world, Guid.Empty, world.NadaId);
        var noBody = await world.Service().AssignAsync(AdminActor.ForTests(world.AdminId), world.PlaceholderClinicId, null, CancellationToken.None);

        Assert.Equal(["managerUserId"], noManager.Errors!.Keys);
        Assert.Equal(["managerUserId"], emptyManager.Errors!.Keys);
        Assert.Equal(["clinicId"], emptyClinic.Errors!.Keys);
        Assert.Equal(["managerUserId"], noBody.Errors!.Keys);
        Assert.All(new[] { noManager, emptyManager, emptyClinic, noBody }, result => Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome));
        await world.AssertUnchangedAsync();
    }

    // Unexpected request fields.
    [Theory]
    [InlineData("role", "\"ClinicAdmin\"")]
    [InlineData("clinicId", "\"b0000000-0000-4000-8000-000000000001\"")]
    [InlineData("actorUserId", "\"b0000000-0000-4000-8000-000000000001\"")]
    [InlineData("billingStartMonth", "\"2026-01-01\"")]
    [InlineData("promote", "true")]
    public void Unexpected_request_fields_are_refused(string property, string value)
    {
        var json = $"{{\"managerUserId\":\"b0000000-0000-4000-8000-000000000002\",\"{property}\":{value}}}";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminAssignClinicManagerRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var ok = JsonSerializer.Deserialize<AdminAssignClinicManagerRequest>("{\"managerUserId\":\"b0000000-0000-4000-8000-000000000002\"}", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(Guid.Parse("b0000000-0000-4000-8000-000000000002"), ok.ManagerUserId);
        Assert.Equal(["ManagerUserId"], typeof(AdminAssignClinicManagerRequest).GetProperties().Select(p => p.Name));
        var handling = Assert.Single(typeof(AdminAssignClinicManagerRequest).GetCustomAttributes(typeof(JsonUnmappedMemberHandlingAttribute), false).Cast<JsonUnmappedMemberHandlingAttribute>());
        Assert.Equal(JsonUnmappedMemberHandling.Disallow, handling.UnmappedMemberHandling);
    }

    // Unauthorized callers.
    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    public async Task Other_caller_roles_are_refused_before_validation(string role)
    {
        var world = await World.CreateAsync();
        var caller = await world.AddUserAsync("Caller", "caller@fr077.test", role);

        var valid = await Assign(world, world.PlaceholderClinicId, world.NadaId, caller);
        var invalid = await Assign(world, Guid.Empty, null, caller);

        Assert.Equal(ClinicManagementOutcome.Forbidden, valid.Outcome);
        Assert.Equal(AdminClinicManagerAssignmentService.Messages.Forbidden, valid.Message);
        Assert.Equal(ClinicManagementOutcome.Forbidden, invalid.Outcome);
        Assert.Null(invalid.Errors);
        await world.AssertUnchangedAsync();
    }

    [Fact]
    public async Task A_ClinicAdmin_cannot_assign_themselves_and_unknown_or_suspended_admins_are_refused()
    {
        var world = await World.CreateAsync();
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await Assign(world, world.PlaceholderClinicId, world.NadaId, world.NadaId)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await Assign(world, world.PlaceholderClinicId, world.NadaId, Guid.NewGuid())).Outcome);
        var suspendedAdmin = await world.AddUserAsync("Suspended Admin", "sa@fr077.test", DomainRules.Roles.Admin, DomainRules.AccountStatuses.Suspended);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await Assign(world, world.PlaceholderClinicId, world.NadaId, suspendedAdmin)).Outcome);
        await world.AssertUnchangedAsync();
    }

    [Fact]
    public async Task Endpoint_answers_200_400_401_403_404_and_409()
    {
        var world = await World.CreateAsync();
        AdminClinicsController As(ClaimsPrincipal user) => world.Controller(user);

        var ok = Assert.IsType<OkObjectResult>(await As(Principal(world.AdminId)).AssignManager(world.PlaceholderClinicId, Request(world.NadaId), CancellationToken.None));
        Assert.Equal(world.NadaId, Assert.IsType<AdminClinicSummary>(ok.Value).Manager!.UserId);

        async Task<int?> Status(ClaimsPrincipal user, Guid clinic, Guid? manager) =>
            Assert.IsAssignableFrom<ObjectResult>(await As(user).AssignManager(clinic, Request(manager), CancellationToken.None)).StatusCode;

        Assert.Equal(StatusCodes.Status400BadRequest, await Status(Principal(world.AdminId), world.PlaceholderClinicId, null));
        Assert.Equal(StatusCodes.Status404NotFound, await Status(Principal(world.AdminId), Guid.NewGuid(), world.HadiId));
        Assert.Equal(StatusCodes.Status409Conflict, await Status(Principal(world.AdminId), world.PlaceholderClinicId, world.PlainUserId));
        // A Clinic Admin whose token claims Admin is still refused: only the stored role counts.
        Assert.Equal(StatusCodes.Status403Forbidden, await Status(Principal(world.HadiId, claimedRole: DomainRules.Roles.Admin), world.PlaceholderClinicId, world.HadiId));

        Assert.IsType<UnauthorizedResult>(await As(new ClaimsPrincipal(new ClaimsIdentity())).AssignManager(world.PlaceholderClinicId, Request(world.HadiId), CancellationToken.None));
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, world.AdminId.ToString())], "Cookies"));
        Assert.IsType<UnauthorizedResult>(await As(forged).AssignManager(world.PlaceholderClinicId, Request(world.HadiId), CancellationToken.None));

        await using var db = world.Context();
        Assert.Equal(world.NadaId, (await db.Clinics.SingleAsync(c => c.ClinicID == world.PlaceholderClinicId)).ManagerUserID);
    }

    // Audit.
    [Fact]
    public async Task The_assignment_is_audited_with_the_before_and_after_manager_only()
    {
        var world = await World.CreateAsync();
        await Assign(world, world.PlaceholderClinicId, world.NadaId);
        await Assign(world, world.PlaceholderClinicId, world.HadiId);

        await using var db = world.Context();
        var entries = await db.AdminAuditLog.AsNoTracking().OrderBy(e => e.OccurredAt).ToListAsync();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry =>
        {
            Assert.Equal(world.AdminId, entry.ActorUserID);
            Assert.Equal("clinic.assign_manager", entry.Action);
            Assert.Equal(DomainRules.AdminAudit.Clinic, entry.ResourceType);
            Assert.Equal(world.PlaceholderClinicId.ToString("D"), entry.ResourceID);
            Assert.DoesNotContain("@", entry.BeforeValues + entry.AfterValues, StringComparison.Ordinal);
            Assert.DoesNotContain("Manager\"", entry.BeforeValues + entry.AfterValues, StringComparison.Ordinal);
        });

        var first = entries.Single(e => JsonNode.Parse(e.AfterValues!)!["ManagerUserID"]!.GetValue<string>() == world.NadaId.ToString("D"));
        Assert.Equal(["ManagerUserID", "ManagerStatus"], JsonNode.Parse(first.BeforeValues!)!.AsObject().Select(p => p.Key));
        Assert.Equal(world.AdminId.ToString("D"), (string?)JsonNode.Parse(first.BeforeValues!)!["ManagerUserID"]);
        Assert.Equal(AdminClinicManagerStatuses.Unassigned, (string?)JsonNode.Parse(first.BeforeValues!)!["ManagerStatus"]);
        Assert.Equal(["ManagerUserID", "ManagerStatus"], JsonNode.Parse(first.AfterValues!)!.AsObject().Select(p => p.Key));
        Assert.Equal(AdminClinicManagerStatuses.Assigned, (string?)JsonNode.Parse(first.AfterValues!)!["ManagerStatus"]);

        var second = entries.Single(e => e != first);
        Assert.Equal(world.NadaId.ToString("D"), (string?)JsonNode.Parse(second.BeforeValues!)!["ManagerUserID"]);
        Assert.Equal(AdminClinicManagerStatuses.Assigned, (string?)JsonNode.Parse(second.BeforeValues!)!["ManagerStatus"]);
        Assert.Equal(world.HadiId.ToString("D"), (string?)JsonNode.Parse(second.AfterValues!)!["ManagerUserID"]);
    }

    [Fact]
    public async Task Refusals_write_no_audit_entry()
    {
        var world = await World.CreateAsync();
        await Assign(world, world.PlaceholderClinicId, world.PlainUserId);
        await Assign(world, Guid.NewGuid(), world.NadaId);
        await Assign(world, world.PlaceholderClinicId, world.NadaId, world.PlainUserId);
        await world.AssertUnchangedAsync();
    }

    // Audit failure rolls back the assignment.
    [Theory]
    [InlineData("admin_audit_log_requires_trusted_backend", ClinicManagementOutcome.Unavailable)]
    [InlineData("admin_audit_log_requires_system_administrator", ClinicManagementOutcome.Forbidden)]
    [InlineData("admin_audit_log_sensitive_value", ClinicManagementOutcome.Unavailable)]
    public async Task A_database_refusal_of_the_audit_entry_keeps_the_previous_manager(string databaseMessage, ClinicManagementOutcome outcome)
    {
        var world = await World.CreateAsync();
        world.FailAudit = () => throw new DbUpdateException("refused", new PostgresException(databaseMessage, "ERROR", "ERROR", "P0001"));

        var result = await Assign(world, world.PlaceholderClinicId, world.NadaId);

        Assert.Equal(outcome, result.Outcome);
        Assert.Null(result.Value);
        await world.AssertUnchangedAsync();
        Assert.Equal(0, world.Commits);
    }

    [Fact]
    public async Task A_connection_failure_while_auditing_keeps_the_previous_manager()
    {
        foreach (var failure in new Func<Exception>[] { () => new NpgsqlException("connection reset"), () => new TimeoutException(), () => new DbUpdateException("lost") })
        {
            var world = await World.CreateAsync();
            world.FailAudit = () => throw failure();
            var result = await Assign(world, world.PlaceholderClinicId, world.NadaId);
            Assert.Equal(ClinicManagementOutcome.Unavailable, result.Outcome);
            Assert.Equal(AdminClinicManagerAssignmentService.Messages.Unavailable, result.Message);
            await world.AssertUnchangedAsync();
        }
    }

    [Fact]
    public async Task The_change_and_its_entry_are_saved_together_and_committed_once()
    {
        var world = await World.CreateAsync();
        Assert.Equal(ClinicManagementOutcome.Ok, (await Assign(world, world.PlaceholderClinicId, world.NadaId)).Outcome);
        Assert.Equal(1, world.SavesWithClinicAndAudit);
        Assert.Equal(0, world.SavesWithClinicOnly);
        Assert.Equal(1, world.Commits);
    }

    [Fact]
    public async Task Database_unavailable_is_reported_and_nothing_changes()
    {
        var notConfigured = new AdminClinicManagerAssignmentService(new Unconfigured(), new AdminAuditService(new Unconfigured(), TimeProvider.System));
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await notConfigured.AssignAsync(AdminActor.ForTests(Guid.NewGuid()), Guid.NewGuid(), Request(Guid.NewGuid()), CancellationToken.None)).Outcome);

        var world = await World.CreateAsync();
        world.FailBegin = true;
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await Assign(world, world.PlaceholderClinicId, world.NadaId)).Outcome);
        world.FailBegin = false;
        await world.AssertUnchangedAsync();
    }

    // Wiring.
    [Fact]
    public void Endpoint_is_an_admin_put_with_the_clinic_in_the_path_and_only_the_manager_in_the_body()
    {
        var root = AdminAuditServiceTests.RepoRoot();
        var program = File.ReadAllText(Path.Combine(root, "Program.cs"));
        Assert.Contains("builder.Services.AddScoped<SmartNutrition.Admin.AdminClinicManagerAssignmentService>();", program, StringComparison.Ordinal);
        Assert.Contains("AdminAccountSuspensionGate(Enabled: false)", program, StringComparison.Ordinal);

        var action = typeof(AdminClinicsController).GetMethod(nameof(AdminClinicsController.AssignManager))!;
        var put = Assert.Single(action.GetCustomAttributes(typeof(HttpPutAttribute), true).Cast<HttpPutAttribute>());
        Assert.Equal("{clinicId:guid}/manager", put.Template);
        Assert.Equal(["clinicId", "request", "cancellationToken"], action.GetParameters().Select(p => p.Name));
        Assert.Empty(action.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true));
        Assert.Empty(action.GetCustomAttributes(typeof(AllowSuspendedAccountAttribute), true));

        var source = File.ReadAllText(Path.Combine(root, "Admin", "AdminClinicManagerAssignmentService.cs"));
        var code = string.Join('\n', source.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        Assert.DoesNotMatch(@"\.Role\s*=(?!=)", code);
        Assert.DoesNotMatch(@"\.AccountStatus\s*=(?!=)", code);
        Assert.DoesNotContain("BillingStartMonth", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ClinicPlatformFee", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Dietitians", code, StringComparison.Ordinal);
        Assert.Contains("pg_advisory_xact_lock({AssignmentLockKey})", source, StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE", source, StringComparison.Ordinal);
        Assert.Equal(770603, AdminClinicManagerAssignmentService.AssignmentLockKey);
        Assert.NotEqual(AdminClinicCreationService.CreationLockKey, AdminClinicManagerAssignmentService.AssignmentLockKey);
        Assert.NotEqual(AdminAccountSuspensionService.SuspensionLockKey, AdminClinicManagerAssignmentService.AssignmentLockKey);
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

    /// <summary>Counts what each SaveChanges holds, and throws when an audit entry is saved if FailAudit is set.</summary>
    private sealed class SaveObserver(World world) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            var clinic = tracker.Entries<Clinic>().Any(entry => entry.State == EntityState.Modified);
            var audit = tracker.Entries<AdminAuditEntry>().Any(entry => entry.State == EntityState.Added);
            if (audit && world.FailAudit is { } fail)
            {
                fail();
            }

            if (clinic && audit) world.SavesWithClinicAndAudit++;
            else if (clinic) world.SavesWithClinicOnly++;
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-clinic-assign-" + Guid.NewGuid().ToString("N");
        private string _initial = string.Empty;

        public Guid AdminId { get; } = Guid.NewGuid();
        public Guid OtherAdminId { get; private set; }
        public Guid NadaId { get; private set; }
        public Guid HadiId { get; private set; }
        public Guid SuspendedClinicAdminId { get; private set; }
        public Guid PlainUserId { get; private set; }
        public Guid DietitianId { get; private set; }
        public Guid PlaceholderClinicId { get; private set; }
        public Action? FailAudit { get; set; }
        public bool FailBegin { get; set; }
        public int SavesWithClinicAndAudit { get; set; }
        public int SavesWithClinicOnly { get; set; }
        public int Commits { get; private set; }

        public bool IsConfigured => true;

        /// <summary>A Part 8B clinic (placeholder manager: the creating Admin), two active ClinicAdmins, and one of every other kind.</summary>
        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync("Admin Person", "admin@fr077.test", DomainRules.Roles.Admin, id: world.AdminId);
            world.OtherAdminId = await world.AddUserAsync("Other Admin", "other.admin@fr077.test", DomainRules.Roles.Admin);
            world.NadaId = await world.AddUserAsync("Nada Manager", "nada@fr077.test", DomainRules.Roles.ClinicAdmin);
            world.HadiId = await world.AddUserAsync("Hadi Manager", "hadi@fr077.test", DomainRules.Roles.ClinicAdmin);
            world.SuspendedClinicAdminId = await world.AddUserAsync("Suspended Manager", "sm@fr077.test", DomainRules.Roles.ClinicAdmin, DomainRules.AccountStatuses.Suspended);
            world.PlainUserId = await world.AddUserAsync("Plain User", "user@fr077.test", DomainRules.Roles.User);
            world.DietitianId = await world.AddUserAsync("Dietitian Person", "dietitian@fr077.test", DomainRules.Roles.Dietitian);
            world.PlaceholderClinicId = Guid.NewGuid();
            await using (var db = world.Context())
            {
                db.Clinics.Add(new Clinic { ClinicID = world.PlaceholderClinicId, ClinicName = "New Clinic", Address = "Main Road", ManagerUserID = world.AdminId, BillingStartMonth = new DateOnly(2027, 1, 1) });
                db.Dietitians.Add(new Dietitian { DietitianID = world.DietitianId, VerificationStatus = "Verified" });
                db.ClinicPlatformFees.Add(new ClinicPlatformFee { FeeID = Guid.NewGuid(), ClinicID = world.PlaceholderClinicId, PeriodStart = new DateOnly(2027, 1, 1), PeriodEnd = new DateOnly(2027, 1, 31), Amount = 30.00m, Currency = "USD", Status = "Due" });
                await db.SaveChangesAsync();
            }

            world.SavesWithClinicAndAudit = 0;
            world.SavesWithClinicOnly = 0;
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

        public AdminClinicManagerAssignmentService Service() => new(this, new AdminAuditService(this, TimeProvider.System));

        public AdminClinicsController Controller(ClaimsPrincipal user) =>
            new(new AdminClinicDirectoryService(this), new AdminClinicCreationService(this, new AdminAuditService(this, TimeProvider.System)), Service(), NullLogger<AdminClinicsController>.Instance)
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
                Clinics = await db.Clinics.AsNoTracking().OrderBy(c => c.ClinicID).Select(c => new { c.ClinicID, c.ManagerUserID }).ToListAsync(),
                Audit = await db.AdminAuditLog.CountAsync(),
            });
        }

        /// <summary>The clinic still has its placeholder manager and no audit entry exists.</summary>
        public async Task AssertUnchangedAsync()
        {
            Assert.Equal(_initial, await StateAsync());
            await using var db = Context();
            Assert.Equal(AdminId, (await db.Clinics.SingleAsync(c => c.ClinicID == PlaceholderClinicId)).ManagerUserID);
            Assert.Equal(0, await db.AdminAuditLog.CountAsync());
        }
    }
}
