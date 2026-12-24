using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 5 schema artifacts: the Users suspension fields in the EF model, the verification-only migration, the
/// companion apply script and the rollback script. Files only; nothing is applied. Trigger behaviour is verified in
/// rolled-back database sessions once the script is applied to the isolated project.
/// </summary>
public sealed class UserAccountSuspensionSchemaTests
{
    private const string MigrationId = "20261220160348_AddUserAccountSuspension";

    [Fact]
    public void Migration_is_last_follows_the_audit_log_and_target_stays_pinned()
    {
        using var context = OfflineContext();
        var migrations = context.Database.GetMigrations().ToList();

        Assert.Equal("20261223184551_AddSubscriptionManagement", migrations[^1]); // FR-083 (proposed, not applied)
        Assert.Equal("20261222131339_AddMealPlanExpiry", migrations[^2]); // FR-082
        Assert.Equal("20261220204530_AddCatalogRetirement", migrations[^3]); // FR-077 Part 9A
        Assert.Equal(MigrationId, migrations[^4]);
        Assert.Equal("20261220144501_AddAdminAuditLog", migrations[^5]);
        Assert.Equal("20261114105432_AddMealCatalogSeed", DatabaseMigrationRunner.TargetMigration);
        Assert.False(context.Database.HasPendingModelChanges(), "the model snapshot must match the model");
    }

    [Fact]
    public void Model_maps_status_metadata_checks_indexes_and_restricted_administrator()
    {
        using var context = OfflineContext();
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(User))!;

