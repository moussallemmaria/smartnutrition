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

/// <summary>FR-077 Part 8B: a System Administrator creates a platform clinic, audited in the same transaction.</summary>
public class AdminClinicCreationTests
{
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static AdminCreateClinicRequest Request(string? name, string? address = null) => new() { Name = name, Address = address };

    private static Task<ClinicManagementResult<AdminClinicCreated>> Create(World world, AdminCreateClinicRequest? request, Guid? caller = null) =>
        world.Service().CreateAsync(AdminActor.ForTests(caller ?? world.AdminId), request, CancellationToken.None);

    // Successful creation.
    [Fact]
    public async Task Admin_creates_a_clinic_with_trimmed_values_and_a_server_chosen_id()
    {
        var world = await World.CreateAsync();

        var result = await Create(world, Request("  Saida Nutrition Hub  ", "  Riad El Solh Street  "));

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var created = result.Value!;
        Assert.NotEqual(Guid.Empty, created.ClinicId);
        Assert.Equal("Saida Nutrition Hub", created.Name);
        Assert.Equal("Riad El Solh Street", created.Address);
        // The creating Admin is only the database placeholder: never shown as the manager.
        Assert.Null(created.Manager);
        Assert.Equal(AdminClinicManagerStatuses.Unassigned, created.ManagerStatus);

        await using var db = world.Context();
        var stored = await db.Clinics.AsNoTracking().SingleAsync();
        Assert.Equal(created.ClinicId, stored.ClinicID);
        Assert.Equal("Saida Nutrition Hub", stored.ClinicName);
        Assert.Equal("Riad El Solh Street", stored.Address);
        Assert.Equal(world.AdminId, stored.ManagerUserID);
    }

    [Fact]
    public async Task Address_is_optional_and_blank_is_stored_as_none()
    {
        var world = await World.CreateAsync();
        Assert.Null((await Create(world, Request("Tyre Clinic"))).Value!.Address);
        Assert.Null((await Create(world, Request("Jbeil Clinic", "   "))).Value!.Address);
    }

    [Fact]
    public async Task Creation_never_changes_any_role_and_never_promotes_anyone()
    {
        var world = await World.CreateAsync();
        var user = await world.AddUserAsync("Plain User", "u@fr077.test", DomainRules.Roles.User);
        static async Task<string> Roles(World w)
        {
            await using var db = w.Context();
            return JsonSerializer.Serialize(await db.Users.AsNoTracking().OrderBy(u => u.UserID).Select(u => new { u.UserID, u.Role, u.AccountStatus }).ToListAsync());
        }

        var before = await Roles(world);
        Assert.Equal(ClinicManagementOutcome.Ok, (await Create(world, Request("Zahle Clinic"))).Outcome);
        Assert.Equal(before, await Roles(world));
        await using var db = world.Context();
        Assert.Equal(DomainRules.Roles.User, (await db.Users.SingleAsync(u => u.UserID == user)).Role);
        Assert.Equal(DomainRules.Roles.Admin, (await db.Users.SingleAsync(u => u.UserID == world.AdminId)).Role);
    }

    [Fact]
    public async Task The_new_clinic_gives_no_clinic_administrator_access_and_appears_in_the_directory()
    {
        var world = await World.CreateAsync();
        var created = (await Create(world, Request("Batroun Clinic"))).Value!;

        // FR-071: the acting Admin is not a ClinicAdmin, so the clinic screens still refuse them.
        var managed = await new ClinicManagementService(world, TimeProvider.System).ListAsync(world.AdminId, CancellationToken.None);
        Assert.Equal(ClinicManagementOutcome.Forbidden, managed.Outcome);

        var listed = Assert.Single((await new AdminClinicDirectoryService(world).ListAsync(world.AdminId, "batroun", null, null, CancellationToken.None)).Value!.Items);
        Assert.Equal(created.ClinicId, listed.ClinicId);
    }

    // Invalid input.
    [Theory]
    [InlineData(null, null, "name")]
    [InlineData("", null, "name")]
    [InlineData("   ", null, "name")]
    [InlineData("A", null, "name")]
    [InlineData("Clinic\u0007", null, "name")]
    [InlineData("Line\nBreak", null, "name")]
    [InlineData("Good Name", "Street\u0000", "address")]
    public async Task Invalid_input_is_refused_with_the_FR071_rules_and_nothing_is_saved(string? name, string? address, string field)
    {
        var world = await World.CreateAsync();

        var result = await Create(world, Request(name, address));

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Equal(AdminClinicCreationService.Messages.Invalid, result.Message);
        Assert.Equal([field], result.Errors!.Keys);
        await world.AssertNothingSavedAsync();
    }

