using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-069 Phase 1: the payment-attempt schema, its EF migration and the companion SQL script.
/// Offline only: no test here opens a database connection.
/// </summary>
public class PaymentAttemptsSchemaTests
{
    private const string MigrationId = "20261213180000_AddPaymentAttempts";

    private static readonly string[] OriginalPaymentColumns =
    [
        "PaymentID", "UserID", "AppointmentID", "SubscriptionID", "ClinicID", "Amount", "Currency",
        "Method", "Purpose", "Provider", "ProviderReference", "Status", "CreatedAt",
    ];

    private static readonly string[] ExistingPaymentRules =
    [
        "payment_writes_require_trusted_backend",
        "cannot_delete_deposit_for_booked_appointment",
        "refunded_payment_cannot_succeed",
        "deposit_already_settled",
        "deposit_amount_mismatch",
        "refund_requires_unbooked_appointment",
    ];

    [Fact]
    public void Migration_is_discoverable_after_fr068_and_the_target_stays_pinned()
    {
        using var context = OfflineContext();
        var migrations = context.Database.GetMigrations().ToList();

        Assert.Contains(MigrationId, migrations);
        Assert.True(
            migrations.IndexOf(MigrationId) > migrations.IndexOf("20261213120000_AddAppointmentCreatedAt"),
            "AddPaymentAttempts must follow AddAppointmentCreatedAt.");
        // Only the FR-069 record-loss migration (option b) follows it.
        Assert.Equal("20261213200000_AddPaymentRecordLost", migrations[migrations.IndexOf(MigrationId) + 1]);
        // Then FR-070, FR-073, FR-075, FR-076 and FR-077 (admin audit log, then account suspension), in that order.
        Assert.Equal("20261223184551_AddSubscriptionManagement", migrations[^1]); // FR-083 (proposed, not applied)
        Assert.Equal("20261222131339_AddMealPlanExpiry", migrations[^2]); // FR-082
        Assert.Equal("20261220204530_AddCatalogRetirement", migrations[^3]); // FR-077 Part 9A
        Assert.Equal("20261220160348_AddUserAccountSuspension", migrations[^4]); // FR-077 Part 5
        Assert.Equal("20261220144501_AddAdminAuditLog", migrations[^5]); // FR-077
        Assert.Equal("20261216180351_AddDietitianApplications", migrations[^6]); // FR-076
        Assert.Equal("20261213200000_AddPaymentRecordLost", migrations[^10]);
        Assert.Equal("20261214120000_AddPaymentConfirmationEmails", migrations[^9]);
        Assert.Equal("20261215122420_AddAppointmentClinicOwnership", migrations[^8]);
        Assert.Equal("20261216101325_AddPlatformClinicFees", migrations[^7]);
        Assert.Equal("20261114105432_AddMealCatalogSeed", DatabaseMigrationRunner.TargetMigration);
    }

