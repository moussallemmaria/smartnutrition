using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SmartNutrition.Data;
using SmartNutrition.Migrations;
using Xunit;

namespace SmartNutrition.Tests;

// FR-083 (proposed): the model, the unapplied migration and the snapshot agree; the target stays pinned.
// Offline context: port 1, never opened.
public class SubscriptionManagementSchemaTests
{
    [Fact]
    public void Migration_follows_meal_plan_expiry_the_snapshot_matches_and_the_target_stays_pinned()
    {
        using var context = OfflineContext();
        var migrations = context.Database.GetMigrations().ToList();

        Assert.Equal("20261223184551_AddSubscriptionManagement", migrations[^1]);
        Assert.Equal("20261222131339_AddMealPlanExpiry", migrations[^2]);
        Assert.Equal("20261114105432_AddMealCatalogSeed", DatabaseMigrationRunner.TargetMigration);
        Assert.False(context.Database.HasPendingModelChanges(), "the model snapshot must match the model");
    }

    [Fact]
    public void Model_has_pending_status_user_cancellation_and_per_period_provenance()
    {
        using var context = OfflineContext();
        var model = context.GetService<IDesignTimeModel>().Model;
        var subscription = model.FindEntityType(typeof(Subscription))!;
        Assert.Contains("'Pending'", subscription.GetCheckConstraints().Single(check => check.Name == "CK_Subscriptions_Status").Sql, StringComparison.Ordinal);
        Assert.True(subscription.FindProperty(nameof(Subscription.UserCancelledAt))!.IsNullable);
        var adminCancelled = subscription.FindProperty(nameof(Subscription.AdminCancelledAt))!;
        Assert.True(adminCancelled.IsNullable);
        Assert.Equal("timestamp with time zone", adminCancelled.GetColumnType());

        var period = model.FindEntityType(typeof(SubscriptionPeriod))!;
        Assert.Equal("SubscriptionPeriods", period.GetTableName());
        var provenance = period.GetCheckConstraints().Single(check => check.Name == "CK_SubscriptionPeriods_Provenance").Sql;
        Assert.Contains("\"Source\" = 'Paid' AND \"PaymentID\" IS NOT NULL", provenance, StringComparison.Ordinal);
        Assert.Contains("\"Source\" = 'Granted' AND \"PaymentID\" IS NULL AND \"Reason\" IS NOT NULL", provenance, StringComparison.Ordinal);
        Assert.Contains(period.GetIndexes(), index => index.IsUnique && index.Properties.Single().Name == nameof(SubscriptionPeriod.PaymentID));
    }

