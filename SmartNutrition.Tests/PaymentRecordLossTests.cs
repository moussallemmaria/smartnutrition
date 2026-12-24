using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-069 approved option (b): simulator record loss kept in RecordLostAt, never in StatusReason.
/// Offline only: no test here opens a database connection.
/// </summary>
public class PaymentRecordLossTests
{
    private const string MigrationId = "20261213200000_AddPaymentRecordLost";
    private const string RecordLostCheck = "\"RecordLostAt\" IS NULL OR \"Status\" IN ('RefundPending', 'Reversed')";
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    private static readonly string[] NewRules =
    [
        "payment_status_reason_is_immutable",
        "payment_record_lost_is_immutable",
        "payment_record_lost_requires_refund_pending",
        "payment_reversal_requires_confirmation",
        "payment_status_reason_not_allowed",
    ];

    // ---------- Migration, model and companion script ----------

    [Fact]
    public void Migration_follows_fr069_is_last_and_the_target_stays_pinned()
    {
        using var context = OfflineContext();
        var migrations = context.Database.GetMigrations().ToList();

        // FR-069's last migration; FR-070, FR-073, FR-075, FR-076, FR-077 (three), FR-082 and FR-083 follow it.
        Assert.Equal("20261223184551_AddSubscriptionManagement", migrations[^1]); // FR-083
        Assert.Equal("20261222131339_AddMealPlanExpiry", migrations[^2]); // FR-082
        Assert.Equal("20261220204530_AddCatalogRetirement", migrations[^3]); // FR-077 Part 9A
        Assert.Equal("20261220160348_AddUserAccountSuspension", migrations[^4]); // FR-077 Part 5
        Assert.Equal("20261220144501_AddAdminAuditLog", migrations[^5]); // FR-077
        Assert.Equal("20261216180351_AddDietitianApplications", migrations[^6]); // FR-076
        Assert.Equal(MigrationId, migrations[^10]);
        Assert.Equal("20261213180000_AddPaymentAttempts", migrations[^11]);
        Assert.Equal("20261214120000_AddPaymentConfirmationEmails", migrations[^9]);
        Assert.Equal("20261215122420_AddAppointmentClinicOwnership", migrations[^8]);
        Assert.Equal("20261216101325_AddPlatformClinicFees", migrations[^7]);
        Assert.Equal("20261114105432_AddMealCatalogSeed", DatabaseMigrationRunner.TargetMigration);
    }

