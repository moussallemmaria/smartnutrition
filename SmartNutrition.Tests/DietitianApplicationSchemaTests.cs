using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-076 schema artifacts: EF model, the verification-only migration, the companion apply script and the rollback
/// script. Files only; nothing is applied. Trigger behaviour is verified separately in rolled-back database sessions.
/// </summary>
public sealed class DietitianApplicationSchemaTests
{
    private const string MigrationId = "20261216180351_AddDietitianApplications";

    [Fact]
    public void Migration_follows_platform_fees_snapshot_matches_and_target_stays_pinned()
    {
        using var context = OfflineContext();
        var migrations = context.Database.GetMigrations().ToList();

        Assert.Equal("20261223184551_AddSubscriptionManagement", migrations[^1]); // FR-083 (proposed, not applied)
        Assert.Equal("20261222131339_AddMealPlanExpiry", migrations[^2]); // FR-082
        Assert.Equal("20261220204530_AddCatalogRetirement", migrations[^3]); // FR-077 Part 9A
        Assert.Equal("20261220160348_AddUserAccountSuspension", migrations[^4]); // FR-077 Part 5
        Assert.Equal("20261220144501_AddAdminAuditLog", migrations[^5]); // FR-077
        Assert.Equal(MigrationId, migrations[^6]);
        Assert.Equal("20261216101325_AddPlatformClinicFees", migrations[^7]);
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
        Assert.Contains("fr076 rollback refused", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Model_maps_table_checks_unique_indexes_and_restricted_reviewer()
    {
        using var context = OfflineContext();
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(DietitianApplication))!;

        Assert.Equal("DietitianApplications", entity.GetTableName());
        Assert.Equal(
            ["CK_DietitianApplications_Modes", "CK_DietitianApplications_Review", "CK_DietitianApplications_Status"],
            entity.GetCheckConstraints().Select(c => c.Name).Order());
        var pending = entity.GetIndexes().Single(i => i.GetDatabaseName() == "UX_DietitianApplications_OnePendingPerApplicant");
        var approved = entity.GetIndexes().Single(i => i.GetDatabaseName() == "UX_DietitianApplications_OneApprovedPerApplicant");
        Assert.True(pending.IsUnique);
        Assert.Equal("\"Status\" = 'Pending'", pending.GetFilter());
        Assert.True(approved.IsUnique);
        Assert.Equal("\"Status\" = 'Approved'", approved.GetFilter());
        var reviewer = entity.GetForeignKeys().Single();
        Assert.Equal(nameof(DietitianApplication.ReviewedByUserID), reviewer.Properties.Single().Name);
        Assert.Equal(DeleteBehavior.Restrict, reviewer.DeleteBehavior);
    }

    [Fact]
    public void Apply_script_is_one_transaction_and_refuses_while_the_api_is_connected()
    {
        var sql = Code(ApplyScript());

        Assert.Equal(1, Count(sql, "BEGIN;"));
        Assert.Equal(1, Count(sql, "COMMIT;"));
        Assert.Contains("usename IN ('smartnutrition_trusted', 'smartnutrition_api')", sql, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("api_sessions > 0", StringComparison.Ordinal) < sql.IndexOf("CREATE TABLE", StringComparison.Ordinal));
    }

    [Fact]
    public void Apply_script_secures_table_and_functions()
    {
        var sql = Squash(Code(ApplyScript()));

        Assert.Contains("ALTER TABLE public.\"DietitianApplications\" ENABLE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE POLICY", sql, StringComparison.Ordinal);
        Assert.Contains("GRANT SELECT, INSERT, UPDATE ON TABLE public.\"DietitianApplications\" TO smartnutrition_trusted;", sql, StringComparison.Ordinal);
        Assert.Equal(1, Count(sql, "GRANT "));
        Assert.Equal(2, Count(sql, "SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp"));
        Assert.Contains("REFERENCES auth.users (id) ON DELETE RESTRICT", sql, StringComparison.Ordinal);
        Assert.Contains("REFERENCES public.\"Users\" (\"UserID\") ON DELETE RESTRICT", sql, StringComparison.Ordinal);
        Assert.Contains("REVOKE ALL ON FUNCTION public.protect_dietitian_application() FROM PUBLIC;", sql, StringComparison.Ordinal);
        Assert.Contains("REVOKE ALL ON FUNCTION public.protect_dietitian_applicant_user() FROM PUBLIC;", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_script_never_redefines_existing_protections()
    {
        var sql = Code(ApplyScript());

        foreach (var existing in new[] { "protect_user_role", "protect_dietitian_verification", "protect_dietitian_clinic",
                     "record_dietitian_clinic_change", "is_trusted_backend", "session_actor_user_id" })
        {
            Assert.DoesNotMatch(new Regex($@"FUNCTION\s+public\.{existing}\s*\("), sql);
        }

        Assert.DoesNotContain("__EFMigrationsHistory", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"INSERT INTO public\.""(Users|Dietitians|DietitianLanguages)"""), sql);
    }

    [Fact]
    public void Trigger_enforces_trusted_writes_single_decision_admin_actor_and_permanent_history()
    {
        var sql = Code(ApplyScript());

        foreach (var code in new[]
                 {
                     "dietitian_application_history_is_permanent", "dietitian_application_requires_trusted_backend",
                     "dietitian_application_must_start_pending", "dietitian_application_applicant_has_account",
                     "dietitian_application_already_reviewed", "dietitian_application_details_are_immutable",
                     "dietitian_application_requires_system_administrator", "dietitian_application_approval_incomplete",
                     "dietitian_applicant_cannot_create_user_profile",
                 })
        {
            Assert.Contains($"RAISE EXCEPTION '{code}'", sql, StringComparison.Ordinal);
        }

        Assert.Contains("BEFORE INSERT OR UPDATE OR DELETE ON public.\"DietitianApplications\"", Squash(sql), StringComparison.Ordinal);
        Assert.Contains("BEFORE TRUNCATE ON public.\"DietitianApplications\"", Squash(sql), StringComparison.Ordinal);
        Assert.Contains("BEFORE INSERT ON public.\"Users\"", Squash(sql), StringComparison.Ordinal);
        Assert.Contains("dietitian.\"ClinicID\" IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'Admin'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_refusal_codes_match_the_script()
    {
        var sql = ApplyScript();
        var service = File.ReadAllText(FindFile("Professional", "DietitianApplicationService.cs"));
        var codes = Regex.Matches(service, "\"((?:dietitian_application_[a-z_]+)|(?:UX_DietitianApplications_[A-Za-z]+))\"")
            .Select(m => m.Groups[1].Value).Distinct().ToList();

        Assert.NotEmpty(codes);
        Assert.All(codes, code => Assert.Contains(code, sql, StringComparison.Ordinal));
        Assert.Contains("dietitian_applicant_cannot_create_user_profile",
            File.ReadAllText(FindFile("Controllers", "ProfileController.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void Rollback_requires_confirmation_before_discarding_history()
    {
        var sql = Code(File.ReadAllText(FindFile("Scripts", "RollbackDietitianApplications.sql")));

        Assert.Contains("smartnutrition.fr076_discard_applications", sql, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("fr076_discard_applications", StringComparison.Ordinal) < sql.IndexOf("DROP TABLE", StringComparison.Ordinal));
        Assert.DoesNotContain("DELETE FROM public.\"Users\"", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DELETE FROM public.\"Dietitians\"", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Account_deletion_counts_the_reviewing_administrator()
    {
        Assert.Equal(
            "SELECT COUNT(*) FROM public.\"DietitianApplications\" WHERE \"ReviewedByUserID\" = @userId",
            DeletionSql.BlockingReferenceCounts[^4]);
    }

    private static string ApplyScript() => File.ReadAllText(FindFile("Scripts", "ApplyDietitianApplications.sql"));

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