    [Fact]
    public void Model_keeps_the_settled_deposit_index_and_adds_the_fr069_rules()
    {
        using var context = OfflineContext();
        var model = context.GetService<IDesignTimeModel>().Model;
        var payment = model.FindEntityType(typeof(Payment))!;
        var indexes = payment.GetIndexes().ToDictionary(index => index.GetDatabaseName()!);

        Assert.True(indexes["UX_Payments_OneSucceededDeposit"].IsUnique);
        Assert.Equal(
            "\"Purpose\" = 'AppointmentDeposit' AND \"Status\" = 'Succeeded'",
            indexes["UX_Payments_OneSucceededDeposit"].GetFilter());
        Assert.True(indexes["UX_Payments_OnePendingDepositAttempt"].IsUnique);
        Assert.Equal(
            "\"Purpose\" = 'AppointmentDeposit' AND \"Status\" = 'Pending'",
            indexes["UX_Payments_OnePendingDepositAttempt"].GetFilter());
        Assert.True(indexes["UX_Payments_ProviderReference"].IsUnique);
        Assert.Equal(
            ["Provider", "ProviderReference"],
            indexes["UX_Payments_ProviderReference"].Properties.Select(property => property.Name));

        var checks = payment.GetCheckConstraints().ToDictionary(check => check.ModelName, check => check.Sql);
        Assert.Equal(
            "\"Status\" IN ('Pending', 'Succeeded', 'Failed', 'Refunded', 'RefundPending', 'Reversed')",
            checks["CK_Payments_Status"]);
        Assert.Contains("'LateAfterHold'", checks["CK_Payments_StatusReason"], StringComparison.Ordinal);

        foreach (var column in new[] { "StatusReason", "AttemptExpiresAt", "VerifiedAt", "UpdatedAt", "ReversalReference" })
        {
            Assert.True(payment.FindProperty(column)!.IsNullable, $"{column} must be nullable");
        }

        Assert.Equal(0, payment.FindProperty(nameof(Payment.ReversalAttempts))!.GetDefaultValue());

        var callbacks = model.FindEntityType(typeof(PaymentCallbackEvent))!;
        Assert.Equal("PaymentCallbackEvents", callbacks.GetTableName());
        Assert.Contains(
            callbacks.GetIndexes(),
            index => index.IsUnique && index.GetDatabaseName() == "UX_PaymentCallbackEvents_ProviderEvent");
        var foreignKey = Assert.Single(callbacks.GetForeignKeys());
        Assert.Equal(typeof(Payment), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.SetNull, foreignKey.DeleteBehavior);
    }