    [Fact]
    public async Task Length_limits_match_FR071()
    {
        var world = await World.CreateAsync();
        Assert.Equal(ClinicManagementOutcome.Invalid, (await Create(world, Request(new string('n', 161)))).Outcome);
        Assert.Equal(ClinicManagementOutcome.Invalid, (await Create(world, Request("Long Address", new string('a', 301)))).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await Create(world, Request(new string('n', 160), new string('a', 300)))).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await Create(world, Request("Ab"))).Outcome);
    }

    [Fact]
    public async Task A_missing_body_is_invalid()
    {
        var world = await World.CreateAsync();
        var result = await Create(world, null);
        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Equal(["name"], result.Errors!.Keys);
    }

    [Theory]
    [InlineData("clinicId", "\"b0000000-0000-4000-8000-000000000001\"")]
    [InlineData("managerUserId", "\"b0000000-0000-4000-8000-000000000001\"")]
    [InlineData("ManagerUserID", "\"b0000000-0000-4000-8000-000000000001\"")]
    [InlineData("billingStartMonth", "\"2026-01-01\"")]
    [InlineData("platformFee", "0")]
    [InlineData("role", "\"ClinicAdmin\"")]
    public void Client_cannot_supply_ids_billing_fees_ownership_or_roles(string property, string value)
    {
        var json = $"{{\"name\":\"Clinic\",\"{property}\":{value}}}";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminCreateClinicRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(["Name", "Address"], typeof(AdminCreateClinicRequest).GetProperties().Select(p => p.Name));
        var handling = Assert.Single(typeof(AdminCreateClinicRequest).GetCustomAttributes(typeof(JsonUnmappedMemberHandlingAttribute), false).Cast<JsonUnmappedMemberHandlingAttribute>());
        Assert.Equal(JsonUnmappedMemberHandling.Disallow, handling.UnmappedMemberHandling);
    }

    // Duplicates.
    [Theory]
    [InlineData("Cedar Nutrition")]
    [InlineData("cedar nutrition")]
    [InlineData("  CEDAR NUTRITION  ")]
    public async Task A_clinic_with_the_same_name_is_refused(string name)
    {
        var world = await World.CreateAsync();
        await world.AddClinicAsync("Cedar Nutrition");

        var result = await Create(world, Request(name));

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(AdminClinicCreationService.Messages.Duplicate, result.Message);
        await using var db = world.Context();
        Assert.Equal(1, await db.Clinics.CountAsync());
        Assert.Equal(0, await db.AdminAuditLog.CountAsync());
    }

    [Theory]
    [InlineData("Cedar Nutrition", "Hamra Street", "Cedar Nutrition", "Hamra Street")]
    [InlineData("Cedar Nutrition", "Hamra Street", "  CEDAR   nutrition ", " hamra    STREET  ")]
    [InlineData("Cedar Nutrition", "Hamra\tStreet", "cedar nutrition", "Hamra Street")]
    [InlineData("Cedar Nutrition", null, "Cedar  Nutrition", null)]
    [InlineData("Cedar Nutrition", null, "cedar nutrition", "   ")]
    public async Task Same_normalized_name_and_address_is_refused(string existingName, string? existingAddress, string name, string? address)
    {
        var world = await World.CreateAsync();
        await world.AddClinicAsync(existingName, existingAddress);

        var result = await Create(world, Request(name, address));

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(AdminClinicCreationService.Messages.Duplicate, result.Message);
        await world.AssertNothingSavedAsync();
    }

    [Theory]
    [InlineData("Hamra Street", "Verdun Street")]
    [InlineData("Hamra Street", null)]
    [InlineData(null, "Hamra Street")]
    [InlineData("Hamra Street", "Hamra Street 2")]
    public async Task Same_name_at_a_different_address_is_allowed(string? existingAddress, string? address)
    {
        var world = await World.CreateAsync();
        await world.AddClinicAsync("Cedar Nutrition", existingAddress);

        var result = await Create(world, Request("Cedar Nutrition", address));

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        await using var db = world.Context();
        Assert.Equal(2, await db.Clinics.CountAsync(clinic => clinic.ClinicName == "Cedar Nutrition"));
        Assert.Equal(1, await db.AdminAuditLog.CountAsync());
    }

    [Theory]
    [InlineData("  Cedar   Nutrition ", "cedar nutrition")]
    [InlineData("CEDAR\tNUTRITION", "cedar nutrition")]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    [InlineData("Hamra  Street\n", "hamra street")]
    public void Normalization_trims_collapses_whitespace_and_ignores_case(string? value, string expected) =>
        Assert.Equal(expected, AdminClinicCreationService.Normalize(value));

    [Fact]
    public async Task A_repeated_submission_creates_one_clinic_and_one_audit_entry()
    {
        var world = await World.CreateAsync();
        var first = await Create(world, Request("Nabatieh Clinic"));
        var second = await Create(world, Request("Nabatieh Clinic"));

        Assert.Equal(ClinicManagementOutcome.Ok, first.Outcome);
        Assert.Equal(ClinicManagementOutcome.Conflict, second.Outcome);
        await using var db = world.Context();
        Assert.Equal(1, await db.Clinics.CountAsync());
        Assert.Equal(1, await db.AdminAuditLog.CountAsync());
    }

    [Fact]
    public async Task Similar_but_different_names_are_allowed()
    {
        var world = await World.CreateAsync();
        await world.AddClinicAsync("Cedar Nutrition");
        Assert.Equal(ClinicManagementOutcome.Ok, (await Create(world, Request("Cedar Nutrition Tripoli"))).Outcome);
    }

    [Fact]
    public void Creations_are_serialized_with_their_own_lock_key()
    {
        Assert.Equal(770602, AdminClinicCreationService.CreationLockKey);
        Assert.NotEqual(AdminAccountSuspensionService.SuspensionLockKey, AdminClinicCreationService.CreationLockKey);
        var source = File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Admin", "AdminClinicCreationService.cs"));
        Assert.Contains("pg_advisory_xact_lock({CreationLockKey})", source, StringComparison.Ordinal);
    }

    // Unauthorized roles.
    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    public async Task Other_roles_are_refused_before_validation_and_nothing_is_saved(string role)
    {
        var world = await World.CreateAsync();
        var caller = await world.AddUserAsync("Caller", "caller@fr077.test", role);

        var valid = await Create(world, Request("Valid Clinic"), caller);
        var invalid = await Create(world, Request(""), caller);

        Assert.Equal(ClinicManagementOutcome.Forbidden, valid.Outcome);
        Assert.Equal(AdminClinicCreationService.Messages.Forbidden, valid.Message);
        Assert.Equal(ClinicManagementOutcome.Forbidden, invalid.Outcome);
        Assert.Null(invalid.Errors);
        await world.AssertNothingSavedAsync();
    }

    [Fact]
    public async Task Unknown_suspended_and_demoted_admins_are_refused()
    {
        var world = await World.CreateAsync();
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await Create(world, Request("Clinic One"), Guid.NewGuid())).Outcome);

        var suspended = await world.AddUserAsync("Suspended Admin", "s@fr077.test", DomainRules.Roles.Admin, DomainRules.AccountStatuses.Suspended);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await Create(world, Request("Clinic Two"), suspended)).Outcome);

        await using (var db = world.Context())
        {
            (await db.Users.SingleAsync(user => user.UserID == world.AdminId)).Role = DomainRules.Roles.ClinicAdmin;
            await db.SaveChangesAsync();
        }

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await Create(world, Request("Clinic Three"))).Outcome);
        await world.AssertNothingSavedAsync();
    }

    [Fact]
    public async Task Endpoint_answers_201_400_401_403_and_409()
    {
        var world = await World.CreateAsync();
        var clinicAdmin = await world.AddUserAsync("Manager", "m@fr077.test", DomainRules.Roles.ClinicAdmin);

        var created = Assert.IsType<ObjectResult>(await world.Controller(Principal(world.AdminId)).Create(Request("Aley Clinic"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        Assert.Equal("Aley Clinic", Assert.IsType<AdminClinicCreated>(created.Value).Name);

        var duplicate = Assert.IsType<ObjectResult>(await world.Controller(Principal(world.AdminId)).Create(Request("aley clinic"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, duplicate.StatusCode);

        var invalid = Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Create(Request("x"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status400BadRequest, invalid.StatusCode);
        Assert.IsType<ValidationProblemDetails>(invalid.Value);

        // A Clinic Admin whose token claims Admin is still refused: only the stored role counts.
        var forbidden = Assert.IsType<ObjectResult>(await world.Controller(Principal(clinicAdmin, claimedRole: DomainRules.Roles.Admin)).Create(Request("Other Clinic"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);

        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).Create(Request("Anon Clinic"), CancellationToken.None));
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, world.AdminId.ToString())], "Cookies"));
        Assert.IsType<UnauthorizedResult>(await world.Controller(forged).Create(Request("Forged Clinic"), CancellationToken.None));

        await using var db = world.Context();
        Assert.Equal(["Aley Clinic"], await db.Clinics.Select(c => c.ClinicName).ToListAsync());
    }

    // Audit integrity.
    [Fact]
    public async Task Each_creation_is_audited_with_the_clinic_values_only()
    {
        var world = await World.CreateAsync();
        var created = (await Create(world, Request("Baalbek Clinic", "Main Road"))).Value!;

        await using var db = world.Context();
        var entry = await db.AdminAuditLog.AsNoTracking().SingleAsync();
        Assert.Equal(world.AdminId, entry.ActorUserID);
        Assert.Equal("clinic.create", entry.Action);
        Assert.Equal(DomainRules.AdminAudit.Clinic, entry.ResourceType);
        Assert.Equal(created.ClinicId.ToString("D"), entry.ResourceID);
        Assert.Null(entry.BeforeValues);
        var after = JsonNode.Parse(entry.AfterValues!)!.AsObject();
        Assert.Equal(["Name", "Address", "ManagerStatus", "PlaceholderManagerUserID"], after.Select(pair => pair.Key));
        Assert.Equal("Baalbek Clinic", (string?)after["Name"]);
        Assert.Equal("Main Road", (string?)after["Address"]);
        Assert.Equal(AdminClinicManagerStatuses.Unassigned, (string?)after["ManagerStatus"]);
        Assert.Equal(world.AdminId.ToString("D"), (string?)after["PlaceholderManagerUserID"]);
        Assert.DoesNotContain("@", entry.AfterValues!, StringComparison.Ordinal);
    }

    // Rollback when auditing fails.
    [Theory]
    [InlineData("admin_audit_log_requires_trusted_backend", ClinicManagementOutcome.Unavailable)]
    [InlineData("admin_audit_log_requires_system_administrator", ClinicManagementOutcome.Forbidden)]
    [InlineData("admin_audit_log_sensitive_value", ClinicManagementOutcome.Unavailable)]
    public async Task A_database_refusal_of_the_audit_entry_creates_no_clinic(string databaseMessage, ClinicManagementOutcome outcome)
    {
        var world = await World.CreateAsync(failAudit: () => throw new DbUpdateException("refused", new PostgresException(databaseMessage, "ERROR", "ERROR", "P0001")));

        var result = await Create(world, Request("Refused Clinic"));

        Assert.Equal(outcome, result.Outcome);
        Assert.Null(result.Value);
        await world.AssertNothingSavedAsync();
    }

    [Fact]
    public async Task A_connection_failure_while_auditing_creates_no_clinic()
    {
        foreach (var failure in new Func<Exception>[] { () => new NpgsqlException("connection reset"), () => new TimeoutException(), () => new DbUpdateException("lost") })
        {
            var world = await World.CreateAsync(failAudit: () => throw failure());
            var result = await Create(world, Request("Lost Clinic"));
            Assert.Equal(ClinicManagementOutcome.Unavailable, result.Outcome);
            Assert.Equal(AdminClinicCreationService.Messages.Unavailable, result.Message);
            await world.AssertNothingSavedAsync();
        }
    }

    [Fact]
    public async Task The_clinic_and_its_entry_are_saved_together_and_committed_once()
    {
        var world = await World.CreateAsync();
        Assert.Equal(ClinicManagementOutcome.Ok, (await Create(world, Request("Together Clinic"))).Outcome);
        Assert.Equal(1, world.SavesWithClinicAndAudit);
        Assert.Equal(0, world.SavesWithClinicOnly);
        Assert.Equal(1, world.Commits);

        var refused = await World.CreateAsync(failAudit: () => throw new NpgsqlException("down"));
        await Create(refused, Request("Never Clinic"));
        Assert.Equal(0, refused.Commits);
    }

    [Fact]
    public async Task Database_unavailable_is_reported_and_nothing_is_saved()
    {
        var notConfigured = new AdminClinicCreationService(new Unconfigured(), new AdminAuditService(new Unconfigured(), TimeProvider.System));
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await notConfigured.CreateAsync(AdminActor.ForTests(Guid.NewGuid()), Request("X Clinic"), CancellationToken.None)).Outcome);

        var world = await World.CreateAsync();
        world.FailBegin = true;
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await Create(world, Request("Y Clinic"))).Outcome);
        world.FailBegin = false;
        await world.AssertNothingSavedAsync();
    }

    // Wiring and exposure.
    [Fact]
    public void Endpoint_is_an_admin_post_with_only_the_body_and_no_identity_input()
    {
        var root = AdminAuditServiceTests.RepoRoot();
        var program = File.ReadAllText(Path.Combine(root, "Program.cs"));
        Assert.Contains("builder.Services.AddScoped<SmartNutrition.Admin.AdminClinicCreationService>();", program, StringComparison.Ordinal);
        Assert.Contains("AdminAccountSuspensionGate(Enabled: false)", program, StringComparison.Ordinal);

        var action = typeof(AdminClinicsController).GetMethod(nameof(AdminClinicsController.Create))!;
        Assert.NotEmpty(action.GetCustomAttributes(typeof(HttpPostAttribute), true));
        Assert.Null(((HttpPostAttribute)action.GetCustomAttributes(typeof(HttpPostAttribute), true).Single()).Template);
        Assert.Equal(["request", "cancellationToken"], action.GetParameters().Select(p => p.Name));
        Assert.Equal(typeof(AdminCreateClinicRequest), action.GetParameters()[0].ParameterType);
        Assert.Empty(action.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true));
        Assert.Empty(action.GetCustomAttributes(typeof(AllowSuspendedAccountAttribute), true));

        var source = File.ReadAllText(Path.Combine(root, "Admin", "AdminClinicCreationService.cs"));
        var code = string.Join('\n', source.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        // No role assignment (comparisons such as user.Role == ... are allowed).
        Assert.DoesNotMatch(@"\.Role\s*=(?!=)", code);
        Assert.DoesNotContain("BillingStartMonth =", code.Replace("BillingStartMonth = clinic.BillingStartMonth", string.Empty), StringComparison.Ordinal);
        Assert.DoesNotContain("ClinicPlatformFee", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Dietitians", code, StringComparison.Ordinal);
    }

    [Fact]
    public void Response_exposes_only_clinic_information_and_the_manager_summary()
    {
        Assert.Equal(["ClinicId", "Name", "Address", "BillingStartMonth", "Manager", "ManagerStatus"], typeof(AdminClinicCreated).GetProperties().Select(p => p.Name));
        Assert.Equal(["UserId", "DisplayName", "Email"], typeof(AdminClinicManager).GetProperties().Select(p => p.Name));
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

    /// <summary>Throws from SaveChanges when an audit entry is being saved (simulates the database refusing it).</summary>
    private sealed class SaveObserver(World world) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            var clinic = tracker.Entries<Clinic>().Any(entry => entry.State == EntityState.Added);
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
        private readonly string _name = "fr077-clinic-create-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();
        public Action? FailAudit { get; private init; }
        public bool FailBegin { get; set; }
        public int SavesWithClinicAndAudit { get; set; }
        public int SavesWithClinicOnly { get; set; }
        public int Commits { get; private set; }
        private int _seededClinics;

        public bool IsConfigured => true;

        public static async Task<World> CreateAsync(Action? failAudit = null)
        {
            var world = new World { FailAudit = failAudit };
            await world.AddUserAsync("Admin Person", "admin@fr077.test", DomainRules.Roles.Admin, id: world.AdminId);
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

        public AdminClinicCreationService Service() => new(this, new AdminAuditService(this, TimeProvider.System));

        public AdminClinicsController Controller(ClaimsPrincipal user) =>
            new(new AdminClinicDirectoryService(this), Service(), new AdminClinicManagerAssignmentService(this, new AdminAuditService(this, TimeProvider.System)), NullLogger<AdminClinicsController>.Instance)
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

        public async Task AddClinicAsync(string name, string? address = null)
        {
            await using var db = Context();
            db.Clinics.Add(new Clinic { ClinicID = Guid.NewGuid(), ClinicName = name, Address = address, ManagerUserID = AdminId, BillingStartMonth = new DateOnly(2026, 12, 1) });
            await db.SaveChangesAsync();
            _seededClinics++;
        }

        public async Task AssertNothingSavedAsync()
        {
            await using var db = Context();
            Assert.Equal(_seededClinics, await db.Clinics.CountAsync());
            Assert.Equal(0, await db.AdminAuditLog.CountAsync());
        }
    }
}
