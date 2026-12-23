using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Admin;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 2: the audit service against the real AdminAuditLog through the trusted login
/// (smartnutrition_trusted) of the isolated project only. Every transaction is rolled back; nothing is committed.
/// Without the isolated configuration the tests return early, unless FR077_REQUIRE_DB=1 makes that a failure.
/// </summary>
[Collection(nameof(AdminAuditPostgresCollection))]
public class AdminAuditServicePostgresTests
{
    [Fact]
    public async Task Admin_entry_is_written_with_the_database_time_and_rolled_back()
    {
        if (!IsolatedTrusted.TryConnectionString(out var cs)) return;
        Guid entryId;
        await using (var scope = await BeginAsync(cs))
        {
            var admin = await UserWithRoleAsync(scope.Db, DomainRules.Roles.Admin);
            Assert.NotNull(admin);
            var result = await Service().RecordAsync(scope, AdminActor.ForTests(admin.Value),
                new AdminAuditEntryRequest("user.suspend", DomainRules.AdminAudit.User, admin.Value.ToString(),
                    Obj("""{"Status":"Active"}"""), Obj("""{"Status":"Suspended"}""")), CancellationToken.None);

            Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
            entryId = result.Value!.AuditEntryId;
            var stored = await scope.Db.AdminAuditLog.AsNoTracking().SingleAsync(item => item.AuditEntryID == entryId);
            Assert.Equal(admin.Value, stored.ActorUserID);
            Assert.Equal("user.suspend", stored.Action);
            Assert.Equal(DomainRules.AdminAudit.User, stored.ResourceType);
            Assert.Equal("Suspended", JsonDocument.Parse(stored.AfterValues!).RootElement.GetProperty("Status").GetString());

            // The database replaced the server clock with now() (the transaction start), and the service read it back.
            var databaseNow = await scope.Db.Database.SqlQueryRaw<DateTime>("SELECT now() AS \"Value\"").SingleAsync();
            Assert.Equal(databaseNow.ToUniversalTime(), stored.OccurredAt.ToUniversalTime(), TimeSpan.FromMilliseconds(1));
            Assert.Equal(stored.OccurredAt, result.Value.OccurredAt);
            Assert.NotEqual(FixedClock.Instant.UtcDateTime, stored.OccurredAt);
        } // disposed without commit: rolled back

        await using var check = await BeginAsync(cs);
        Assert.False(await check.Db.AdminAuditLog.AnyAsync(item => item.AuditEntryID == entryId));
    }