    [Fact]
    public void Companion_script_is_one_safe_transaction_for_the_isolated_project_only()
    {
        var sql = Script();
        var code = Code(sql);

        Assert.StartsWith("-- FR-069", sql, StringComparison.Ordinal);
        Assert.Equal(1, Count(sql, "\nBEGIN;\n"));
        Assert.EndsWith("COMMIT;\n", sql, StringComparison.Ordinal);
        Assert.Contains("Do not run it against the", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("punnhqbwgvprdjrvtwpf", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TRUNCATE", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE FROM", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UPDATE public.", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("INSERT INTO", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("__EFMigrationsHistory", code, StringComparison.Ordinal);
        Assert.DoesNotContain("PASSWORD", code, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Companion_script_leaves_existing_policies_grants_and_the_appointment_trigger_alone()
    {
        var sql = Script();
        var code = Code(sql);

        Assert.DoesNotContain("protect_appointment_status", code, StringComparison.Ordinal);
        Assert.DoesNotContain("POLICY", code, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TRIGGER", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CREATE TRIGGER", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UX_Payments_OneSucceededDeposit", code, StringComparison.Ordinal);

        // Grants and revokes touch only the new callback table.
        foreach (Match statement in Regex.Matches(code, @"(?m)^\s*(GRANT|REVOKE)\b[^;]*;"))
        {
            Assert.Contains("public.\"PaymentCallbackEvents\"", statement.Value, StringComparison.Ordinal);
        }

        Assert.Contains("ALTER TABLE public.\"PaymentCallbackEvents\" ENABLE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Companion_script_keeps_the_live_function_header_and_every_existing_rule_word_for_word()
    {
        var sql = Script();
        var proposed = Normalize(File.ReadAllText(FindScript("ProposedSupabaseAuthRlsAndStorage.sql")));

        // Header exactly as pg_get_functiondef reported it on the isolated project (Phase 0).
        Assert.Contains(
            "CREATE OR REPLACE FUNCTION public.protect_payment_write()\n"
            + " RETURNS trigger\n"
            + " LANGUAGE plpgsql\n"
            + " SECURITY DEFINER\n"
            + " SET search_path TO 'pg_catalog', 'public', 'pg_temp'\n"
            + "AS $function$\n",
            sql,
            StringComparison.Ordinal);

        // The base (pre-FR-069) body, without its final RETURN, appears unchanged and first once the
        // one marked FR-069 DELETE block is set aside.
        var baseBody = Regex.Match(
            proposed,
            @"CREATE OR REPLACE FUNCTION public\.protect_payment_write\(\).*?AS \$\$\n(?<body>.*?)\n    RETURN NEW;\nEND;\n\$\$;",
            RegexOptions.Singleline).Groups["body"].Value;
        Assert.False(string.IsNullOrWhiteSpace(baseBody));
        var companionBody = sql[sql.IndexOf("AS $function$\n", StringComparison.Ordinal)..];
        var deleteBlock = Regex.Match(
            companionBody,
            @"    -- FR-069 DELETE:.*?\n    END IF;\n\n",
            RegexOptions.Singleline);
        Assert.True(deleteBlock.Success, "the FR-069 DELETE block is marked");
        Assert.Contains("RAISE EXCEPTION 'payment_unresolved_cannot_be_deleted'", deleteBlock.Value, StringComparison.Ordinal);
        Assert.Contains("OLD.\"Status\" IN ('Pending', 'RefundPending')", deleteBlock.Value, StringComparison.Ordinal);
        Assert.True(
            deleteBlock.Index > companionBody.IndexOf("'payment_writes_require_trusted_backend'", StringComparison.Ordinal),
            "the trusted-backend check still runs first");
        var withoutDeleteBlock = companionBody.Remove(deleteBlock.Index, deleteBlock.Length);
        Assert.StartsWith("AS $function$\n" + baseBody + "\n", withoutDeleteBlock, StringComparison.Ordinal);

        foreach (var rule in ExistingPaymentRules)
        {
            Assert.Contains($"RAISE EXCEPTION '{rule}'", companionBody, StringComparison.Ordinal);
        }

        // The FR-069 rules come after every existing rule.
        var lastExisting = companionBody.IndexOf("'refund_requires_unbooked_appointment'", StringComparison.Ordinal);
        foreach (var rule in new[]
                 {
                     "payment_details_are_immutable", "payment_status_transition_not_allowed",
                     "payment_status_reason_required", "payment_attempt_requires_provider_reference",
                     "appointment_not_awaiting_deposit", "deposit_hold_expired",
                     "payment_reference_required_until_resolved",
                 })
        {
            var position = companionBody.IndexOf($"RAISE EXCEPTION '{rule}'", StringComparison.Ordinal);
            Assert.True(position > lastExisting, $"{rule} must follow the existing rules");
        }

        Assert.Contains(
            "clock_timestamp() >= LEAST(appointment.\"CreatedAt\" + interval '30 minutes', appointment.\"StartsAt\")",
            companionBody,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Companion_script_allows_fr004_anonymisation_and_the_fr065_deposit_move()
    {
        var sql = Script();

        // FR-004 Billing anonymisation clears UserID and ProviderReference only.
        Assert.Contains("(NEW.\"UserID\" IS DISTINCT FROM OLD.\"UserID\" AND NEW.\"UserID\" IS NOT NULL)", sql, StringComparison.Ordinal);
        Assert.Contains("AND NEW.\"ProviderReference\" IS NOT NULL", sql, StringComparison.Ordinal);
        // FR-065 reschedule moves a settled deposit to the replacement appointment.
        Assert.Contains("AND NOT (OLD.\"Status\" = 'Succeeded' AND NEW.\"Status\" = 'Succeeded')", sql, StringComparison.Ordinal);
        // FR-065 dietitian cancellation: Succeeded -> Refunded stays allowed.
        Assert.Contains("OR (OLD.\"Status\" = 'Succeeded' AND NEW.\"Status\" = 'Refunded')", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Companion_script_keeps_references_until_a_deposit_is_resolved()
    {
        var sql = Script();

        // The provider reference cannot be cleared while the deposit is Pending or RefundPending.
        Assert.Contains(
            "AND NEW.\"ProviderReference\" IS NULL\n"
            + "           AND (OLD.\"Status\" IN ('Pending', 'RefundPending') OR NEW.\"Status\" IN ('Pending', 'RefundPending')) THEN\n"
            + "            RAISE EXCEPTION 'payment_reference_required_until_resolved';",
            sql,
            StringComparison.Ordinal);

        // ReversalReference: set once, then only cleared.
        Assert.Contains(
            "IF OLD.\"ReversalReference\" IS NOT NULL\n"
            + "           AND NEW.\"ReversalReference\" IS NOT NULL\n"
            + "           AND NEW.\"ReversalReference\" IS DISTINCT FROM OLD.\"ReversalReference\" THEN\n"
            + "            RAISE EXCEPTION 'payment_details_are_immutable';",
            sql,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Migration_up_schema_statements_are_identical_to_the_companion_script()
    {
        var up = MigrationSql("Up");
        var script = Flatten(Script());
        var blocks = Regex.Split(up, @"\n\s*\n")
            .Select(Flatten)
            .Where(block => block.Length > 0)
            .ToList();

        Assert.Equal(11, blocks.Count);
        foreach (var block in blocks)
        {
            Assert.Contains(block, script, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Callback_log_is_append_only_for_the_trusted_login_in_both_the_migration_and_the_script()
    {
        foreach (var (name, sql) in new[] { ("migration", Code(MigrationSql("Up"))), ("script", Code(Script())) })
        {
            var statements = Regex.Matches(sql, @"(?m)^\s*(GRANT|REVOKE)\b[^;]*;")
                .Select(match => Regex.Replace(match.Value, @"\s+", " ").Trim())
                .ToList();
            var trusted = statements.Where(statement => statement.EndsWith(" smartnutrition_trusted;", StringComparison.Ordinal)).ToList();

            Assert.Equal(
                [
                    "REVOKE UPDATE, DELETE ON public.\"PaymentCallbackEvents\" FROM smartnutrition_trusted;",
                    "GRANT SELECT, INSERT ON public.\"PaymentCallbackEvents\" TO smartnutrition_trusted;",
                ],
                trusted);
            Assert.DoesNotContain(
                statements,
                statement => statement.StartsWith("GRANT", StringComparison.Ordinal)
                    && (statement.Contains("UPDATE", StringComparison.Ordinal) || statement.Contains("DELETE", StringComparison.Ordinal)
                        || statement.Contains(" ALL ", StringComparison.Ordinal)));
            foreach (var role in new[] { "anon", "authenticated", "smartnutrition_api" })
            {
                Assert.True(
                    statements.Contains($"REVOKE ALL ON public.\"PaymentCallbackEvents\" FROM {role};"),
                    $"{name} must revoke all from {role}");
            }

            // The revoke comes before the grant, so the final rights are exactly SELECT and INSERT.
            Assert.True(
                sql.IndexOf("REVOKE UPDATE, DELETE", StringComparison.Ordinal)
                < sql.IndexOf("GRANT SELECT, INSERT", StringComparison.Ordinal),
                $"{name}: revoke before grant");
        }
    }

    [Fact]
    public void Migration_down_refuses_before_dropping_anything()
    {
        var down = MigrationSql("Down");
        var guard = down.IndexOf("DO $rollback_guard$", StringComparison.Ordinal);
        var firstDrop = down.IndexOf("DROP ", StringComparison.Ordinal);

        Assert.True(guard >= 0 && guard < firstDrop, "the rollback guard must run before any drop");
        Assert.Contains("protect_payment_write still has the FR-069 rules", down, StringComparison.Ordinal);
        Assert.Contains("Pending, RefundPending or Reversed payments exist", down, StringComparison.Ordinal);
        Assert.Contains("payments have values in FR-069 columns", down, StringComparison.Ordinal);
        Assert.Contains("PaymentCallbackEvents has % rows", down, StringComparison.Ordinal);
        Assert.Contains("\"StatusReason\" IS NOT NULL OR \"AttemptExpiresAt\" IS NOT NULL", down, StringComparison.Ordinal);
        Assert.Contains("\"ReversalReference\" IS NOT NULL OR \"ReversalAttempts\" <> 0", down, StringComparison.Ordinal);

        // The FR-069 marker the guard looks for is in the companion function and absent from the base one.
        var proposedFunction = Regex.Match(
            Normalize(File.ReadAllText(FindScript("ProposedSupabaseAuthRlsAndStorage.sql"))),
            @"CREATE OR REPLACE FUNCTION public\.protect_payment_write\(\).*?\$\$;",
            RegexOptions.Singleline).Value;
        Assert.DoesNotContain("payment_status_transition_not_allowed", proposedFunction, StringComparison.Ordinal);
        Assert.DoesNotContain("StatusReason", proposedFunction, StringComparison.Ordinal);
        Assert.Contains("payment_status_transition_not_allowed", Script(), StringComparison.Ordinal);
    }

    [Fact]
    public void Companion_script_fingerprint_covers_exactly_the_original_payment_columns()
    {
        var sql = Script();
        var lists = Regex.Matches(
                sql,
                "concat_ws\\('\\|', \"PaymentID\"(?<rest>[^)]*)\\)",
                RegexOptions.Singleline)
            .Select(match => Regex.Matches("\"PaymentID\"" + match.Groups["rest"].Value, "\"(?<name>[A-Za-z]+)\"")
                .Select(name => name.Groups["name"].Value)
                .ToArray())
            .ToList();

        Assert.Equal(2, lists.Count); // before and after
        foreach (var columns in lists)
        {
            Assert.Equal(OriginalPaymentColumns, columns);
        }

        Assert.Contains("\"RescheduledFromAppointmentID\", \"CreatedAt\"),", sql, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'fr069: payment rows changed; rolled back'", sql, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'fr069: appointment rows changed; rolled back'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Companion_script_checks_data_first_and_adds_no_volatile_default()
    {
        var sql = Script();

        var precheck = sql.IndexOf("DO $precheck$", StringComparison.Ordinal);
        var firstAlter = sql.IndexOf("ALTER TABLE", StringComparison.Ordinal);
        Assert.True(precheck > 0 && precheck < firstAlter, "pre-checks must run before any change");
        Assert.Contains("duplicated provider references", sql, StringComparison.Ordinal);
        Assert.Contains("more than one Pending deposit", sql, StringComparison.Ordinal);
        Assert.Contains("apply Scripts/ApplyAppointmentHoldTimestamp.sql first", sql, StringComparison.Ordinal);

        Assert.DoesNotContain("DEFAULT clock_timestamp", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DEFAULT now", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"ReversalAttempts\" integer NOT NULL DEFAULT 0", sql, StringComparison.Ordinal);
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
        var source = Normalize(File.ReadAllText(FindFile("Migrations", "20261213180000_AddPaymentAttempts.cs")));
        var start = source.IndexOf($"protected override void {method}(", StringComparison.Ordinal);
        var open = source.IndexOf("\"\"\"", start, StringComparison.Ordinal) + 3;
        var close = source.IndexOf("\"\"\"", open, StringComparison.Ordinal);
        return source[open..close];
    }

    // One line per statement block: no comments, single spaces.
    private static string Flatten(string sql) =>
        Regex.Replace(Code(sql), @"\s+", " ").Trim();

    private static string Script() => Normalize(File.ReadAllText(FindScript("ApplyPaymentAttempts.sql")));

    // The script without -- comments, so the header's description of what it leaves alone is not counted.
    private static string Code(string sql) => Regex.Replace(sql, "--[^\n]*", string.Empty);

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal);
             index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string FindScript(string fileName) => FindFile("Scripts", fileName);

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

        throw new FileNotFoundException($"{fileName} was not found.");
    }
}