        var status = entity.FindProperty(nameof(User.AccountStatus))!;
        Assert.False(status.IsNullable);
        Assert.Equal(20, status.GetMaxLength());
        Assert.Equal("Active", status.GetDefaultValue());
        Assert.True(entity.FindProperty(nameof(User.SuspendedAt))!.IsNullable);
        Assert.True(entity.FindProperty(nameof(User.SuspendedByUserID))!.IsNullable);
        Assert.Equal(
            ["CK_Users_AccountStatus", "CK_Users_Role", "CK_Users_Suspension"],
            entity.GetCheckConstraints().Select(c => c.Name).Order());
        Assert.Equal("\"AccountStatus\" IN ('Active', 'Suspended')", entity.GetCheckConstraints().Single(c => c.Name == "CK_Users_AccountStatus").Sql);
        Assert.Contains("IX_Users_AccountStatus", entity.GetIndexes().Select(i => i.GetDatabaseName()));
        Assert.Contains("IX_Users_SuspendedByUserID", entity.GetIndexes().Select(i => i.GetDatabaseName()));
        var administrator = Assert.Single(entity.GetForeignKeys(), fk => fk.Properties.Single().Name == nameof(User.SuspendedByUserID));
        Assert.Equal(typeof(User), administrator.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Restrict, administrator.DeleteBehavior);
        Assert.Equal("FK_Users_Users_SuspendedByUserID", administrator.GetConstraintName());
    }

    [Fact]
    public void New_accounts_start_active_with_no_suspension_values()
    {
        var user = new User();

        Assert.Equal(DomainRules.AccountStatuses.Active, user.AccountStatus);
        Assert.Null(user.SuspendedAt);
        Assert.Null(user.SuspendedByUserID);
        Assert.Equal(["Active", "Suspended"], DomainRules.AccountStatuses.All);
    }

    [Fact]
    public void Model_and_script_agree_on_the_consistency_rule()
    {
        using var context = OfflineContext();
        var rule = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(User))!
            .GetCheckConstraints().Single(c => c.Name == "CK_Users_Suspension").Sql;
        var script = Squash(Code(ApplyScript()));

        Assert.Equal(
            "(\"AccountStatus\" = 'Active' AND \"SuspendedAt\" IS NULL AND \"SuspendedByUserID\" IS NULL) OR (\"AccountStatus\" = 'Suspended' AND \"SuspendedAt\" IS NOT NULL AND \"SuspendedByUserID\" IS NOT NULL)",
            rule);
        Assert.Contains("CHECK (" + rule + ")", script, StringComparison.Ordinal);
        Assert.Contains("CHECK (\"AccountStatus\" IN ('Active', 'Suspended'))", script, StringComparison.Ordinal);
        Assert.Contains("FOREIGN KEY (\"SuspendedByUserID\") REFERENCES public.\"Users\" (\"UserID\") ON DELETE RESTRICT", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Migration_performs_no_ddl_requires_enable_always_and_down_refuses()
    {
        var text = Normalize(File.ReadAllText(FindFile("Migrations", MigrationId + ".cs")));

        Assert.DoesNotContain("AddColumn<", text, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateIndex(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("AddCheckConstraint(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("AddForeignKey(", text, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\b(CREATE|ALTER|DROP)\s+(TABLE|INDEX|TRIGGER|FUNCTION|COLUMN)\b"), text);
        Assert.Contains("this migration performs no DDL", text, StringComparison.Ordinal);
        Assert.Contains("fr077 rollback refused", text, StringComparison.Ordinal);
        Assert.Contains("tgname = 'users_protect_account_status'", text, StringComparison.Ordinal);
        Assert.Contains("AND tgenabled = 'A' AND NOT tgisinternal", text, StringComparison.Ordinal);
        // users_protect_role must still be there, unchanged.
        Assert.Contains("tgname = 'users_protect_role'", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_script_is_one_guarded_transaction_and_keeps_existing_data()
    {
        var sql = Code(ApplyScript());

        Assert.Equal(1, Count(sql, "BEGIN;"));
        Assert.Equal(1, Count(sql, "COMMIT;"));
        Assert.True(sql.IndexOf("BEGIN;", StringComparison.Ordinal) < sql.IndexOf("DO $api_stopped$", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("api_sessions > 0", StringComparison.Ordinal) < sql.IndexOf("ALTER TABLE", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("preconditions not met", StringComparison.Ordinal) < sql.IndexOf("ALTER TABLE", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("CREATE TEMP TABLE fr077_suspension_before", StringComparison.Ordinal) < sql.IndexOf("ADD COLUMN", StringComparison.Ordinal));
        // Re-runnable, and no row is written or removed.
        Assert.Equal(3, Count(sql, "ADD COLUMN IF NOT EXISTS"));
        Assert.Contains("ADD COLUMN IF NOT EXISTS \"AccountStatus\" character varying(20) NOT NULL DEFAULT 'Active';", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\b(UPDATE\s+public|DELETE\s+FROM|INSERT\s+INTO\s+public|TRUNCATE|DROP\s+(TABLE|COLUMN))\b"), sql);
        // Verification covers the original values, the first-install state, re-run state and the audit log.
        foreach (var check in new[] { "'Users rows changed; '", "'an existing account is not Active; '", "'existing suspensions changed; '",
                     "'audit entries changed; '", "'Users privileges changed; '", "'Users policies changed; '", "'an existing protection function changed; '" })
        {
            Assert.Contains(check, sql, StringComparison.Ordinal);
        }

        Assert.True(sql.LastIndexOf("$verify$;", StringComparison.Ordinal) < sql.LastIndexOf("COMMIT;", StringComparison.Ordinal));
        // The audit log must already be installed with ENABLE ALWAYS triggers; it is not changed here.
        Assert.Contains("FR-077 audit log with ENABLE ALWAYS triggers", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TRIGGER admin_audit", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("FUNCTION public.protect_admin_audit_entry", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Trigger_is_enable_always_and_only_a_declared_admin_on_the_trusted_backend_can_change_status()
    {
        var sql = Squash(Code(ApplyScript()));

        Assert.Contains("CREATE TRIGGER users_protect_account_status BEFORE INSERT OR UPDATE ON public.\"Users\" FOR EACH ROW EXECUTE FUNCTION public.protect_user_account_status();", sql, StringComparison.Ordinal);
        Assert.Contains("ALTER TABLE public.\"Users\" ENABLE ALWAYS TRIGGER users_protect_account_status;", sql, StringComparison.Ordinal);
        Assert.Contains("SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp", sql, StringComparison.Ordinal);
        Assert.Contains("('users_protect_account_status', 'public.\"Users\"', 'public.protect_user_account_status()', 'A')", sql, StringComparison.Ordinal);
        Assert.Contains("('users_protect_role', 'public.\"Users\"', 'public.protect_user_role()', 'O')", sql, StringComparison.Ordinal);

        // Order inside the function: new accounts Active; unchanged fields pass; then trusted, admin, role, values.
        string[] order =
        [
            "RAISE EXCEPTION 'account_must_start_active'",
            "RETURN NEW; END IF; IF NEW.\"AccountStatus\" IS NOT DISTINCT FROM OLD.\"AccountStatus\"",
            "RAISE EXCEPTION 'account_status_requires_trusted_backend'",
            "RAISE EXCEPTION 'account_status_requires_system_administrator'",
            "RAISE EXCEPTION 'account_status_change_must_preserve_role'",
            "RAISE EXCEPTION 'account_suspension_is_fixed'",
            "NEW.\"SuspendedAt\" := now(); NEW.\"SuspendedByUserID\" := actor;",
            "NEW.\"SuspendedAt\" := NULL; NEW.\"SuspendedByUserID\" := NULL;",
        ];
        var positions = order.Select(item => sql.IndexOf(item, StringComparison.Ordinal)).ToArray();
        Assert.All(positions, position => Assert.True(position >= 0));
        Assert.Equal(positions.Order(), positions);
        Assert.Contains("current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'Admin'", sql, StringComparison.Ordinal);
        Assert.Contains("account.\"UserID\" = actor AND account.\"Role\" = 'Admin'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_script_never_redefines_existing_protections_or_grants_table_access()
    {
        var sql = Code(ApplyScript());

        Assert.DoesNotContain("FUNCTION public.protect_user_role", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("FUNCTION public.is_trusted_backend", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TRIGGER IF EXISTS users_protect_role", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"\bGRANT\b"), sql);
        Assert.DoesNotMatch(new Regex(@"\b(CREATE|ALTER|DROP)\s+POLICY\b"), sql);
        Assert.DoesNotContain("DISABLE TRIGGER", sql, StringComparison.Ordinal);
        Assert.Contains("REVOKE ALL ON FUNCTION public.protect_user_account_status() FROM PUBLIC;", sql, StringComparison.Ordinal);
        Assert.Contains("Remaining limitation", ApplyScript(), StringComparison.Ordinal);
    }

    [Fact]
    public void Rollback_requires_confirmation_when_accounts_are_suspended_and_keeps_other_values()
    {
        var sql = Code(File.ReadAllText(FindFile("Scripts", "RollbackUserAccountSuspension.sql")));

        Assert.Contains("current_setting('smartnutrition.fr077_discard_suspensions', true) IS DISTINCT FROM 'yes'", sql, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("fr077_discard_suspensions", StringComparison.Ordinal) < sql.IndexOf("DROP TRIGGER", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("api_sessions > 0", StringComparison.Ordinal) < sql.IndexOf("DROP ", StringComparison.Ordinal));
        Assert.Contains("'fr077 suspension rollback: Users rows changed'", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("protect_user_role()", sql.Replace("tgname = 'users_protect_role'", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("AdminAuditLog", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Deletion_keeps_the_suspending_administrator()
    {
        Assert.Equal(
            "SELECT COUNT(*) FROM public.\"Users\" WHERE \"SuspendedByUserID\" = @userId",
            DeletionSql.BlockingReferenceCounts[^1]);
        Assert.Equal(
            "SELECT COUNT(*) FROM public.\"AdminAuditLog\" WHERE \"ActorUserID\" = @userId",
            DeletionSql.BlockingReferenceCounts[^3]);
        Assert.Equal(
            "SELECT COUNT(*) FROM public.\"SubscriptionPeriods\" WHERE \"GrantedByUserID\" = @userId",
            DeletionSql.BlockingReferenceCounts[^2]); // FR-083 granting administrator
    }

    private static string ApplyScript() => File.ReadAllText(FindFile("Scripts", "ApplyUserAccountSuspension.sql"));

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