    [Theory]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    [InlineData(DomainRules.Roles.User)]
    public async Task Clinic_admins_and_regular_users_are_refused(string role)
    {
        if (!IsolatedTrusted.TryConnectionString(out var cs)) return;
        await using var scope = await BeginAsync(cs);
        var actor = await UserWithRoleAsync(scope.Db, role);
        Assert.NotNull(actor);

        var result = await Service().RecordAsync(scope, AdminActor.ForTests(actor.Value), Request(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Forbidden, result.Outcome);
        Assert.Equal(0, await scope.Db.AdminAuditLog.CountAsync(item => item.ActorUserID == actor.Value));
    }

    [Fact]
    public async Task Sensitive_values_are_refused_by_the_service_before_the_database()
    {
        if (!IsolatedTrusted.TryConnectionString(out var cs)) return;
        await using var scope = await BeginAsync(cs);
        var admin = await UserWithRoleAsync(scope.Db, DomainRules.Roles.Admin);

        var result = await Service().RecordAsync(scope, AdminActor.ForTests(admin!.Value),
            Request(after: """{"Assistant":{"ApiKey":"x"}}"""), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        // The transaction is still usable: the service refused before writing anything.
        Assert.Equal(0, await scope.Db.AdminAuditLog.CountAsync(item => item.ActorUserID == admin.Value && item.Action == "user.suspend"));
    }

    public static TheoryData<string, string> DatabaseRefusals => new()
    {
        // Written directly, bypassing the service, to prove the database refuses on its own.
        { "no-actor", AdminAuditService.DatabaseCodes.RequiresSystemAdministrator },
        { "other-actor", AdminAuditService.DatabaseCodes.RequiresSystemAdministrator },
        { "clinic-admin-declared-as-admin", AdminAuditService.DatabaseCodes.RequiresSystemAdministrator },
        { "sensitive-key", AdminAuditService.DatabaseCodes.SensitiveValue },
        { "bad-action", "CK_AdminAuditLog_Action" },
        { "update", "permission denied" },
        { "delete", "permission denied" },
        { "truncate", "permission denied" },
    };

    [Theory]
    [MemberData(nameof(DatabaseRefusals))]
    public async Task Database_refuses_entries_that_bypass_the_service(string attempt, string expected)
    {
        if (!IsolatedTrusted.TryConnectionString(out var cs)) return;
        await using var scope = await BeginAsync(cs);
        var db = scope.Db;
        var admin = (await UserWithRoleAsync(db, DomainRules.Roles.Admin))!.Value;
        var clinicAdmin = (await UserWithRoleAsync(db, DomainRules.Roles.ClinicAdmin))!.Value;

        async Task Declare(Guid actor) => await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config('smartnutrition.actor_user_id', {actor.ToString()}, true), set_config('smartnutrition.actor_role', 'Admin', true)");
        AdminAuditEntry Row(Guid actor, string action = "user.suspend", string after = """{"Status":"Suspended"}""") => new()
        {
            AuditEntryID = Guid.NewGuid(), ActorUserID = actor, Action = action,
            ResourceType = DomainRules.AdminAudit.User, AfterValues = after, OccurredAt = DateTime.UtcNow,
        };

        var exception = await Record.ExceptionAsync(async () =>
        {
            switch (attempt)
            {
                case "no-actor":
                    db.AdminAuditLog.Add(Row(admin));
                    break;
                case "other-actor":
                    await Declare(admin);
                    db.AdminAuditLog.Add(Row(clinicAdmin));
                    break;
                case "clinic-admin-declared-as-admin":
                    await Declare(clinicAdmin);
                    db.AdminAuditLog.Add(Row(clinicAdmin));
                    break;
                case "sensitive-key":
                    await Declare(admin);
                    db.AdminAuditLog.Add(Row(admin, after: """{"Settings":[{"api_key":"x"}]}"""));
                    break;
                case "bad-action":
                    await Declare(admin);
                    db.AdminAuditLog.Add(Row(admin, action: "User.Suspend"));
                    break;
                case "update":
                    await db.Database.ExecuteSqlRawAsync("UPDATE public.\"AdminAuditLog\" SET \"Action\" = 'user.reactivate'");
                    return;
                case "delete":
                    await db.Database.ExecuteSqlRawAsync("DELETE FROM public.\"AdminAuditLog\"");
                    return;
                case "truncate":
                    await db.Database.ExecuteSqlRawAsync("TRUNCATE public.\"AdminAuditLog\"");
                    return;
            }

            await db.SaveChangesAsync();
        });

        Assert.NotNull(exception);
        var postgres = exception as PostgresException ?? exception.InnerException as PostgresException;
        Assert.NotNull(postgres);
        Assert.Contains(expected, postgres.MessageText + " " + postgres.ConstraintName, StringComparison.Ordinal);
    }

    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    private static AdminAuditEntryRequest Request(string after = """{"Status":"Suspended"}""") =>
        new("user.suspend", DomainRules.AdminAudit.User, null, null, Obj(after));

    private static AdminAuditService Service() => new(new UnusedTrustedDatabase(), new FixedClock());

    private static async Task<Guid?> UserWithRoleAsync(ApplicationDbContext db, string role) =>
        await db.Users.AsNoTracking().Where(user => user.Role == role).OrderBy(user => user.UserID)
            .Select(user => (Guid?)user.UserID).FirstOrDefaultAsync();

    private static async Task<UserDatabaseScope> BeginAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection).Options);
        db.Database.UseTransaction(transaction);
        return UserDatabaseScope.ForNpgsql(connection, transaction, db);
    }

    private sealed class FixedClock : TimeProvider
    {
        public static readonly DateTimeOffset Instant = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Instant;
    }

    // These tests pass their own rolled-back scope; the service never opens one.
    private sealed class UnusedTrustedDatabase : ITrustedDatabase
    {
        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Not used: every test supplies a rolled-back scope.");
    }
}

[CollectionDefinition(nameof(AdminAuditPostgresCollection), DisableParallelization = true)]
public sealed class AdminAuditPostgresCollection;

/// <summary>FR-077 tests: the trusted login of the isolated project only (never the shared project).</summary>
internal static class IsolatedTrusted
{
    private const string IsolatedProjectRef = "oyfkgluxjnflnppkijyb";
    private const string SharedProjectRef = "punnhqbwgvprdjrvtwpf";

    public static bool TryConnectionString(out string connectionString)
    {
        connectionString = string.Empty;
        var required = Environment.GetEnvironmentVariable("FR077_REQUIRE_DB") == "1";
        var path = Path.Combine(AdminAuditServiceTests.RepoRoot(), "appsettings.Fr060Isolated.json");
        string? raw = null;
        if (File.Exists(path))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.TryGetProperty("ConnectionStrings", out var strings)
                && strings.TryGetProperty(NpgsqlTrustedDatabase.ConnectionStringName, out var value))
            {
                raw = value.GetString();
            }
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            Assert.False(required, "FR077_REQUIRE_DB=1 but the isolated TrustedConnection is not configured.");
            return false;
        }

        // Never the shared project; only the trusted login of the isolated project.
        TestDatabaseTargetGuard.Validate(raw, "appsettings.Fr060Isolated.json ConnectionStrings:TrustedConnection");
        Assert.DoesNotContain(SharedProjectRef, raw, StringComparison.Ordinal);
        var builder = new NpgsqlConnectionStringBuilder(raw) { Timeout = 30, CommandTimeout = 60, MaxPoolSize = 4 };
        Assert.Equal($"{NpgsqlTrustedDatabase.RequiredLogin}.{IsolatedProjectRef}", builder.Username);
        connectionString = builder.ConnectionString;
        return true;
    }

}
