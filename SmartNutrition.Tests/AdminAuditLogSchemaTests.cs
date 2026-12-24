using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 1 (BR-114) schema artifacts: EF model, the verification-only migration, the companion apply script
/// and the rollback script. Files only; nothing is applied. Trigger behaviour is verified separately in rolled-back
/// database sessions once the script is applied to the isolated project.
/// </summary>
public sealed class AdminAuditLogSchemaTests
{
    private const string MigrationId = "20261220144501_AddAdminAuditLog";

    [Fact]
    public void Migration_follows_dietitian_applications_snapshot_matches_and_target_stays_pinned()
    {
        using var context = OfflineContext();
        var migrations = context.Database.GetMigrations().ToList();

        Assert.Equal("20261223184551_AddSubscriptionManagement", migrations[^1]); // FR-083 (proposed, not applied)
        Assert.Equal("20261222131339_AddMealPlanExpiry", migrations[^2]); // FR-082
        Assert.Equal("20261220204530_AddCatalogRetirement", migrations[^3]); // FR-077 Part 9A
        Assert.Equal("20261220160348_AddUserAccountSuspension", migrations[^4]); // FR-077 Part 5
        Assert.Equal(MigrationId, migrations[^5]);
        Assert.Equal("20261216180351_AddDietitianApplications", migrations[^6]);
        Assert.Equal("20261114105432_AddMealCatalogSeed", DatabaseMigrationRunner.TargetMigration);
        Assert.False(context.Database.HasPendingModelChanges(), "the model snapshot must match the model");
    }

    [Fact]
    public void Migration_performs_no_ddl_and_down_refuses()
    {
        var text = Normalize(File.ReadAllText(FindFile("Migrations", MigrationId + ".cs")));

        Assert.DoesNotContain("CreateTable(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateIndex(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("DropTable(", text, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\b(CREATE|ALTER|DROP)\s+(TABLE|INDEX|TRIGGER|FUNCTION)\b"), text);
        Assert.Contains("this migration performs no DDL", text, StringComparison.Ordinal);
        Assert.Contains("fr077 rollback refused", text, StringComparison.Ordinal);
        // The guard requires exactly the trusted login's SELECT and INSERT, nothing else.
        Assert.Contains("client_role = 'smartnutrition_trusted' AND privilege IN ('SELECT', 'INSERT')", text, StringComparison.Ordinal);
        // ...and both audit triggers ENABLE ALWAYS (a trigger left ordinary, 'O', fails the guard).
        Assert.Contains("AND tgenabled = 'A' AND NOT tgisinternal", text, StringComparison.Ordinal);
        Assert.DoesNotContain("tgenabled = 'O'", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Model_maps_table_jsonb_values_checks_indexes_and_restricted_actor()
    {
        using var context = OfflineContext();
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AdminAuditEntry))!;

        Assert.Equal("AdminAuditLog", entity.GetTableName());
        Assert.Equal("public", entity.GetSchema());
        Assert.Equal(
            ["CK_AdminAuditLog_Action", "CK_AdminAuditLog_ResourceType", "CK_AdminAuditLog_Values"],
            entity.GetCheckConstraints().Select(c => c.Name).Order());
        Assert.Equal("jsonb", entity.FindProperty(nameof(AdminAuditEntry.BeforeValues))!.GetColumnType());
        Assert.Equal("jsonb", entity.FindProperty(nameof(AdminAuditEntry.AfterValues))!.GetColumnType());
        Assert.Equal(80, entity.FindProperty(nameof(AdminAuditEntry.Action))!.GetMaxLength());
        Assert.Equal(100, entity.FindProperty(nameof(AdminAuditEntry.ResourceID))!.GetMaxLength());
        Assert.False(entity.FindProperty(nameof(AdminAuditEntry.ActorUserID))!.IsNullable);
        Assert.Equal(
            ["IX_AdminAuditLog_ActorUserID_OccurredAt", "IX_AdminAuditLog_OccurredAt", "IX_AdminAuditLog_ResourceType_ResourceID_OccurredAt"],
            entity.GetIndexes().Select(i => i.GetDatabaseName()!).Order());
        var actor = entity.GetForeignKeys().Single();
        Assert.Equal(nameof(AdminAuditEntry.ActorUserID), actor.Properties.Single().Name);
        Assert.Equal(DeleteBehavior.Restrict, actor.DeleteBehavior);
        Assert.Equal("FK_AdminAuditLog_Users_ActorUserID", actor.GetConstraintName());
    }

