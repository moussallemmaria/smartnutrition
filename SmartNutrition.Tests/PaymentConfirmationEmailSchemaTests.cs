using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-070 confirmation email table: migration, model and companion script. Offline only: no test here opens a
/// database connection, and the script is not applied anywhere by these tests.
/// </summary>
public sealed class PaymentConfirmationEmailSchemaTests
{
    private const string MigrationId = "20261214120000_AddPaymentConfirmationEmails";

    [Fact]
    public void Migration_follows_fr069_only_fr073_follows_it_and_the_target_stays_pinned()
    {
        using var context = OfflineContext();
        var migrations = context.Database.GetMigrations().ToList();

        Assert.Equal("20261223184551_AddSubscriptionManagement", migrations[^1]); // FR-083 (proposed, not applied)
        Assert.Equal("20261222131339_AddMealPlanExpiry", migrations[^2]); // FR-082
        Assert.Equal("20261220204530_AddCatalogRetirement", migrations[^3]); // FR-077 Part 9A
        Assert.Equal("20261220160348_AddUserAccountSuspension", migrations[^4]); // FR-077 Part 5
        Assert.Equal("20261220144501_AddAdminAuditLog", migrations[^5]); // FR-077
        Assert.Equal("20261216180351_AddDietitianApplications", migrations[^6]); // FR-076
        Assert.Equal("20261216101325_AddPlatformClinicFees", migrations[^7]);
        Assert.Equal("20261215122420_AddAppointmentClinicOwnership", migrations[^8]);
        Assert.Equal(MigrationId, migrations[^9]);
        Assert.Equal("20261213200000_AddPaymentRecordLost", migrations[^10]);
        Assert.Equal("20261114105432_AddMealCatalogSeed", DatabaseMigrationRunner.TargetMigration);
    }

    [Fact]
    public void Model_keys_one_row_per_payment_removed_with_the_payment_and_holds_no_personal_data()
    {
        using var context = OfflineContext();
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PaymentConfirmationEmail))!;

        Assert.Equal("PaymentConfirmationEmails", entity.GetTableName());
        Assert.Equal(["PaymentID"], entity.FindPrimaryKey()!.Properties.Select(property => property.Name));
        var foreignKey = Assert.Single(entity.GetForeignKeys());
        Assert.Equal(typeof(Payment), foreignKey.PrincipalEntityType.ClrType);
        Assert.True(foreignKey.IsUnique);
        Assert.Equal(DeleteBehavior.Cascade, foreignKey.DeleteBehavior);
        Assert.Equal(
            ["Attempts", "CreatedAt", "LastAttemptAt", "PaymentID", "SentAt", "Status"],
            entity.GetProperties().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(
            "\"Status\" IN ('Sending', 'Sent', 'Failed')",
            entity.GetCheckConstraints().Single(check => check.Name == "CK_PaymentConfirmationEmails_Status").Sql);
    }

    [Fact]
    public void Migration_up_schema_statements_are_identical_to_the_companion_script()
    {
        var up = Flatten(MigrationSql("Up"));
        var script = Flatten(Script());

        Assert.Contains(up, script, StringComparison.Ordinal);
        Assert.Contains("ENABLE ROW LEVEL SECURITY", up, StringComparison.Ordinal);
        Assert.Contains("ON DELETE CASCADE", up, StringComparison.Ordinal);
        Assert.Contains("GRANT SELECT, INSERT, UPDATE ON public.\"PaymentConfirmationEmails\" TO smartnutrition_trusted", up, StringComparison.Ordinal);
        Assert.Contains("REVOKE ALL ON public.\"PaymentConfirmationEmails\" FROM authenticated", up, StringComparison.Ordinal);
        Assert.DoesNotContain("Email\"", up.Replace("PaymentConfirmationEmails\"", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Companion_script_is_one_checked_transaction_that_changes_no_existing_table()
    {
        var code = Code(Script());

        Assert.StartsWith("BEGIN;", code.Trim(), StringComparison.Ordinal);
        Assert.EndsWith("COMMIT;", code.Trim(), StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'FR-069 is not applied", code, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'FR-070: payments or appointments changed", code, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "ALTER TABLE public.\"Payments\"", "ALTER TABLE public.\"Appointments\"", "CREATE OR REPLACE FUNCTION", "DROP TABLE", "DROP COLUMN", "DROP CONSTRAINT", "DROP POLICY", "__EFMigrationsHistory", "punnhqbwgvprdjrvtwpf" })
        {
            Assert.DoesNotContain(forbidden, code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Migration_down_refuses_while_any_confirmation_was_sent()
    {
        var down = MigrationSql("Down");
        var guard = down.IndexOf("RAISE EXCEPTION 'FR-070 rollback refused", StringComparison.Ordinal);
        var drop = down.IndexOf("DROP TABLE IF EXISTS public.\"PaymentConfirmationEmails\"", StringComparison.Ordinal);

        Assert.True(guard > 0 && drop > guard);
        Assert.Contains("\"Status\" = 'Sent'", down, StringComparison.Ordinal);
    }

    private static ApplicationDbContext OfflineContext()
    {
        // Offline model only: the port is closed and no command is ever executed.
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(
                "Host=127.0.0.1;Port=1;Database=ef_design_time_offline;Username=ef;Password=offline",
                npgsql => npgsql.SetPostgresVersion(14, 0))
            .Options;
        return new ApplicationDbContext(options);
    }

    private static string MigrationSql(string method)
    {
        var source = Normalize(File.ReadAllText(FindFile("Migrations", MigrationId + ".cs")));
        var start = source.IndexOf($"protected override void {method}(", StringComparison.Ordinal);
        var open = source.IndexOf("\"\"\"", start, StringComparison.Ordinal) + 3;
        var close = source.IndexOf("\"\"\"", open, StringComparison.Ordinal);
        return source[open..close];
    }

    private static string Script() => Normalize(File.ReadAllText(FindFile("Scripts", "ApplyPaymentConfirmationEmails.sql")));

    private static string Flatten(string sql) => Regex.Replace(Code(sql), @"\s+", " ").Trim();

    private static string Code(string sql) => Regex.Replace(sql, "--[^\n]*", string.Empty);

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string FindFile(string folder, string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, folder, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException(fileName);
    }
}