    [Fact]
    public void Migration_and_snapshot_add_the_nullable_admin_cancellation_column()
    {
        var migration = Source("Migrations", "20261223184551_AddSubscriptionManagement.cs");
        Assert.Contains("name: \"AdminCancelledAt\",\n                schema: \"public\",\n                table: \"Subscriptions\",\n                type: \"timestamp with time zone\",\n                nullable: true);", migration, StringComparison.Ordinal);
        Assert.Contains("migrationBuilder.DropColumn(\n                name: \"AdminCancelledAt\"", migration, StringComparison.Ordinal);
        foreach (var file in new[] { "ApplicationDbContextModelSnapshot.cs", "20261223184551_AddSubscriptionManagement.Designer.cs" })
        {
            Assert.Contains("b.Property<DateTime?>(\"AdminCancelledAt\")\n                        .HasColumnType(\"timestamp with time zone\");", Source("Migrations", file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Proposed_sql_adds_the_column_and_guards_it_without_weakening_other_rules()
    {
        var sql = Source("Scripts", "ProposedFr083SubscriptionManagement.sql");
        Assert.Contains("ALTER TABLE public.\"Subscriptions\" ADD COLUMN \"AdminCancelledAt\" timestamp with time zone NULL;", sql, StringComparison.Ordinal);
        var function = sql[sql.IndexOf("CREATE OR REPLACE FUNCTION public.protect_subscription_write()", StringComparison.Ordinal)..];
        function = function[..function.IndexOf("END $$;", StringComparison.Ordinal)];
        // The trusted-backend check still comes first, and the earlier rules are kept.
        Assert.True(function.IndexOf("RAISE EXCEPTION 'subscription_writes_require_trusted_backend'", StringComparison.Ordinal)
            < function.IndexOf("AdminCancelledAt", StringComparison.Ordinal));
        Assert.Contains("RAISE EXCEPTION 'subscription_activation_requires_verified_payment'", function, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'subscription_insert_status_not_allowed'", function, StringComparison.Ordinal);
        // Never set on insert; set only together with Active -> Cancelled; immutable once set.
        Assert.Contains("IF TG_OP = 'INSERT' AND NEW.\"AdminCancelledAt\" IS NOT NULL THEN\n        RAISE EXCEPTION 'subscription_admin_cancellation_not_allowed_on_insert';", function, StringComparison.Ordinal);
        Assert.Contains("IF TG_OP = 'UPDATE' AND OLD.\"AdminCancelledAt\" IS NOT NULL\n       AND NEW.\"AdminCancelledAt\" IS DISTINCT FROM OLD.\"AdminCancelledAt\" THEN\n        RAISE EXCEPTION 'subscription_admin_cancellation_is_immutable';", function, StringComparison.Ordinal);
        Assert.Contains("AND NOT (OLD.\"Status\" = 'Active' AND NEW.\"Status\" = 'Cancelled') THEN\n        RAISE EXCEPTION 'subscription_admin_cancellation_requires_cancel';", function, StringComparison.Ordinal);
        Assert.Contains("CREATE TRIGGER subscriptions_protect_write BEFORE INSERT OR UPDATE OR DELETE ON public.\"Subscriptions\"", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TRIGGER payments_protect_subscription BEFORE INSERT OR UPDATE OR DELETE ON public.\"Payments\"", sql, StringComparison.Ordinal);
        Assert.Equal(1, sql.Split("COMMIT;").Length - 1);
    }

    [Fact]
    public void Model_migration_and_snapshot_have_the_one_pending_subscription_checkout_index()
    {
        using var context = OfflineContext();
        var payment = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Payment))!;
        var index = payment.GetIndexes().Single(item => item.Name == "UX_Payments_OnePendingSubscriptionAttempt");
        Assert.True(index.IsUnique);
        Assert.Equal(nameof(Payment.UserID), index.Properties.Single().Name);
        Assert.Equal("\"Purpose\" = 'Subscription' AND \"Status\" = 'Pending'", index.GetFilter());

        var migration = Source("Migrations", "20261223184551_AddSubscriptionManagement.cs");
        Assert.Contains("name: \"UX_Payments_OnePendingSubscriptionAttempt\",\n                schema: \"public\",\n                table: \"Payments\",\n                column: \"UserID\",\n                unique: true,", migration, StringComparison.Ordinal);
        Assert.Contains("migrationBuilder.DropIndex(\n                name: \"UX_Payments_OnePendingSubscriptionAttempt\"", migration, StringComparison.Ordinal);
        foreach (var file in new[] { "ApplicationDbContextModelSnapshot.cs", "20261223184551_AddSubscriptionManagement.Designer.cs" })
        {
            Assert.Contains("b.HasIndex(new[] { \"UserID\" }, \"UX_Payments_OnePendingSubscriptionAttempt\")", Source("Migrations", file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Proposed_sql_checks_prerequisites_first_and_names_keys_like_the_ef_model()
    {
        var sql = Source("Scripts", "ProposedFr083SubscriptionManagement.sql");
        var pre = sql.IndexOf("DO $pre$", StringComparison.Ordinal);
        Assert.True(pre > sql.IndexOf("BEGIN;", StringComparison.Ordinal));
        Assert.True(pre < sql.IndexOf("ALTER TABLE", StringComparison.Ordinal), "prerequisites run before any change");
        foreach (var check in new[] { "public.is_trusted_backend()", "public.is_admin()", "public.protect_payment_write()", "rolbypassrls", "CK_Subscriptions_Status", "SubscriptionPeriods already exists", "a FR-083 trigger already exists" })
        {
            Assert.Contains(check, sql[pre..sql.IndexOf("$pre$;", StringComparison.Ordinal)], StringComparison.Ordinal);
        }

        using var context = OfflineContext();
        var period = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(SubscriptionPeriod))!;
        Assert.Contains($"CONSTRAINT \"{period.FindPrimaryKey()!.GetName()}\" PRIMARY KEY (\"SubscriptionPeriodID\")", sql, StringComparison.Ordinal);
        foreach (var foreignKey in period.GetForeignKeys())
        {
            Assert.Contains($"CONSTRAINT \"{foreignKey.GetConstraintName()}\" FOREIGN KEY (\"{foreignKey.Properties.Single().Name}\")", sql, StringComparison.Ordinal);
            Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior);
        }

        Assert.Equal(3, period.GetForeignKeys().Count());
        Assert.Equal(3, CountOf(string.Join('\n', sql.Split('\n').Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal))), "ON DELETE RESTRICT"));
        Assert.DoesNotContain("uuid PRIMARY KEY", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Proposed_sql_lets_only_platform_admins_read_periods_directly()
    {
        var sql = Source("Scripts", "ProposedFr083SubscriptionManagement.sql");
        Assert.Contains("CREATE POLICY subscription_periods_admin_read ON public.\"SubscriptionPeriods\" FOR SELECT TO authenticated\n    USING (public.is_admin());", sql, StringComparison.Ordinal);
        Assert.Equal(1, CountOf(sql, "CREATE POLICY"));
        var policies = sql[sql.IndexOf("ENABLE ROW LEVEL SECURITY", StringComparison.Ordinal)..sql.IndexOf("-- 4.", StringComparison.Ordinal)];
        Assert.DoesNotContain("auth.uid()", policies, StringComparison.Ordinal);
        Assert.Contains("REVOKE INSERT, UPDATE, DELETE, TRUNCATE ON TABLE public.\"SubscriptionPeriods\" FROM authenticated;", sql, StringComparison.Ordinal);
        // is_admin() is the stored Admin role only (clinic administrators and dietitians are not platform admins).
        var rls = Source("Scripts", "ProposedSupabaseAuthRlsAndStorage.sql");
        var isAdmin = rls[rls.IndexOf("CREATE OR REPLACE FUNCTION public.is_admin()", StringComparison.Ordinal)..];
        Assert.Contains("AND \"Role\" = 'Admin'", isAdmin[..isAdmin.IndexOf("$$;", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact]
    public void Proposed_sql_requires_a_period_for_new_activations_only_and_defers_the_check()
    {
        var sql = Source("Scripts", "ProposedFr083SubscriptionManagement.sql");
        Assert.Contains("CREATE CONSTRAINT TRIGGER subscriptions_require_period AFTER INSERT OR UPDATE ON public.\"Subscriptions\"\n    DEFERRABLE INITIALLY DEFERRED\n    FOR EACH ROW EXECUTE FUNCTION public.require_subscription_period();", sql, StringComparison.Ordinal);
        var function = sql[sql.IndexOf("CREATE OR REPLACE FUNCTION public.require_subscription_period()", StringComparison.Ordinal)..];
        function = function[..function.IndexOf("END $$;", StringComparison.Ordinal)];
        // Only a row that becomes Active now (insert, or a move to Active) is checked: existing rows stay valid.
        Assert.Contains("IF NEW.\"Status\" = 'Active'\n       AND (TG_OP = 'INSERT' OR OLD.\"Status\" IS DISTINCT FROM 'Active')", function, StringComparison.Ordinal);
        Assert.Contains("NOT EXISTS (SELECT 1 FROM public.\"SubscriptionPeriods\" p WHERE p.\"SubscriptionID\" = NEW.\"SubscriptionID\")", function, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'active_subscription_requires_period'", function, StringComparison.Ordinal);
        Assert.DoesNotContain("or a Granted period;", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("already describes these objects", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Proposed_payment_trigger_limits_anonymisation_and_reversal_references_to_resolved_states()
    {
        var sql = Source("Scripts", "ProposedFr083SubscriptionManagement.sql");
        Assert.Contains("IF NEW.\"Status\" IN ('Pending', 'RefundPending')\n       AND ((OLD.\"UserID\" IS NOT NULL AND NEW.\"UserID\" IS NULL)\n            OR (OLD.\"ProviderReference\" IS NOT NULL AND NEW.\"ProviderReference\" IS NULL)) THEN\n        RAISE EXCEPTION 'payment_reference_required_until_resolved';", sql, StringComparison.Ordinal);
        Assert.Contains("IF OLD.\"ReversalReference\" IS NULL AND NEW.\"ReversalReference\" IS NOT NULL\n       AND NOT (OLD.\"Status\" = 'RefundPending' AND NEW.\"Status\" = 'Reversed') THEN\n        RAISE EXCEPTION 'payment_reversal_reference_requires_reversal';", sql, StringComparison.Ordinal);
        Assert.Contains("OR NEW.\"AttemptExpiresAt\" IS NULL OR NEW.\"ReversalReference\" IS NOT NULL THEN", sql, StringComparison.Ordinal);
        // Deposit and fee rows still return before any subscription rule.
        var function = sql[sql.IndexOf("CREATE OR REPLACE FUNCTION public.protect_subscription_payment()", StringComparison.Ordinal)..];
        Assert.True(function.IndexOf("RETURN COALESCE(NEW, OLD);", StringComparison.Ordinal) < function.IndexOf("RAISE EXCEPTION", StringComparison.Ordinal));
        Assert.True(sql.IndexOf("DO $post$", StringComparison.Ordinal) < sql.LastIndexOf("COMMIT;", StringComparison.Ordinal));
    }

    [Fact]
    public void Rollback_removes_only_fr083_objects_and_refuses_while_fr083_data_exists()
    {
        var sql = Source("Scripts", "RollbackProposedFr083SubscriptionManagement.sql");
        Assert.Equal(1, CountOf(sql, "BEGIN;"));
        Assert.Equal(1, CountOf(sql, "COMMIT;"));
        var pre = sql[sql.IndexOf("DO $pre$", StringComparison.Ordinal)..sql.IndexOf("$pre$;", StringComparison.Ordinal)];
        Assert.True(sql.IndexOf("DO $pre$", StringComparison.Ordinal) < sql.IndexOf("DROP ", StringComparison.Ordinal));
        Assert.Contains("EXISTS (SELECT 1 FROM public.\"SubscriptionPeriods\")", pre, StringComparison.Ordinal);
        Assert.Contains("WHERE \"Status\" = 'Pending'", pre, StringComparison.Ordinal);
        Assert.Contains("\"UserCancelledAt\" IS NOT NULL", pre, StringComparison.Ordinal);
        Assert.Contains("\"AdminCancelledAt\" IS NOT NULL", pre, StringComparison.Ordinal);
        // Never deletes or changes a row, and never touches pre-existing objects.
        var statements = string.Join('\n', sql.Split('\n').Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)));
        Assert.DoesNotContain("DELETE FROM", statements, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UPDATE public.", statements, StringComparison.Ordinal);
        Assert.DoesNotContain("TRUNCATE", statements, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("protect_payment_write", statements, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP POLICY", statements, StringComparison.Ordinal);
        Assert.DoesNotContain("CASCADE", statements, StringComparison.OrdinalIgnoreCase);
        foreach (var dropped in new[]
                 {
                     "DROP INDEX IF EXISTS public.\"UX_Payments_OnePendingSubscriptionAttempt\";",
                     "DROP TRIGGER IF EXISTS payments_protect_subscription ON public.\"Payments\";",
                     "DROP TRIGGER IF EXISTS subscriptions_require_period ON public.\"Subscriptions\";",
                     "DROP TRIGGER IF EXISTS subscriptions_protect_write ON public.\"Subscriptions\";",
                     "DROP TABLE IF EXISTS public.\"SubscriptionPeriods\";",
                     "ALTER TABLE public.\"Subscriptions\" DROP COLUMN IF EXISTS \"AdminCancelledAt\";",
                     "ALTER TABLE public.\"Subscriptions\" DROP COLUMN IF EXISTS \"UserCancelledAt\";",
                     "CHECK (\"Status\" IN ('Active', 'Expired', 'Cancelled'));"
                 })
        {
            Assert.Contains(dropped, statements, StringComparison.Ordinal);
        }
    }

    private static int CountOf(string text, string value) => text.Split(value).Length - 1;

    private static string Source(string folder, string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SmartNutrition.csproj")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine(directory!.FullName, folder, file)).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static ApplicationDbContext OfflineContext() => new(
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(
                "Host=127.0.0.1;Port=1;Database=ef_design_time_offline;Username=ef;Password=offline",
                npgsql => npgsql.SetPostgresVersion(14, 0))
            .Options);
}