    [Fact]
    public void Script_constraints_match_the_model_and_domain_rules()
    {
        using var context = OfflineContext();
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AdminAuditEntry))!;
        var sql = Squash(Code(ApplyScript()));

        foreach (var check in entity.GetCheckConstraints())
        {
            Assert.Contains($"CONSTRAINT \"{check.Name}\" CHECK (", sql, StringComparison.Ordinal);
        }

        Assert.Contains("CHECK (\"Action\" ~ '" + DomainRules.AdminAudit.ActionPattern + "')", sql, StringComparison.Ordinal);
        var resourceTypes = string.Join(", ", DomainRules.AdminAudit.ResourceTypes.Select(type => $"'{type}'"));
        Assert.Contains($"\"ResourceType\" IN ({resourceTypes})", sql, StringComparison.Ordinal);
        Assert.Equal(2, Count(sql, $"<= {DomainRules.AdminAudit.MaxValuesBytes}"));
        Assert.Contains("lower(key) ~ '" + DomainRules.AdminAudit.SensitiveKeyPattern + "'", sql, StringComparison.Ordinal);
        Assert.Contains("\"Action\" character varying(80) NOT NULL", sql, StringComparison.Ordinal);
        Assert.Contains("\"ResourceID\" character varying(100) NULL", sql, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("user.suspend", true)]
    [InlineData("user.reactivate", true)]
    [InlineData("catalog.food.retire", true)]
    [InlineData("platform_setting.update", false)] // the first segment has no underscore
    [InlineData("setting.ai_model.update", true)]
    [InlineData("User.Suspend", false)]
    [InlineData("suspend", false)]
    [InlineData("user.suspend; DROP", false)]
    [InlineData("a.b.c.d.e", false)]
    public void Action_names_follow_the_dotted_lower_case_pattern(string action, bool valid)
    {
        Assert.Equal(valid, Regex.IsMatch(action, DomainRules.AdminAudit.ActionPattern));
    }

    [Theory]
    [InlineData("password", true)]
    [InlineData("NewPassword", true)]
    [InlineData("ApiKey", true)]
    [InlineData("api_key", true)]
    [InlineData("access_token", true)]
    [InlineData("refreshToken", true)]
    [InlineData("ClientSecret", true)]
    [InlineData("Authorization", true)]
    [InlineData("service_role", true)]
    [InlineData("ConnectionString", true)]
    [InlineData("Status", false)]
    [InlineData("ClinicName", false)]
    [InlineData("Model", false)]
    [InlineData("TimeoutSeconds", false)]
    [InlineData("AssistantEnabled", false)]
    public void Sensitive_key_pattern_refuses_credentials_and_keeps_ordinary_fields(string key, bool sensitive)
    {
        // The database applies the same pattern to lower(key) at every depth of BeforeValues and AfterValues.
        Assert.Equal(sensitive, Regex.IsMatch(key.ToLowerInvariant(), DomainRules.AdminAudit.SensitiveKeyPattern));
    }

    [Fact]
    public void Apply_script_is_one_transaction_and_refuses_while_the_api_is_connected()
    {
        var sql = Code(ApplyScript());

        Assert.Equal(1, Count(sql, "BEGIN;"));
        Assert.Equal(1, Count(sql, "COMMIT;"));
        Assert.Contains("usename IN ('smartnutrition_trusted', 'smartnutrition_api')", sql, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("api_sessions > 0", StringComparison.Ordinal) < sql.IndexOf("CREATE TABLE", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("preconditions not met", StringComparison.Ordinal) < sql.IndexOf("CREATE TABLE", StringComparison.Ordinal));
    }

    [Fact]
    public void Apply_script_grants_the_trusted_login_select_and_insert_only()
    {
        var sql = Squash(Code(ApplyScript()));

        Assert.Contains("ALTER TABLE public.\"AdminAuditLog\" ENABLE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE POLICY", sql, StringComparison.Ordinal);
        Assert.Contains("GRANT SELECT, INSERT ON TABLE public.\"AdminAuditLog\" TO smartnutrition_trusted;", sql, StringComparison.Ordinal);
        Assert.Equal(1, Count(sql, "GRANT "));
        Assert.DoesNotMatch(new Regex(@"GRANT[^;]*\b(UPDATE|DELETE|TRUNCATE)\b"), sql);
        Assert.Equal(1, Count(sql, "SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp"));
        Assert.Contains("REFERENCES public.\"Users\" (\"UserID\") ON DELETE RESTRICT", sql, StringComparison.Ordinal);
        Assert.Contains("REVOKE ALL ON TABLE public.\"AdminAuditLog\" FROM PUBLIC;", sql, StringComparison.Ordinal);
        Assert.Contains("REVOKE ALL ON FUNCTION public.protect_admin_audit_entry() FROM PUBLIC;", sql, StringComparison.Ordinal);
        Assert.Contains("REVOKE ALL ON FUNCTION public.admin_audit_has_sensitive_key(jsonb) FROM PUBLIC;", sql, StringComparison.Ordinal);
        foreach (var role in new[] { "anon", "authenticated", "service_role", "smartnutrition_api", "smartnutrition_trusted" })
        {
            Assert.Contains($"'{role}'", sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Trigger_makes_entries_permanent_and_requires_a_trusted_declared_administrator()
    {
        var sql = Code(ApplyScript());
        var squashed = Squash(sql);

        foreach (var code in new[]
                 {
                     "admin_audit_log_is_permanent", "admin_audit_log_requires_trusted_backend",
                     "admin_audit_log_requires_system_administrator", "admin_audit_log_sensitive_value",
                 })
        {
            Assert.Contains($"RAISE EXCEPTION '{code}'", sql, StringComparison.Ordinal);
        }

        Assert.Contains("IF TG_OP IN ('UPDATE', 'DELETE', 'TRUNCATE') THEN RAISE EXCEPTION 'admin_audit_log_is_permanent';", squashed, StringComparison.Ordinal);
        // Permanence is decided before any trusted-backend or actor check, so even the trusted login cannot edit.
        Assert.True(sql.IndexOf("admin_audit_log_is_permanent", StringComparison.Ordinal)
            < sql.IndexOf("admin_audit_log_requires_trusted_backend", StringComparison.Ordinal));
        Assert.Contains("BEFORE INSERT OR UPDATE OR DELETE ON public.\"AdminAuditLog\"", squashed, StringComparison.Ordinal);
        Assert.Contains("BEFORE TRUNCATE ON public.\"AdminAuditLog\" FOR EACH STATEMENT", squashed, StringComparison.Ordinal);
        Assert.Contains("current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'Admin'", sql, StringComparison.Ordinal);
        Assert.Contains("NEW.\"ActorUserID\" IS DISTINCT FROM actor", sql, StringComparison.Ordinal);
        Assert.Contains("account.\"Role\" = 'Admin'", sql, StringComparison.Ordinal);
        Assert.Contains("NEW.\"OccurredAt\" := now();", sql, StringComparison.Ordinal);
        Assert.Contains("jsonb_path_query(value, 'strict $.**')", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Audit_triggers_are_enable_always_and_verified_as_such()
    {
        var sql = Squash(Code(ApplyScript()));

        // An ordinary trigger is skipped under session_replication_role = replica, which the owner may set.
        Assert.Contains("ALTER TABLE public.\"AdminAuditLog\" ENABLE ALWAYS TRIGGER admin_audit_log_protect;", sql, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE public.\"AdminAuditLog\" ENABLE ALWAYS TRIGGER admin_audit_log_no_truncate;", sql, StringComparison.Ordinal);
        Assert.True(sql.LastIndexOf("CREATE TRIGGER admin_audit_log_no_truncate", StringComparison.Ordinal)
            < sql.IndexOf("ENABLE ALWAYS TRIGGER admin_audit_log_protect", StringComparison.Ordinal));
        Assert.Contains("('admin_audit_log_protect', 'public.\"AdminAuditLog\"', 'public.protect_admin_audit_entry()', 'A')", sql, StringComparison.Ordinal);
        Assert.Contains("('admin_audit_log_no_truncate', 'public.\"AdminAuditLog\"', 'public.protect_admin_audit_entry()', 'A')", sql, StringComparison.Ordinal);
        // users_protect_role is not changed by this script: still required as an ordinary trigger.
        Assert.Contains("('users_protect_role', 'public.\"Users\"', 'public.protect_user_role()', 'O')", sql, StringComparison.Ordinal);
        Assert.Contains("tgenabled = expected.enabled", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"DISABLE\s+TRIGGER|ENABLE\s+REPLICA"), sql);
    }

    [Fact]
    public void Re_running_upgrades_in_place_and_keeps_every_audit_entry()
    {
        var sql = Code(ApplyScript());
        var squashed = Squash(sql);

        Assert.Contains("CREATE TABLE IF NOT EXISTS public.\"AdminAuditLog\"", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"DROP\s+TABLE|TRUNCATE\s+public|DELETE\s+FROM"), sql);
        // Existing rows are fingerprinted under an exclusive lock before any change and compared at the end.
        Assert.Contains("LOCK TABLE public.\"AdminAuditLog\" IN ACCESS EXCLUSIVE MODE", sql, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("fr077_audit_rows_before SELECT count(*)", StringComparison.Ordinal)
            < sql.IndexOf("CREATE TABLE IF NOT EXISTS public.\"AdminAuditLog\"", StringComparison.Ordinal));
        Assert.Contains("problems := problems || 'existing audit entries changed; ';", squashed, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("existing audit entries changed", StringComparison.Ordinal) < sql.LastIndexOf("COMMIT;", StringComparison.Ordinal));
    }

    [Fact]
    public void Apply_script_documents_the_owner_schema_limitation()
    {
        var text = ApplyScript();

        Assert.Contains("Remaining limitation (cannot be closed inside PostgreSQL)", text, StringComparison.Ordinal);
        Assert.Contains("DROP TABLE", text[..text.IndexOf("BEGIN;", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_script_never_redefines_existing_protections_or_writes_rows()
    {
        var sql = Code(ApplyScript());

        foreach (var existing in new[] { "protect_user_role", "is_trusted_backend", "session_actor_user_id",
                     "protect_dietitian_application", "protect_dietitian_applicant_user" })
        {
            Assert.DoesNotMatch(new Regex($@"FUNCTION\s+public\.{existing}\s*\("), sql);
        }

        Assert.DoesNotContain("__EFMigrationsHistory", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\b(INSERT\s+INTO|UPDATE|DELETE\s+FROM)\s+public\."), sql);
        Assert.DoesNotContain("PlatformSettings", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Rollback_requires_confirmation_before_discarding_history()
    {
        var sql = Code(File.ReadAllText(FindFile("Scripts", "RollbackAdminAuditLog.sql")));

        Assert.Contains("smartnutrition.fr077_discard_audit_log", sql, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("fr077_discard_audit_log", StringComparison.Ordinal) < sql.IndexOf("DROP TABLE", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("api_sessions > 0", StringComparison.Ordinal) < sql.IndexOf("DROP TABLE", StringComparison.Ordinal));
        Assert.DoesNotContain("DELETE FROM", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"DROP\s+(TRIGGER|FUNCTION)[^;]*protect_user_role"), sql);
        Assert.Equal(1, Count(sql, "BEGIN;"));
        Assert.Equal(1, Count(sql, "COMMIT;"));
    }

    [Fact]
    public void Account_deletion_counts_the_audit_actor_last()
    {
        Assert.Equal(
            "SELECT COUNT(*) FROM public.\"AdminAuditLog\" WHERE \"ActorUserID\" = @userId",
            DeletionSql.BlockingReferenceCounts[^3]);
        Assert.Equal(
            "SELECT COUNT(*) FROM public.\"SubscriptionPeriods\" WHERE \"GrantedByUserID\" = @userId",
            DeletionSql.BlockingReferenceCounts[^2]); // FR-083 granting administrator
    }

    private static string ApplyScript() => File.ReadAllText(FindFile("Scripts", "ApplyAdminAuditLog.sql"));

    private static string Squash(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string Code(string sql) => Regex.Replace(sql.Replace("\r\n", "\n", StringComparison.Ordinal), "--[^\n]*", string.Empty);

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static int Count(string text, string value) => Regex.Matches(text, Regex.Escape(value)).Count;

    private static string FindFile(string folder, string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, folder, fileName);
            if (File.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "SmartNutrition.csproj")))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(fileName);
    }

    private static ApplicationDbContext OfflineContext() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(
                "Host=127.0.0.1;Port=1;Database=ef_design_time_offline;Username=ef;Password=offline",
                npgsql => npgsql.SetPostgresVersion(14, 0))
            .Options);
}