    [Fact]
    public void Model_has_a_nullable_record_lost_time_and_its_check()
    {
        using var context = OfflineContext();
        var payment = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Payment))!;
        var column = payment.FindProperty(nameof(Payment.RecordLostAt))!;

        Assert.True(column.IsNullable);
        Assert.Equal("timestamp with time zone", column.GetColumnType());
        Assert.Null(column.GetDefaultValue());
        Assert.Equal(
            RecordLostCheck,
            payment.GetCheckConstraints().Single(check => check.Name == "CK_Payments_RecordLostAt").Sql);
        // StatusReason keeps its own list; ProviderRecordLost stays valid for a lost Pending attempt.
        Assert.Contains("'ProviderRecordLost'", payment.GetCheckConstraints().Single(check => check.Name == "CK_Payments_StatusReason").Sql);
    }

    [Fact]
    public void Migration_up_schema_statements_are_identical_to_the_companion_script()
    {
        var script = Flatten(Script());
        var blocks = Regex.Split(MigrationSql("Up"), @"\n\s*\n").Select(Flatten).Where(block => block.Length > 0).ToList();

        Assert.Equal(2, blocks.Count);
        foreach (var block in blocks)
        {
            Assert.Contains(block, script, StringComparison.Ordinal);
        }

        Assert.Contains("ADD COLUMN IF NOT EXISTS \"RecordLostAt\" timestamp with time zone NULL;", blocks[0], StringComparison.Ordinal);
        Assert.DoesNotContain("DEFAULT", blocks[0], StringComparison.Ordinal);
        Assert.Contains($"CHECK ({RecordLostCheck})", blocks[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Migration_down_refuses_before_dropping_anything()
    {
        var down = MigrationSql("Down");
        var guard = down.IndexOf("DO $rollback_guard$", StringComparison.Ordinal);

        Assert.True(guard >= 0 && guard < down.IndexOf("DROP ", StringComparison.Ordinal), "the guard runs before any drop");
        Assert.Contains("function_source LIKE '%RecordLostAt%'", down, StringComparison.Ordinal);
        Assert.Contains("protect_payment_write still has the record-loss rules", down, StringComparison.Ordinal);
        Assert.Contains("payments have RecordLostAt", down, StringComparison.Ordinal);
        Assert.Contains("DROP COLUMN IF EXISTS \"RecordLostAt\"", down, StringComparison.Ordinal);
        Assert.DoesNotContain("StatusReason", down, StringComparison.Ordinal);

        // The marker is absent from the FR-069 function the guard asks to restore.
        Assert.DoesNotContain("RecordLostAt", FunctionOf(Fr069Script()), StringComparison.Ordinal);
    }

    [Fact]
    public void Companion_script_is_one_safe_transaction_that_checks_first_and_touches_nothing_else()
    {
        var sql = Script();
        var code = Code(sql);

        Assert.Equal(1, Count(code, "BEGIN;"));
        Assert.Equal(1, Count(code, "COMMIT;"));
        Assert.True(code.IndexOf("$precheck$", StringComparison.Ordinal) < code.IndexOf("ALTER TABLE", StringComparison.Ordinal));
        Assert.DoesNotContain("punnhqbwgvprdjrvtwpf", sql, StringComparison.Ordinal);
        foreach (var forbidden in new[]
                 {
                     "TRUNCATE", "DROP TABLE", "DROP INDEX", "CREATE INDEX", "GRANT", "REVOKE", "POLICY", "ROW LEVEL SECURITY",
                     "__EFMigrationsHistory", "protect_appointment_status", "CREATE TRIGGER", "DROP TRIGGER",
                     "UPDATE public.", "DELETE FROM", "INSERT INTO", "PaymentCallbackEvents\" (",
                 })
        {
            Assert.DoesNotContain(forbidden, code, StringComparison.Ordinal);
        }

        // Stops if FR-068 or FR-069 is missing, or a RefundPending payment already has ProviderRecordLost.
        Assert.Contains("apply Scripts/ApplyAppointmentHoldTimestamp.sql first", sql, StringComparison.Ordinal);
        Assert.Contains("apply Scripts/ApplyPaymentAttempts.sql first", sql, StringComparison.Ordinal);
        Assert.Contains("\"Status\" = 'RefundPending' AND \"StatusReason\" = 'ProviderRecordLost'", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Companion_script_fingerprints_all_19_existing_payment_columns_before_and_after()
    {
        var lists = Regex.Matches(Script(), @"concat_ws\('\|', ""PaymentID"",(?<columns>.*?)\)", RegexOptions.Singleline);

        Assert.Equal(2, lists.Count);
        foreach (Match list in lists)
        {
            var columns = Regex.Matches("\"PaymentID\"," + list.Groups["columns"].Value, "\"(?<name>[A-Za-z]+)\"")
                .Select(match => match.Groups["name"].Value);
            Assert.Equal(
                [
                    "PaymentID", "UserID", "AppointmentID", "SubscriptionID", "ClinicID", "Amount", "Currency", "Method",
                    "Purpose", "Provider", "ProviderReference", "Status", "CreatedAt",
                    "StatusReason", "AttemptExpiresAt", "VerifiedAt", "UpdatedAt", "ReversalReference", "ReversalAttempts",
                ],
                columns);
        }
    }

    [Fact]
    public void Companion_function_is_the_fr069_function_word_for_word_plus_the_record_loss_rules()
    {
        var fr069 = FunctionOf(Fr069Script());
        var function = FunctionOf(Script());
        const string Ending = "\n    RETURN NEW;\nEND;\n$function$;";

        Assert.EndsWith(Ending, fr069, StringComparison.Ordinal);
        Assert.StartsWith(fr069[..^Ending.Length] + "\n", function, StringComparison.Ordinal);
        Assert.EndsWith(Ending, function, StringComparison.Ordinal);

        var added = function[(fr069.Length - Ending.Length)..];
        foreach (var rule in NewRules)
        {
            Assert.Contains($"RAISE EXCEPTION '{rule}'", added, StringComparison.Ordinal);
        }

        Assert.Equal(
            NewRules.OrderBy(rule => rule),
            Regex.Matches(added, "RAISE EXCEPTION '([a-z_]+)'").Select(match => match.Groups[1].Value).Distinct().OrderBy(rule => rule));
    }

    [Fact]
    public void Companion_rules_keep_the_original_reason_and_never_claim_a_reversal()
    {
        var function = FunctionOf(Script());

        Assert.Contains(
            "IF OLD.\"StatusReason\" IS NOT NULL\n"
            + "           AND NEW.\"StatusReason\" IS DISTINCT FROM OLD.\"StatusReason\" THEN\n"
            + "            RAISE EXCEPTION 'payment_status_reason_is_immutable';",
            function,
            StringComparison.Ordinal);
        Assert.Contains(
            "IF OLD.\"RecordLostAt\" IS NOT NULL\n"
            + "           AND NEW.\"RecordLostAt\" IS DISTINCT FROM OLD.\"RecordLostAt\" THEN\n"
            + "            RAISE EXCEPTION 'payment_record_lost_is_immutable';",
            function,
            StringComparison.Ordinal);
        Assert.Contains(
            "AND NOT (OLD.\"Status\" = 'RefundPending' AND NEW.\"Status\" = 'RefundPending') THEN\n"
            + "            RAISE EXCEPTION 'payment_record_lost_requires_refund_pending';",
            function,
            StringComparison.Ordinal);
        Assert.Contains(
            "AND NEW.\"Status\" = 'Reversed'\n"
            + "           AND NEW.\"ReversalReference\" IS NULL THEN\n"
            + "            RAISE EXCEPTION 'payment_reversal_requires_confirmation';",
            function,
            StringComparison.Ordinal);
        Assert.Contains(
            "AND NEW.\"Status\" = 'RefundPending'\n"
            + "       AND NEW.\"StatusReason\" = 'ProviderRecordLost' THEN\n"
            + "        RAISE EXCEPTION 'payment_status_reason_not_allowed';",
            function,
            StringComparison.Ordinal);
    }

    // ---------- Code rule used by Phase 3 ----------

    [Theory]
    [InlineData("LateAfterHold")]
    [InlineData("Duplicate")]
    [InlineData("AppointmentCancelled")]
    public async Task Lost_simulator_record_is_marked_without_touching_status_reason_or_reversal(string reason)
    {
        var (before, after) = (Simulator(), Simulator());
        var reference = await PaidReferenceAsync(before);
        var payment = RefundPending(reason, reference);

        var result = await after.ReverseAsync(new ProviderReversalRequest(reference, 27.50m, "USD"), default);
        Assert.Equal(ProviderReversalOutcome.RecordLost, result.Outcome);

        Assert.True(PaymentRecordLoss.TryMark(payment, after, result, Now));
        Assert.Equal(Now, payment.RecordLostAt);
        Assert.Equal(Now, payment.UpdatedAt);
        Assert.Equal(1, payment.ReversalAttempts);
        Assert.Equal("RefundPending", payment.Status);
        Assert.Equal(reason, payment.StatusReason);
        Assert.Null(payment.ReversalReference);
        Assert.Equal(reference, payment.ProviderReference);

        // Kept for manual reconciliation: automatic retries skip it, and marking again changes nothing.
        Assert.False(PaymentRecordLoss.IsAwaitingAutomaticReversal(payment));
        Assert.False(PaymentRecordLoss.TryMark(payment, after, result, Now.AddMinutes(1)));
        Assert.Equal(Now, payment.RecordLostAt);
        Assert.Equal(1, payment.ReversalAttempts);
    }

    [Fact]
    public async Task Only_a_simulator_record_loss_on_a_refund_pending_deposit_is_marked()
    {
        var simulator = Simulator();
        var lost = new ProviderReversalResult(ProviderReversalOutcome.RecordLost, null, null, "record_lost");
        var reference = await PaidReferenceAsync(simulator);

        // Another outcome: a failed reversal is retried, not marked.
        foreach (var outcome in new[] { ProviderReversalOutcome.Failed, ProviderReversalOutcome.NotSupported, ProviderReversalOutcome.Reversed })
        {
            var other = RefundPending("LateAfterHold", reference);
            Assert.False(PaymentRecordLoss.TryMark(other, simulator, lost with { Outcome = outcome }, Now));
            Assert.Null(other.RecordLostAt);
            Assert.True(PaymentRecordLoss.IsAwaitingAutomaticReversal(other));
        }

        // A real provider's missing record can be temporary: never marked as permanently lost.
        var real = RefundPending("LateAfterHold", reference);
        real.Provider = "FutureReal";
        Assert.False(PaymentRecordLoss.TryMark(real, new NotTestProvider("FutureReal"), lost, Now));
        Assert.Null(real.RecordLostAt);

        // The provider must be the payment's own provider.
        var otherProvider = RefundPending("Duplicate", reference);
        otherProvider.Provider = "IsolatedTest";
        Assert.False(PaymentRecordLoss.TryMark(otherProvider, simulator, lost, Now));

        // Only RefundPending appointment deposits.
        foreach (var status in new[] { "Pending", "Succeeded", "Failed", "Refunded", "Reversed" })
        {
            var payment = RefundPending("LateAfterHold", reference);
            payment.Status = status;
            Assert.False(PaymentRecordLoss.TryMark(payment, simulator, lost, Now));
            Assert.Null(payment.RecordLostAt);
        }

        var subscription = RefundPending("LateAfterHold", reference);
        subscription.Purpose = "Subscription";
        Assert.False(PaymentRecordLoss.TryMark(subscription, simulator, lost, Now));
    }

    [Fact]
    public void Retry_filter_selects_only_refund_pending_deposits_without_a_recorded_loss()
    {
        var waiting = RefundPending("LateAfterHold", "a");
        var lost = RefundPending("Duplicate", "b");
        lost.RecordLostAt = Now;
        var reversed = RefundPending("LateAfterHold", "c");
        reversed.Status = "Reversed";
        var pending = RefundPending(null, "d");
        pending.Status = "Pending";

        var selected = new[] { waiting, lost, reversed, pending }.AsQueryable().Where(PaymentRecordLoss.AwaitingAutomaticReversal).ToList();

        Assert.Equal([waiting], selected);
    }

    [Fact]
    public void Retry_filter_translates_to_sql_without_users_or_user_id()
    {
        using var context = OfflineContext();
        var sql = context.Payments.Where(PaymentRecordLoss.AwaitingAutomaticReversal).ToQueryString();

        Assert.Contains("\"RecordLostAt\" IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("'RefundPending'", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("Users", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("\"UserID\" =", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("JOIN", sql, StringComparison.Ordinal);
    }

    // ---------- Helpers ----------

    private static Payment RefundPending(string? reason, string reference) => new()
    {
        PaymentID = Guid.NewGuid(),
        AppointmentID = Guid.NewGuid(),
        Amount = 27.50m,
        Currency = "USD",
        Method = "Card",
        Purpose = "AppointmentDeposit",
        Provider = PaymentProviderNames.Simulated,
        ProviderReference = reference,
        Status = "RefundPending",
        StatusReason = reason,
        CreatedAt = Now.AddHours(-1),
    };

    private static async Task<string> PaidReferenceAsync(SimulatedPaymentProvider provider)
    {
        var checkout = await provider.CreateCheckoutAsync(
            new ProviderCheckoutRequest(Guid.NewGuid(), 27.50m, "USD", "Card", DateTimeOffset.UtcNow.AddMinutes(30)), default);
        var token = checkout.CheckoutPath[(checkout.CheckoutPath.IndexOf("#token=", StringComparison.Ordinal) + 7)..];
        Assert.True(provider.Submit(checkout.ProviderReference, token, SimulatedCheckoutAction.Pay).Accepted);
        return checkout.ProviderReference;
    }

    private static SimulatedPaymentProvider Simulator() => new(
        new StaticMonitor(),
        TimeProvider.System,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:SupabaseJwt:Issuer"] = "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1",
            ["Authentication:SupabaseJwt:Signing:JwksUri"] = "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/.well-known/jwks.json",
            ["ConnectionStrings:DefaultConnection"] =
                "Host=db.oyfkgluxjnflnppkijyb.supabase.co;Username=postgres.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require",
            ["ConnectionStrings:UserConnection"] =
                "Host=aws-0-example.pooler.supabase.com;Username=smartnutrition_api.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require",
            ["ConnectionStrings:TrustedConnection"] =
                "Host=aws-0-example.pooler.supabase.com;Username=smartnutrition_trusted.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require",
        }).Build(),
        new IsolatedHost());

    private static string FunctionOf(string script)
    {
        var start = script.IndexOf("CREATE OR REPLACE FUNCTION public.protect_payment_write()", StringComparison.Ordinal);
        var end = script.IndexOf("$function$;", start, StringComparison.Ordinal) + "$function$;".Length;
        return script[start..end];
    }

    private static string MigrationSql(string method)
    {
        var source = Normalize(File.ReadAllText(FindFile("Migrations", MigrationId + ".cs")));
        var start = source.IndexOf($"protected override void {method}(", StringComparison.Ordinal);
        var open = source.IndexOf("\"\"\"", start, StringComparison.Ordinal) + 3;
        return source[open..source.IndexOf("\"\"\"", open, StringComparison.Ordinal)];
    }

    private static string Script() => Normalize(File.ReadAllText(FindFile("Scripts", "ApplyPaymentRecordLost.sql")));

    private static string Fr069Script() => Normalize(File.ReadAllText(FindFile("Scripts", "ApplyPaymentAttempts.sql")));

    private static string Flatten(string sql) => Regex.Replace(Code(sql), @"\s+", " ").Trim();

    private static string Code(string sql) => Regex.Replace(sql, "--[^\n]*", string.Empty);

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static int Count(string text, string value) =>
        Regex.Matches(text, Regex.Escape(value)).Count;

    private static string FindFile(string folder, string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, folder, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException($"{folder}/{fileName} not found above the test output folder.");
    }

    private static ApplicationDbContext OfflineContext() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(
                "Host=127.0.0.1;Port=1;Database=ef_design_time_offline;Username=ef;Password=offline",
                npgsql => npgsql.SetPostgresVersion(14, 0))
            .Options);

    private sealed class StaticMonitor : IOptionsMonitor<PaymentOptions>
    {
        public PaymentOptions CurrentValue { get; } = new();

        public PaymentOptions Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<PaymentOptions, string?> listener) => null;
    }

    private sealed class IsolatedHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Fr060Isolated";
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    /// <summary>Stands in for a future real provider (Phase B); exists only in the test assembly.</summary>
    private sealed class NotTestProvider(string name) : IPaymentProvider
    {
        public string Name => name;
        public bool IsTest => false;
        public IReadOnlyList<string> SupportedMethods => [];
        public Task<ProviderCheckout> CreateCheckoutAsync(ProviderCheckoutRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ProviderPaymentStatus> GetStatusAsync(string providerReference, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ProviderCallbackReadResult ReadCallback(ProviderCallbackEnvelope envelope) => throw new NotSupportedException();
        public Task<string?> GetCheckoutPathAsync(string providerReference, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> CancelCheckoutAsync(string providerReference, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ProviderReversalResult> ReverseAsync(ProviderReversalRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
