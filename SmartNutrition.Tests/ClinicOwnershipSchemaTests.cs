using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-073 schema artifacts: the EF model and migration, the companion apply script, the rollback script and the
/// proposed base script. These tests read files only; nothing is applied and no database is contacted. The trigger
/// behaviour itself is verified separately, after approval, in a rolled-back database session.
/// </summary>
public sealed class ClinicOwnershipSchemaTests
{
    private const string MigrationId = "20261215122420_AddAppointmentClinicOwnership";
    private const string AttributionCheck = "\"ClinicAttribution\" IN ('Booking', 'Independent', 'Unresolved')";
    private const string AttributionClinicCheck =
        "(\"ClinicAttribution\" = 'Booking' AND \"ClinicID\" IS NOT NULL) OR (\"ClinicAttribution\" IN ('Independent', 'Unresolved') AND \"ClinicID\" IS NULL)";

    private static readonly string[] ClientRoles = ["anon", "authenticated", "service_role", "smartnutrition_api", "smartnutrition_trusted"];

    private static readonly string[] Fr073Functions =
    [
        "session_actor_user_id", "assign_appointment_clinic", "protect_dietitian_clinic",
        "record_dietitian_clinic_change", "record_availability_change", "protect_audit_history",
    ];

    // ---------- EF model and migration ----------

    [Fact]
    public void Migration_is_last_the_snapshot_matches_the_model_and_the_target_stays_pinned()
    {
        using var context = OfflineContext();
        var migrations = context.Database.GetMigrations().ToList();

        // FR-075 added the next migration after this one.
        Assert.Equal("20261223184551_AddSubscriptionManagement", migrations[^1]); // FR-083 (proposed, not applied)
        Assert.Equal("20261222131339_AddMealPlanExpiry", migrations[^2]); // FR-082
        Assert.Equal("20261220204530_AddCatalogRetirement", migrations[^3]); // FR-077 Part 9A
        Assert.Equal("20261220160348_AddUserAccountSuspension", migrations[^4]); // FR-077 Part 5
        Assert.Equal("20261220144501_AddAdminAuditLog", migrations[^5]); // FR-077
        Assert.Equal("20261216180351_AddDietitianApplications", migrations[^6]); // FR-076
        Assert.Equal("20261216101325_AddPlatformClinicFees", migrations[^7]);
        Assert.Equal(MigrationId, migrations[^8]);
        Assert.Equal("20261214120000_AddPaymentConfirmationEmails", migrations[^9]);
        Assert.Equal("20261114105432_AddMealCatalogSeed", DatabaseMigrationRunner.TargetMigration);
        Assert.False(context.Database.HasPendingModelChanges(), "the model snapshot must match the model");
    }

    [Fact]
    public void Model_has_nullable_ownership_with_constant_default_and_consistency_checks()
    {
        using var context = OfflineContext();
        var appointment = Entity<Appointment>(context);

        var clinic = appointment.FindProperty(nameof(Appointment.ClinicID))!;
        var attribution = appointment.FindProperty(nameof(Appointment.ClinicAttribution))!;
        Assert.True(clinic.IsNullable);
        Assert.False(attribution.IsNullable);
        Assert.Equal(20, attribution.GetMaxLength());
        Assert.Equal("Unresolved", attribution.GetDefaultValue());
        Assert.Null(attribution.GetDefaultValueSql());
        Assert.Equal(AttributionCheck, appointment.GetCheckConstraints().Single(check => check.Name == "CK_Appointments_ClinicAttribution").Sql);
        Assert.Equal(AttributionClinicCheck, appointment.GetCheckConstraints().Single(check => check.Name == "CK_Appointments_ClinicAttributionClinic").Sql);
        var foreignKey = appointment.GetForeignKeys().Single(key => key.Properties.Single().Name == nameof(Appointment.ClinicID));
        Assert.Equal(typeof(Clinic), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Restrict, foreignKey.DeleteBehavior);
    }

    [Fact]
    public void History_tables_are_keyed_restricted_and_hold_no_contact_data()
    {
        using var context = OfflineContext();
        var membership = Entity<DietitianClinicChange>(context);
        var availability = Entity<DietitianAvailabilityChange>(context);

        Assert.Equal("DietitianClinicChanges", membership.GetTableName());
        Assert.Equal("DietitianAvailabilityChanges", availability.GetTableName());
        Assert.All(membership.GetForeignKeys().Concat(availability.GetForeignKeys()), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
        // The availability history is not tied to the window row, so it outlives a hard delete.
        Assert.DoesNotContain(availability.GetForeignKeys(), key => key.Properties.Any(property => property.Name == nameof(DietitianAvailabilityChange.AvailabilityID)));
        var columns = membership.GetProperties().Concat(availability.GetProperties()).Select(property => property.Name).ToList();
        Assert.DoesNotContain(columns, name => name.Contains("Email", StringComparison.Ordinal) || name.Contains("Name", StringComparison.Ordinal));
    }

    [Fact]
    public void D8_migration_up_performs_no_ddl_and_only_verifies_the_companion_script_ran()
    {
        var source = MigrationSource();
        var up = MigrationBody(source, "Up");

        // No schema change of any kind through EF: everything is created by the companion script.
        foreach (var call in new[] { "AddColumn", "CreateTable", "CreateIndex", "AddForeignKey", "AddCheckConstraint", "AddPrimaryKey", "AlterColumn", "DropColumn", "DropTable", "RenameColumn" })
        {
            Assert.DoesNotContain($"migrationBuilder.{call}", source, StringComparison.Ordinal);
        }

        Assert.Equal(1, Count(up, "migrationBuilder.Sql("));
        Assert.Equal(2, Count(source, "migrationBuilder.Sql("));
        var sql = Code(MigrationSql(source, "Up"));
        foreach (var ddl in new[] { "ALTER TABLE", "CREATE TABLE", "CREATE INDEX", "CREATE TRIGGER", "CREATE OR REPLACE FUNCTION", "ENABLE ROW LEVEL SECURITY", "REVOKE ", "GRANT " })
        {
            Assert.DoesNotContain(ddl, sql, StringComparison.Ordinal);
        }

        // The only statements it executes create and drop scratch policies for the exact comparison.
        Assert.Contains("'fr073_expected_' || expected.name", sql, StringComparison.Ordinal);
        Assert.Contains("EXECUTE format('DROP POLICY %I ON %s', 'fr073_expected_' || expected.name, expected.relation);", sql, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'fr073 migration refused: run Scripts/ApplyAppointmentClinicOwnership.sql first; missing or incorrect: %', problems;", sql, StringComparison.Ordinal);
        Assert.Contains("performs NO DDL", source, StringComparison.Ordinal);
        Assert.Contains("migrationBuilder.Sql(", up, StringComparison.Ordinal);
    }

    [Fact]
    public void D8_migration_up_fails_closed_unless_every_schema_and_security_object_is_present()
    {
        var sql = Code(MigrationSql(MigrationSource(), "Up"));

        foreach (var constraint in new[]
                 {
                     "FK_Appointments_Clinics_ClinicID", "CK_Appointments_ClinicAttribution", "CK_Appointments_ClinicAttributionClinic",
                     "EX_DietitianAvailability_Open_NoOverlap", "PK_DietitianClinicChanges", "CK_DietitianClinicChanges_Source",
                     "CK_DietitianClinicChanges_Shape", "PK_DietitianAvailabilityChanges", "CK_DietitianAvailabilityChanges_Action",
                     "CK_DietitianAvailabilityChanges_ActorType", "CK_DietitianAvailabilityChanges_Actor",
                 })
        {
            Assert.Contains($"('{constraint}', 'public.\"", sql, StringComparison.Ordinal);
        }

        Assert.Contains("WHERE conname = expected.name AND conrelid = to_regclass(expected.relation)", sql, StringComparison.Ordinal);
        Assert.Contains("IX_Appointments_ClinicID_StartsAt", sql, StringComparison.Ordinal);
        Assert.Contains("column_default LIKE '''Unresolved''%'", sql, StringComparison.Ordinal);
        Assert.Contains("relrowsecurity", sql, StringComparison.Ordinal);

        foreach (var trigger in new[]
                 {
                     "appointments_clinic_ownership", "dietitians_protect_clinic", "dietitians_record_clinic_change",
                     "dietitian_availability_record_change", "dietitian_clinic_changes_append_only", "dietitian_clinic_changes_no_truncate",
                     "dietitian_availability_changes_append_only", "dietitian_availability_changes_no_truncate",
                 })
        {
            Assert.Contains($"('{trigger}', 'public.\"", sql, StringComparison.Ordinal);
        }

        Assert.Contains("AND tgfoid = to_regprocedure(expected.function_signature)", sql, StringComparison.Ordinal);
        Assert.Contains("AND tgenabled = 'O'", sql, StringComparison.Ordinal);
        Assert.Contains("AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']", sql, StringComparison.Ordinal);

        // Privileges as PostgreSQL resolves them, for every client and API role, including service_role.
        foreach (var role in ClientRoles)
        {
            Assert.Contains($"'{role}'", sql, StringComparison.Ordinal);
        }

        Assert.Contains("has_table_privilege(client_role", sql, StringComparison.Ordinal);
        Assert.Contains("has_function_privilege(client_role, fn.signature, 'EXECUTE')", sql, StringComparison.Ordinal);
        foreach (var function in Fr073Functions)
        {
            Assert.Contains($"'public.{function}()'", sql, StringComparison.Ordinal);
        }

        // Exact policy comparison through PostgreSQL's deparser (not LIKE).
        Assert.Contains("pg_get_expr(live.polqual, live.polrelid) IS NOT DISTINCT FROM pg_get_expr(scratch.polqual, scratch.polrelid)", sql, StringComparison.Ordinal);
        Assert.Contains("live.polroles = scratch.polroles", sql, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"pg_get_expr\([^)]*\)\s+(I?LIKE|~)", sql);
    }

    [Fact]
    public void D8_migration_up_verifies_exactly_the_policy_text_the_apply_script_installs()
    {
        var migration = MigrationSql(MigrationSource(), "Up");
        var apply = ApplyScript();

        foreach (var tag in new[] { "fr073_appointments_read", "fr073_payments_access" })
        {
            Assert.Equal(Squash(DollarQuoted(apply, tag)), Squash(DollarQuoted(migration, tag)));
        }

        Assert.Contains("'CREATE POLICY %I ON %s AS PERMISSIVE FOR SELECT TO authenticated USING (%s)'", Code(migration), StringComparison.Ordinal);
    }

    [Fact]
    public void D8_migration_down_refuses_while_any_fr073_object_exists_and_drops_nothing()
    {
        var source = MigrationSource();
        var down = Code(MigrationSql(source, "Down"));

        Assert.Contains("DO $rollback_guard$", down, StringComparison.Ordinal);
        Assert.Contains("run Scripts/RollbackAppointmentClinicOwnership.sql instead", down, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\b(DROP|ALTER|CREATE|REVOKE|GRANT|DELETE|UPDATE|TRUNCATE)\b", Regex.Replace(down, "'[^']*'", string.Empty));
        foreach (var name in new[] { "appointments_clinic_ownership", "dietitians_protect_clinic", "dietitians_record_clinic_change", "dietitian_availability_record_change" })
        {
            Assert.Contains($"'{name}'", down, StringComparison.Ordinal);
        }

        Assert.Contains("'DietitianClinicChanges'", down.Replace("public.\"DietitianClinicChanges\"", "'DietitianClinicChanges'", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("conname = 'EX_DietitianAvailability_Open_NoOverlap'", down, StringComparison.Ordinal);
        Assert.Contains("AND conrelid = to_regclass('public.\"DietitianAvailability\"')", down, StringComparison.Ordinal);
        Assert.Contains("to_regprocedure('public.assign_appointment_clinic()') IS NOT NULL", down, StringComparison.Ordinal);
        Assert.Equal(1, Count(MigrationBody(source, "Down"), "migrationBuilder.Sql("));
    }

    // ---------- Apply script: structure, locks and fingerprints ----------

    [Fact]
    public void Apply_script_is_one_transaction_that_checks_first_and_expects_the_audited_29_appointments()
    {
        var sql = Code(ApplyScript());

        Assert.Equal(1, Count(sql, "BEGIN;"));
        Assert.Equal(1, Count(sql, "COMMIT;"));
        Assert.True(sql.IndexOf("$precheck$", StringComparison.Ordinal) < sql.IndexOf("ALTER TABLE", StringComparison.Ordinal), "checks run before any change");
        Assert.Contains("expected_appointments constant bigint := 29;", sql, StringComparison.Ordinal);
        Assert.Contains("pairs of Open availability windows overlap", sql, StringComparison.Ordinal);
        Assert.Contains("extname = 'btree_gist'", sql, StringComparison.Ordinal);
        Assert.Contains("extname = 'pgcrypto'", sql, StringComparison.Ordinal);
        Assert.Contains("appointments_protect_status", sql, StringComparison.Ordinal);
        Assert.Contains("to_regprocedure('public.is_trusted_backend()') IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("IF appointment_count <> 29 OR unresolved <> 29 OR with_clinic <> 0 THEN", sql, StringComparison.Ordinal);
        Assert.Contains("count(*) FILTER (WHERE \"ClinicAttribution\" = 'Unresolved' AND \"ClinicID\" IS NULL)", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("__EFMigrationsHistory", sql, StringComparison.Ordinal);
        Assert.Equal("DROP FUNCTION pg_temp.fr073_policy_matches(name, text);", sql[..sql.LastIndexOf("COMMIT;", StringComparison.Ordinal)].TrimEnd().Split('\n')[^1]);
    }

    [Fact]
    public void Apply_script_never_backfills_or_writes_appointments_payments_or_memberships()
    {
        var sql = Code(ApplyScript());

        Assert.DoesNotMatch(@"UPDATE\s+public\.""(Appointments|Payments|Dietitians|Clinics|Users|ClientAssignments|DietitianAvailability)""", sql);
        Assert.DoesNotMatch(@"INSERT\s+INTO\s+public\.""(Appointments|Payments|Dietitians|DietitianAvailability|DietitianAvailabilityChanges)""\s*\(", sql.Replace("INSERT INTO public.\"DietitianAvailabilityChanges\" (\n        \"AvailabilityID\"", string.Empty, StringComparison.Ordinal));
        Assert.DoesNotMatch(@"DELETE\s+FROM", sql);
        Assert.DoesNotMatch(@"TRUNCATE\s+public", sql);
        // The column is added with a constant default; existing rows read as Unresolved with no clinic.
        Assert.Contains("ADD COLUMN IF NOT EXISTS \"ClinicID\" uuid NULL;", sql, StringComparison.Ordinal);
        Assert.Contains("ADD COLUMN IF NOT EXISTS \"ClinicAttribution\" character varying(20) NOT NULL DEFAULT 'Unresolved';", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void D3_both_scripts_require_the_api_stopped_and_lock_in_one_order_before_fingerprinting()
    {
        foreach (var script in new[] { Code(ApplyScript()), Code(RollbackScript()) })
        {
            var begin = script.IndexOf("BEGIN;", StringComparison.Ordinal);
            var timeout = script.IndexOf("SET LOCAL lock_timeout = '10s';", StringComparison.Ordinal);
            var stopped = script.IndexOf("DO $api_stopped$", StringComparison.Ordinal);
            var firstLock = script.IndexOf("LOCK TABLE public.\"Appointments\", public.\"DietitianAvailability\", public.\"Payments\", public.\"Dietitians\"\n    IN ACCESS EXCLUSIVE MODE;", StringComparison.Ordinal);
            var clinicsLock = script.IndexOf("LOCK TABLE public.\"Clinics\", public.\"Users\" IN ", StringComparison.Ordinal);
            var assignmentsLock = script.IndexOf("LOCK TABLE public.\"ClientAssignments\" IN SHARE MODE;", StringComparison.Ordinal);
            var historyLock = script.IndexOf("DO $lock_histories$", StringComparison.Ordinal);
            var fingerprint = script.IndexOf("CREATE TEMP TABLE fr073_", StringComparison.Ordinal);

            Assert.True(begin >= 0 && begin < timeout && timeout < stopped && stopped < firstLock && firstLock < clinicsLock
                && clinicsLock < assignmentsLock && assignmentsLock < historyLock && historyLock < fingerprint,
                "BEGIN, lock_timeout, API check, then the locks in a fixed order, then the fingerprints");
            Assert.Contains("usename IN ('smartnutrition_trusted', 'smartnutrition_api')", script, StringComparison.Ordinal);
            Assert.Contains("pid <> pg_backend_pid()", script, StringComparison.Ordinal);
            Assert.Contains("stop the API and the hold sweeper first; nothing changed", script, StringComparison.Ordinal);
            Assert.Contains("LOCK TABLE public.\"DietitianClinicChanges\" IN ACCESS EXCLUSIVE MODE;", script, StringComparison.Ordinal);
            Assert.Contains("LOCK TABLE public.\"DietitianAvailabilityChanges\" IN ACCESS EXCLUSIVE MODE;", script, StringComparison.Ordinal);
            // No other LOCK statement anywhere, so the order above is the only order.
            Assert.Equal(5, Count(script, "LOCK TABLE"));
        }

        Assert.Contains("Stop the API, including the hold sweeper.", Normalize(ApplyScript()), StringComparison.Ordinal);
        Assert.Contains("stop the API and the hold sweeper", Normalize(RollbackScript()), StringComparison.Ordinal);
    }

    [Fact]
    public void D2_fingerprints_are_whole_rows_as_json_ordered_by_primary_key_in_both_scripts()
    {
        const string appointments = "md5(coalesce(string_agg((to_jsonb(a) - 'ClinicID' - 'ClinicAttribution')::text, ',' ORDER BY a.\"AppointmentID\"), ''))";
        var expected = new[]
        {
            "md5(coalesce(string_agg(to_jsonb(p)::text, ',' ORDER BY p.\"PaymentID\"), ''))",
            "md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d.\"DietitianID\"), ''))",
            "md5(coalesce(string_agg(to_jsonb(c)::text, ',' ORDER BY c.\"ClinicID\"), ''))",
            "md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u.\"UserID\"), ''))",
            "md5(coalesce(string_agg(to_jsonb(s)::text, ',' ORDER BY s.\"DietitianID\", s.\"UserID\"), ''))",
            "md5(coalesce(string_agg(to_jsonb(w)::text, ',' ORDER BY w.\"AvailabilityID\"), ''))",
        };

        foreach (var script in new[] { Code(ApplyScript()), Code(RollbackScript()) })
        {
            // Computed before (temp table) and compared after (verify block).
            Assert.Equal(2, Count(script, appointments));
            foreach (var fingerprint in expected)
            {
                Assert.Equal(2, Count(script, fingerprint));
            }

            Assert.DoesNotContain("concat_ws", script, StringComparison.Ordinal);
            // Only the two FR-073 keys are ever stripped, and only from appointments.
            Assert.Equal(2, Count(script, " - 'ClinicID' - 'ClinicAttribution'"));
            Assert.DoesNotMatch(@"to_jsonb\([pducsw]\) -", script);
        }
    }

    [Fact]
    public void D9_every_constraint_lookup_names_its_table()
    {
        foreach (var script in new[] { Code(ApplyScript()), Code(MigrationSource()) })
        {
            foreach (Match lookup in Regex.Matches(script, @"conname = [^\n]*(\n[^\n]*){0,2}"))
            {
                Assert.Contains("conrelid", lookup.Value, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Apply_script_constraints_match_the_ef_model()
    {
        var sql = Flatten(ApplyScript());

        Assert.Contains($"CHECK ({AttributionCheck})", sql, StringComparison.Ordinal);
        Assert.Contains(
            "CHECK ((\"ClinicAttribution\" = 'Booking' AND \"ClinicID\" IS NOT NULL) OR (\"ClinicAttribution\" IN ('Independent', 'Unresolved') AND \"ClinicID\" IS NULL))",
            sql, StringComparison.Ordinal);
        Assert.Contains("REFERENCES public.\"Clinics\" (\"ClinicID\") ON DELETE RESTRICT", sql, StringComparison.Ordinal);
        Assert.Contains("ON public.\"Appointments\" (\"ClinicID\", \"StartsAt\") WHERE \"ClinicID\" IS NOT NULL", sql, StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT \"CK_DietitianClinicChanges_Source\" CHECK (\"Source\" IN ('ClinicAdmin', 'Baseline'))", sql, StringComparison.Ordinal);
        Assert.Contains("\"EX_DietitianAvailability_Open_NoOverlap\" EXCLUDE USING gist ( \"DietitianID\" WITH =, tstzrange(\"StartsAt\", \"EndsAt\", '[)') WITH && ) WHERE (\"Status\" = 'Open')", sql, StringComparison.Ordinal);
    }

    // ---------- Apply script: triggers ----------

    [Fact]
    public void Apply_script_keeps_the_fr068_and_verification_functions_and_adds_separate_triggers()
    {
        var sql = Code(ApplyScript());

        Assert.DoesNotContain("FUNCTION public.protect_appointment_status", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("FUNCTION public.protect_dietitian_verification", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("FUNCTION public.protect_payment_write", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TRIGGER appointments_clinic_ownership\n    BEFORE INSERT OR UPDATE ON public.\"Appointments\"", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TRIGGER dietitians_protect_clinic\n    BEFORE INSERT OR UPDATE OF \"ClinicID\" ON public.\"Dietitians\"", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TRIGGER dietitians_record_clinic_change\n    AFTER UPDATE OF \"ClinicID\" ON public.\"Dietitians\"", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("AFTER INSERT OR UPDATE OF \"ClinicID\"", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TRIGGER dietitian_availability_record_change\n    AFTER INSERT OR UPDATE OR DELETE ON public.\"DietitianAvailability\"", sql, StringComparison.Ordinal);
        // Name order makes the ownership trigger fire before the FR-068 status trigger, and the clinic
        // protection before the verification protection.
        Assert.True(string.CompareOrdinal("appointments_clinic_ownership", "appointments_protect_status") < 0);
        Assert.True(string.CompareOrdinal("dietitians_protect_clinic", "dietitians_protect_verification") < 0);
        foreach (var function in new[] { "assign_appointment_clinic", "protect_dietitian_clinic", "record_dietitian_clinic_change", "record_availability_change", "protect_audit_history" })
        {
            var body = FunctionOf(sql, function);
            Assert.Contains("SECURITY DEFINER", body, StringComparison.Ordinal);
            Assert.Contains("SET search_path = pg_catalog, public, pg_temp", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void D1_a_replacement_needs_the_trusted_reschedule_transaction_and_a_matching_original()
    {
        var body = FunctionOf(Code(ApplyScript()), "assign_appointment_clinic");

        var reschedule = body.IndexOf("IF NEW.\"RescheduledFromAppointmentID\" IS NOT NULL THEN", StringComparison.Ordinal);
        var trusted = body.IndexOf("IF NOT public.is_trusted_backend() THEN\n                RAISE EXCEPTION 'appointment_reschedule_requires_trusted_backend';", StringComparison.Ordinal);
        var marker = body.IndexOf("current_setting('smartnutrition.reschedule_original_id', true)\n               IS DISTINCT FROM NEW.\"RescheduledFromAppointmentID\"::text", StringComparison.Ordinal);
        var lookup = body.IndexOf("WHERE original.\"AppointmentID\" = NEW.\"RescheduledFromAppointmentID\"\n            FOR UPDATE;", StringComparison.Ordinal);
        var mismatch = body.IndexOf("RAISE EXCEPTION 'appointment_reschedule_original_mismatch';", StringComparison.Ordinal);
        var replaced = body.IndexOf("RAISE EXCEPTION 'appointment_reschedule_already_replaced';", StringComparison.Ordinal);
        var copy = body.IndexOf("NEW.\"ClinicID\" := original_clinic;", StringComparison.Ordinal);
        var dietitian = body.IndexOf("FROM public.\"Dietitians\" AS dietitian", StringComparison.Ordinal);

        Assert.True(reschedule >= 0 && reschedule < trusted && trusted < marker && marker < lookup && lookup < mismatch
            && mismatch < replaced && replaced < copy && copy < dietitian,
            "trusted backend, then the declared original, then the original's checks, then the copy; before any dietitian lookup");
        Assert.Contains("RAISE EXCEPTION 'appointment_reschedule_not_authorised';", body, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'appointment_reschedule_original_missing';", body, StringComparison.Ordinal);
        // Same user and dietitian, already Rescheduled, and a user present at all.
        Assert.Contains("original_status IS DISTINCT FROM 'Rescheduled'", body, StringComparison.Ordinal);
        Assert.Contains("OR original_user IS NULL", body, StringComparison.Ordinal);
        Assert.Contains("OR original_user IS DISTINCT FROM NEW.\"UserID\"", body, StringComparison.Ordinal);
        Assert.Contains("OR original_dietitian IS DISTINCT FROM NEW.\"DietitianID\"", body, StringComparison.Ordinal);
        // Copied exactly (Unresolved stays Unresolved); the caller's values are overwritten.
        Assert.Contains("NEW.\"ClinicAttribution\" := original_attribution;", body, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"original_attribution\s*(=|<>|IS)", body);
        Assert.Equal(1, Count(body, "is_trusted_backend"));
    }

    [Fact]
    public void D1_a_normal_booking_takes_the_dietitians_clinic_and_ownership_never_changes_for_any_login()
    {
        var body = FunctionOf(Code(ApplyScript()), "assign_appointment_clinic");
        var update = body[body.LastIndexOf("RETURN NEW;\n    END IF;", StringComparison.Ordinal)..];

        Assert.Contains("FOR SHARE;", body, StringComparison.Ordinal);
        Assert.Contains("NEW.\"ClinicAttribution\" := 'Independent';", body, StringComparison.Ordinal);
        Assert.Contains("NEW.\"ClinicAttribution\" := 'Booking';", body, StringComparison.Ordinal);
        // The UPDATE branch is not behind is_trusted_backend(): immutable for every login.
        Assert.Contains("RAISE EXCEPTION 'appointment_clinic_is_immutable';", update, StringComparison.Ordinal);
        Assert.Contains("NEW.\"RescheduledFromAppointmentID\" IS DISTINCT FROM OLD.\"RescheduledFromAppointmentID\"", update, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'appointment_reschedule_link_is_immutable';", update, StringComparison.Ordinal);
        Assert.DoesNotContain("is_trusted_backend", update, StringComparison.Ordinal);
    }

    [Fact]
    public void D1_the_reschedule_marker_is_declared_only_by_reschedule_before_the_replacement_insert()
    {
        var session = Normalize(File.ReadAllText(FindFile("Professional", "AppointmentRescheduleSession.cs")));
        var booking = Normalize(File.ReadAllText(FindFile("Professional", "AppointmentBookingService.cs")));
        var apply = Code(ApplyScript());

        Assert.Contains("public const string OriginalSetting = \"smartnutrition.reschedule_original_id\";", session, StringComparison.Ordinal);
        Assert.Contains("set_config({OriginalSetting}, {original}, true)", session, StringComparison.Ordinal);
        Assert.Contains("current_setting('smartnutrition.reschedule_original_id', true)", apply, StringComparison.Ordinal);

        // Exactly one caller in the whole backend, inside RescheduleAsync, after the original is moved to
        // Rescheduled and before the replacement is added.
        var callers = Directory.GetFiles(ProjectRoot(), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}SmartNutrition.Tests{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}artifacts{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => File.ReadAllText(path).Contains("AppointmentRescheduleSession.DeclareAsync(", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();
        Assert.Equal(["AppointmentBookingService.cs"], callers);
        Assert.Equal(1, Count(booking, "AppointmentRescheduleSession.DeclareAsync(db, current.AppointmentID, cancellationToken);"));

        var reschedule = booking[booking.IndexOf("public async Task<MealPlanResult<AppointmentBookingResponse>> RescheduleAsync(", StringComparison.Ordinal)..];
        var transition = reschedule.IndexOf("TryTransitionStatusAsync(db, current, BookedStatus, RescheduledStatus, cancellationToken)", StringComparison.Ordinal);
        var declare = reschedule.IndexOf("AppointmentRescheduleSession.DeclareAsync(", StringComparison.Ordinal);
        var add = reschedule.IndexOf("db.Appointments.Add(replacement);", StringComparison.Ordinal);
        var reload = reschedule.IndexOf("await db.Entry(replacement).ReloadAsync(cancellationToken);", StringComparison.Ordinal);
        Assert.True(transition >= 0 && transition < declare && declare < add && add < reload, "Rescheduled, declare, add, then reload (D11)");
    }

    [Fact]
    public void D7_a_dietitian_profile_cannot_be_created_inside_a_clinic()
    {
        var body = FunctionOf(Code(ApplyScript()), "protect_dietitian_clinic");
        var insert = body[..body.IndexOf("IF NEW.\"ClinicID\" IS NOT DISTINCT FROM OLD.\"ClinicID\" THEN", StringComparison.Ordinal)];

        Assert.Contains("IF TG_OP = 'INSERT' THEN\n        IF NEW.\"ClinicID\" IS NULL THEN\n            RETURN NEW;", insert, StringComparison.Ordinal);
        // A signed-in (JWT) session: forced to NULL.
        Assert.Contains("IF NOT public.is_trusted_backend() AND auth.uid() IS NOT NULL THEN\n            NEW.\"ClinicID\" := NULL;\n            RETURN NEW;", insert, StringComparison.Ordinal);
        // Every other session with a clinic, the trusted backend and the table owner included: refused loudly.
        Assert.Contains("RAISE EXCEPTION 'clinic_assignment_requires_existing_dietitian';\n    END IF;", insert, StringComparison.Ordinal);
        Assert.DoesNotContain("smartnutrition.actor", insert, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"current_user|session_user|seed|onboard", insert.Replace("There is no seeding or onboarding bypass", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void A_clinic_change_needs_a_trusted_validated_clinic_administrator_of_both_clinics()
    {
        var body = FunctionOf(Code(ApplyScript()), "protect_dietitian_clinic");

        Assert.Contains("RAISE EXCEPTION 'clinic_change_requires_clinic_administrator';", body, StringComparison.Ordinal);
        Assert.Contains("current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'ClinicAdmin'", body, StringComparison.Ordinal);
        Assert.Contains("account.\"Role\" = 'ClinicAdmin'", body, StringComparison.Ordinal);
        Assert.Contains("clinic.\"ClinicID\" = OLD.\"ClinicID\" AND clinic.\"ManagerUserID\" = actor", body, StringComparison.Ordinal);
        Assert.Contains("clinic.\"ClinicID\" = NEW.\"ClinicID\" AND clinic.\"ManagerUserID\" = actor", body, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'clinic_change_not_authorised';", body, StringComparison.Ordinal);

        var history = FunctionOf(Code(ApplyScript()), "record_dietitian_clinic_change");
        Assert.Contains("public.session_actor_user_id(),\n        'ClinicAdmin');", history, StringComparison.Ordinal);
        Assert.DoesNotContain("TG_OP", history, StringComparison.Ordinal);
    }

    [Fact]
    public void Availability_changes_are_audited_with_a_validated_actor()
    {
        var body = FunctionOf(Code(ApplyScript()), "record_availability_change");

        Assert.Contains("signed_in := auth.uid();", body, StringComparison.Ordinal);
        Assert.Contains("WHEN 'Dietitian' THEN 'Dietitian'", body, StringComparison.Ordinal);
        Assert.Contains("JOIN public.\"Dietitians\" AS dietitian ON dietitian.\"ClinicID\" = clinic.\"ClinicID\"", body, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'availability_change_not_authorised';", body, StringComparison.Ordinal);
        Assert.Contains("WHEN OLD.\"Status\" = 'Open' AND NEW.\"Status\" = 'Removed' THEN 'Removed'", body, StringComparison.Ordinal);
        foreach (var column in new[] { "PreviousStartsAt", "PreviousEndsAt", "PreviousMode", "PreviousStatus", "NewStartsAt", "NewEndsAt", "NewMode", "NewStatus" })
        {
            Assert.Contains($"\"{column}\"", body, StringComparison.Ordinal);
        }
    }

    // ---------- Apply script: privileges and policies ----------

    [Fact]
    public void D5_history_tables_are_closed_to_every_client_role_including_service_role()
    {
        var sql = Code(ApplyScript());
        var grants = Block(sql, "grants");

        foreach (var table in new[] { "DietitianClinicChanges", "DietitianAvailabilityChanges" })
        {
            Assert.Contains($"ALTER TABLE public.\"{table}\" ENABLE ROW LEVEL SECURITY;", sql, StringComparison.Ordinal);
            Assert.Contains($"BEFORE UPDATE OR DELETE ON public.\"{table}\"", sql, StringComparison.Ordinal);
            Assert.Contains($"BEFORE TRUNCATE ON public.\"{table}\"", sql, StringComparison.Ordinal);
        }

        Assert.DoesNotMatch(@"CREATE POLICY \w+ ON public\.""Dietitian(Clinic|Availability)Changes""", sql);
        Assert.Contains("EXECUTE format('REVOKE ALL ON public.%I FROM PUBLIC', history_table);", grants, StringComparison.Ordinal);
        Assert.Contains("ARRAY['anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted']", grants, StringComparison.Ordinal);
        Assert.Contains("EXECUTE format('REVOKE ALL ON public.%I FROM %I', history_table, client_role);", grants, StringComparison.Ordinal);
        // D14: nothing is granted to anyone; no application code reads the histories.
        Assert.Equal(0, Count(sql, "GRANT "));
        Assert.DoesNotContain("GRANT", grants, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'audit_history_is_append_only';", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void D5_no_role_but_the_owner_can_execute_the_fr073_functions()
    {
        var sql = Code(ApplyScript());
        var functionGrants = Block(sql, "function_grants");

        foreach (var function in Fr073Functions)
        {
            Assert.Contains($"'public.{function}()'", functionGrants, StringComparison.Ordinal);
        }

        Assert.Contains("EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', fr073_function);", functionGrants, StringComparison.Ordinal);
        Assert.Contains("ARRAY['anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted']", functionGrants, StringComparison.Ordinal);
        Assert.Contains("EXECUTE format('REVOKE ALL ON FUNCTION %s FROM %I', fr073_function, client_role);", functionGrants, StringComparison.Ordinal);
        Assert.DoesNotContain("GRANT EXECUTE", sql, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("$function_grants$", StringComparison.Ordinal) > sql.LastIndexOf("CREATE OR REPLACE FUNCTION", StringComparison.Ordinal),
            "the revokes run after every function exists");
    }

    [Fact]
    public void D5_privilege_postconditions_check_effective_rights_for_every_role()
    {
        var check = Block(Code(ApplyScript()), "privilege_check");

        Assert.Contains("ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER']", check, StringComparison.Ordinal);
        Assert.Contains("has_table_privilege(client_role, history_table, privilege)", check, StringComparison.Ordinal);
        // D14: no exception for the trusted login; any table privilege for any of the five roles is a violation.
        Assert.DoesNotContain("smartnutrition_trusted' AND privilege", check, StringComparison.Ordinal);
        Assert.Contains("IF has_table_privilege(client_role, history_table, privilege) THEN", check, StringComparison.Ordinal);
        Assert.Contains("aclexplode(coalesce(fn.proacl, acldefault('f', fn.proowner)))", check, StringComparison.Ordinal);
        Assert.Contains("acl.grantee = 0", check, StringComparison.Ordinal);
        Assert.Contains("has_function_privilege(client_role, fr073_function, 'EXECUTE')", check, StringComparison.Ordinal);
        Assert.Equal(2, Count(check, "ARRAY['anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted']"));
        Assert.Contains("RAISE EXCEPTION 'fr073: unexpected privileges: %rolled back', violations;", check, StringComparison.Ordinal);
    }

    [Fact]
    public void D4_policies_are_compared_exactly_and_replaced_only_from_a_known_definition()
    {
        var sql = Code(ApplyScript());
        var matcher = sql[sql.IndexOf("CREATE FUNCTION pg_temp.fr073_policy_matches(", StringComparison.Ordinal)..sql.IndexOf("$policy_matches$;", StringComparison.Ordinal)];
        var precheck = Block(sql, "precheck");
        var policies = Block(sql, "policies");

        foreach (var compared in new[] { "live.polcmd = expected.polcmd", "live.polpermissive = expected.polpermissive", "live.polroles = expected.polroles",
                     "pg_get_expr(live.polqual, live.polrelid) IS NOT DISTINCT FROM pg_get_expr(expected.polqual, expected.polrelid)",
                     "pg_get_expr(live.polwithcheck, live.polrelid) IS NOT DISTINCT FROM pg_get_expr(expected.polwithcheck, expected.polrelid)" })
        {
            Assert.Contains(compared, matcher, StringComparison.Ordinal);
        }

        Assert.Contains("EXECUTE format('DROP POLICY %I ON %s', scratch, definition.relation);", matcher, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\b(I?LIKE)\b", matcher);
        // First application: the live policies must be exactly the pre-FR-073 text, before anything changes.
        Assert.Contains("pg_temp.fr073_policy_matches('appointments_read', 'base')", precheck, StringComparison.Ordinal);
        Assert.Contains("pg_temp.fr073_policy_matches('payments_access', 'base')", precheck, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("$precheck$", StringComparison.Ordinal) < sql.IndexOf("ALTER TABLE", StringComparison.Ordinal));
        // A re-run: they must already be FR-073, otherwise refused, never overwritten.
        Assert.True(policies.IndexOf("pg_temp.fr073_policy_matches('appointments_read', 'fr073')", StringComparison.Ordinal)
            < policies.IndexOf("DROP POLICY IF EXISTS", StringComparison.Ordinal));
        Assert.Contains("WHERE version = 'fr073'", policies, StringComparison.Ordinal);
        // Verified again after creation.
        Assert.Contains("pg_temp.fr073_policy_matches('payments_access', 'fr073')", Block(sql, "trigger_check"), StringComparison.Ordinal);
    }

    [Fact]
    public void Clinic_managers_read_appointments_and_deposits_by_stored_ownership_only()
    {
        var apply = ApplyScript();
        var appointments = Squash(DollarQuoted(apply, "fr073_appointments_read"));
        var payments = Squash(DollarQuoted(apply, "fr073_payments_access"));

        Assert.Contains("\"ClinicID\" IS NOT NULL AND EXISTS ( SELECT 1 FROM public.\"Clinics\" AS clinic WHERE clinic.\"ClinicID\" = public.\"Appointments\".\"ClinicID\" AND clinic.\"ManagerUserID\" = auth.uid() )", appointments, StringComparison.Ordinal);
        Assert.DoesNotContain("Dietitians", appointments, StringComparison.Ordinal);
        Assert.Contains("clinic.\"ClinicID\" = public.\"Payments\".\"ClinicID\"", payments, StringComparison.Ordinal);
        Assert.Contains("\"Purpose\" = 'AppointmentDeposit'", payments, StringComparison.Ordinal);
        Assert.Contains("JOIN public.\"Clinics\" AS clinic ON clinic.\"ClinicID\" = appointment.\"ClinicID\"", payments, StringComparison.Ordinal);
        Assert.DoesNotContain("Dietitians", payments, StringComparison.Ordinal);
        Assert.DoesNotContain("availability_clinic_manage", Code(apply), StringComparison.Ordinal);
    }

    [Fact]
    public void D4_policy_definitions_are_identical_in_the_apply_rollback_base_and_migration()
    {
        var apply = ApplyScript();
        var rollback = RollbackScript();
        var proposed = Flatten(ProposedScript());

        foreach (var (policy, table) in new[] { ("appointments_read", "Appointments"), ("payments_access", "Payments") })
        {
            var baseText = Squash(DollarQuoted(apply, $"base_{policy}"));
            Assert.Equal(baseText, Squash(DollarQuoted(rollback, $"base_{policy}")));
            Assert.Equal(baseText, ProposedUsing(proposed, policy, table));
            Assert.Equal(Squash(DollarQuoted(apply, $"fr073_{policy}")), Squash(DollarQuoted(rollback, $"fr073_{policy}")));
        }
    }

    [Fact]
    public void D14_the_history_writers_own_their_tables_and_no_role_reads_them()
    {
        var check = Block(Code(ApplyScript()), "trigger_check");
        var migration = Code(MigrationSql(MigrationSource(), "Up"));

        foreach (var sql in new[] { check, migration })
        {
            Assert.Contains("('public.\"DietitianClinicChanges\"', 'public.record_dietitian_clinic_change()')", sql, StringComparison.Ordinal);
            Assert.Contains("('public.\"DietitianAvailabilityChanges\"', 'public.record_availability_change()')", sql, StringComparison.Ordinal);
            Assert.Contains("WHERE history.relowner <> writer.proowner OR history.relforcerowsecurity", sql, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("smartnutrition_trusted' AND privilege", migration, StringComparison.Ordinal);
        Assert.Contains("IF has_table_privilege(client_role, 'public.\"DietitianClinicChanges\"', privilege)", migration, StringComparison.Ordinal);
        // No request path reads the histories through EF, so no client or API role needs a grant. The only
        // SQL reader is account deletion (D12 blocking counts), which runs on the owner connection.
        var sources = Directory.GetFiles(ProjectRoot(), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}SmartNutrition.Tests{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}artifacts{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}tools{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        var efReaders = sources
            .Where(path => Regex.IsMatch(File.ReadAllText(path), @"(?<!public)\.Dietitian(Clinic|Availability)Changes\b"))
            .Select(Path.GetFileName)
            .ToList();
        Assert.Empty(efReaders);
        var sqlReaders = sources
            .Where(path => Regex.IsMatch(File.ReadAllText(path), @"FROM public\.""Dietitian(Clinic|Availability)Changes"""))
            .Select(Path.GetFileName)
            .ToList();
        Assert.Equal(["DeletionSql.cs"], sqlReaders);
        var executor = Normalize(File.ReadAllText(FindFile("Deletion", "PostgresDeletionStepExecutor.cs")));
        Assert.Contains("private readonly ApplicationDbContext _database;", executor, StringComparison.Ordinal);
        Assert.DoesNotContain("ITrustedDatabase", executor, StringComparison.Ordinal);
    }

    [Fact]
    public void D13_rollback_requires_confirmation_before_discarding_any_membership_row_including_baseline()
    {
        var precheck = Block(Code(RollbackScript()), "precheck");

        Assert.Contains("EXECUTE 'SELECT count(*) FROM public.\"DietitianClinicChanges\"'\n            INTO membership_history;", precheck, StringComparison.Ordinal);
        Assert.DoesNotContain("Baseline'''", precheck, StringComparison.Ordinal);
        Assert.DoesNotContain("<> ''Baseline''", precheck, StringComparison.Ordinal);
        Assert.Contains("IF (recorded > 0 OR membership_history > 0 OR availability_history > 0)", precheck, StringComparison.Ordinal);
        Assert.Contains("IS DISTINCT FROM 'discard-recorded-ownership' THEN", precheck, StringComparison.Ordinal);
        // Every category of recorded data the rollback discards is counted before the confirmation check.
        Assert.Contains("WHERE \"ClinicAttribution\" <> ''Unresolved''", precheck, StringComparison.Ordinal);
        Assert.Contains("EXECUTE 'SELECT count(*) FROM public.\"DietitianAvailabilityChanges\"' INTO availability_history;", precheck, StringComparison.Ordinal);
        Assert.Contains("any membership history row (Baseline observations included)", Normalize(RollbackScript()), StringComparison.Ordinal);
    }

    [Fact]
    public void Baseline_rows_record_observed_memberships_once_and_are_verified()
    {
        var sql = Flatten(ApplyScript());

        Assert.Contains("SELECT dietitian.\"DietitianID\", NULL, dietitian.\"ClinicID\", NULL, 'Baseline' FROM public.\"Dietitians\" AS dietitian WHERE dietitian.\"ClinicID\" IS NOT NULL AND NOT EXISTS", sql, StringComparison.Ordinal);
        Assert.Contains("OBSERVED when this script ran, not the joining date", Normalize(ApplyScript()), StringComparison.Ordinal);
        Assert.Contains("IF baseline_rows <> members", sql, StringComparison.Ordinal);
        foreach (var hash in new[] { "payment_hash", "dietitian_hash", "clinic_hash", "user_hash", "assignment_hash", "availability_hash", "payments_with_clinic" })
        {
            Assert.Contains($"before_row.{hash}", sql, StringComparison.Ordinal);
        }
    }

    // ---------- Rollback and base script ----------

    [Fact]
    public void Rollback_requires_confirmation_verifies_the_fr073_policies_and_restores_the_base_ones()
    {
        var rollback = Code(RollbackScript());
        var precheck = Block(rollback, "precheck");
        var policies = Block(rollback, "policies");

        Assert.Equal(1, Count(rollback, "BEGIN;"));
        Assert.Equal(1, Count(rollback, "COMMIT;"));
        Assert.True(rollback.IndexOf("$precheck$", StringComparison.Ordinal) < rollback.IndexOf("$policies$", StringComparison.Ordinal)
            && rollback.IndexOf("$policies$", StringComparison.Ordinal) < rollback.IndexOf("\nDROP ", StringComparison.Ordinal),
            "confirmation and policy checks run before anything is restored or dropped");
        Assert.Contains("current_setting('smartnutrition.confirm_fr073_rollback', true)", precheck, StringComparison.Ordinal);
        Assert.Contains("DISCARDS DATA RECORDED SINCE THE APPLY SCRIPT RAN", Normalize(RollbackScript()), StringComparison.Ordinal);
        Assert.Contains("pg_temp.fr073_policy_matches('appointments_read', CASE WHEN columns_present THEN 'fr073' ELSE 'base' END)", precheck, StringComparison.Ordinal);
        Assert.Contains("pg_temp.fr073_policy_matches('payments_access', CASE WHEN columns_present THEN 'fr073' ELSE 'base' END)", precheck, StringComparison.Ordinal);
        Assert.Contains("WHERE version = 'base'", policies, StringComparison.Ordinal);
        Assert.Contains("pg_temp.fr073_policy_matches('appointments_read', 'base')", Block(rollback, "verify"), StringComparison.Ordinal);
        foreach (var name in new[] { "appointments_clinic_ownership", "dietitians_protect_clinic", "dietitians_record_clinic_change", "dietitian_availability_record_change" })
        {
            Assert.Contains($"DROP TRIGGER IF EXISTS {name}", rollback, StringComparison.Ordinal);
        }

        foreach (var function in Fr073Functions)
        {
            Assert.Contains($"DROP FUNCTION IF EXISTS public.{function}();", rollback, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("protect_appointment_status()", rollback.Replace("appointments_protect_status", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotMatch(@"UPDATE\s+public\.""(Appointments|Payments|Dietitians)""", rollback);
        Assert.Equal("DROP FUNCTION pg_temp.fr073_policy_matches(name, text);", rollback[..rollback.LastIndexOf("COMMIT;", StringComparison.Ordinal)].TrimEnd().Split('\n')[^1]);
    }

    [Fact]
    public void The_base_script_keeps_pre_fr073_policies_and_points_to_the_fr073_script()
    {
        var proposed = Normalize(ProposedScript());

        Assert.DoesNotContain("FR-074", proposed, StringComparison.Ordinal);
        Assert.Contains("FR-073: Scripts/ApplyAppointmentClinicOwnership.sql replaces this policy", proposed, StringComparison.Ordinal);
        Assert.Contains("FR-073: Scripts/ApplyAppointmentClinicOwnership.sql adds dietitians_protect_clinic", proposed, StringComparison.Ordinal);
        Assert.Contains("ClinicAttribution", Normalize(ApplyScript()), StringComparison.Ordinal);
        Assert.DoesNotContain("\"ClinicAttribution\"", Code(proposed), StringComparison.Ordinal);
    }

    // ---------- Application code that the triggers rely on ----------

    [Fact]
    public void The_acting_administrator_comes_from_the_signed_in_caller_and_is_transaction_local()
    {
        var session = Normalize(File.ReadAllText(FindFile("Clinics", "ClinicActorSession.cs")));
        var dietitians = Normalize(File.ReadAllText(FindFile("Clinics", "ClinicDietitianService.cs")));
        var availability = Normalize(File.ReadAllText(FindFile("Clinics", "ClinicAvailabilityService.cs")));

        Assert.Contains("set_config({ActorUserIdSetting}, {actor}, true)", session, StringComparison.Ordinal);
        Assert.Contains("set_config({ActorRoleSetting}, {DomainRules.Roles.ClinicAdmin}, true)", session, StringComparison.Ordinal);
        Assert.Equal(2, Count(dietitians, "DeclareClinicAdminAsync(db, viewerId, cancellationToken)"));
        Assert.Equal(3, Count(availability, "DeclareClinicAdminAsync(db, viewerId, cancellationToken)"));
        // No request carries an actor or a clinic: both come from the route and the access token.
        foreach (var type in new[] { typeof(CreateClinicAvailabilityRequest), typeof(UpdateClinicAvailabilityRequest), typeof(RemoveClinicAvailabilityRequest), typeof(AddClinicDietitianRequest) })
        {
            Assert.DoesNotContain(type.GetProperties(), property => property.Name.Contains("Actor", StringComparison.Ordinal) || property.Name.Contains("Clinic", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Booking_and_both_availability_flows_take_the_per_dietitian_lock()
    {
        var booking = Normalize(File.ReadAllText(FindFile("Professional", "AppointmentBookingService.cs")));
        var own = Normalize(File.ReadAllText(FindFile("Professional", "DietitianAvailabilityService.cs")));
        var clinic = Normalize(File.ReadAllText(FindFile("Clinics", "ClinicAvailabilityService.cs")));
        var rules = Normalize(File.ReadAllText(FindFile("Professional", "AvailabilityRules.cs")));

        Assert.Equal(2, Count(booking, "AvailabilityRules.LockDietitianAsync("));
        Assert.Equal(3, Count(own, "AvailabilityRules.LockDietitianAsync("));
        Assert.Equal(2, Count(own, "AvailabilityRules.LockWindowAsync("));
        Assert.Equal(2, Count(clinic, "AvailabilityRules.LockDietitianAsync("));
        Assert.Equal(1, Count(clinic, "AvailabilityRules.LockWindowAsync("));
        Assert.Contains("pg_advisory_xact_lock(hashtextextended({key}, 0))", rules, StringComparison.Ordinal);
        Assert.Contains("FOR UPDATE", rules, StringComparison.Ordinal);
        Assert.Contains("\"EX_DietitianAvailability_Open_NoOverlap\"", rules, StringComparison.Ordinal);
    }

    [Fact]
    public void D6_clinic_availability_locks_the_dietitian_row_after_the_advisory_lock_and_before_membership()
    {
        var clinic = Normalize(File.ReadAllText(FindFile("Clinics", "ClinicAvailabilityService.cs")));
        var rules = Normalize(File.ReadAllText(FindFile("Professional", "AvailabilityRules.cs")));

        Assert.Contains("SELECT 1 FROM public.\\\"Dietitians\\\" WHERE \\\"DietitianID\\\" = {dietitianId} FOR SHARE", rules, StringComparison.Ordinal);
        Assert.Contains("postgres.SqlState == PostgresErrorCodes.RaiseException", rules, StringComparison.Ordinal);
        Assert.Contains("public const string ChangeNotAuthorised = \"availability_change_not_authorised\";", rules, StringComparison.Ordinal);
        Assert.Contains("'availability_change_not_authorised'", Code(ApplyScript()), StringComparison.Ordinal);

        // The row lock is the first statement of the membership check, so every caller holds it before reading.
        var membership = clinic[clinic.IndexOf("Task<Dietitian?> ClinicDietitianAsync(", StringComparison.Ordinal)..];
        var rowLock = membership.IndexOf("AvailabilityRules.LockDietitianRowAsync(", StringComparison.Ordinal);
        var read = membership.IndexOf("db.Dietitians", StringComparison.Ordinal);
        Assert.True(rowLock >= 0 && rowLock < read, "FOR SHARE before the membership read");
        Assert.Equal(1, Count(clinic, "AvailabilityRules.LockDietitianRowAsync("));

        // Lock order in LocateAsync: advisory lock, dietitian row (via the membership check), then the window row.
        var locate = clinic[clinic.IndexOf("Task<Located> LocateAsync(", StringComparison.Ordinal)..];
        var advisory = locate.IndexOf("AvailabilityRules.LockDietitianAsync(", StringComparison.Ordinal);
        var member = locate.IndexOf("ClinicDietitianAsync(", StringComparison.Ordinal);
        var window = locate.IndexOf("AvailabilityRules.LockWindowAsync(", StringComparison.Ordinal);
        Assert.True(advisory >= 0 && advisory < member && member < window, "advisory, row share, then window");

        // A refusal by the audit trigger maps to NotFound in all three operations, never to a server error.
        Assert.Contains("catch (DbUpdateException exception) when (AvailabilityRules.IsChangeNotAuthorised(exception))", clinic, StringComparison.Ordinal);
        Assert.Equal(3, Count(clinic, "await TrySaveAsync(db, cancellationToken)"));
    }

    [Fact]
    public void Program_registers_the_services_and_the_controllers_require_sign_in()
    {
        var program = Normalize(File.ReadAllText(FindFile(string.Empty, "Program.cs")));
        Assert.Contains("AddScoped<SmartNutrition.Clinics.ClinicAppointmentService>()", program, StringComparison.Ordinal);
        Assert.Contains("AddScoped<SmartNutrition.Clinics.ClinicAvailabilityService>()", program, StringComparison.Ordinal);

        var appointments = Normalize(File.ReadAllText(FindFile("Controllers", "ClinicAppointmentsController.cs")));
        var availability = Normalize(File.ReadAllText(FindFile("Controllers", "ClinicAvailabilityController.cs")));
        foreach (var controller in new[] { appointments, availability })
        {
            Assert.Contains("[Authorize]", controller, StringComparison.Ordinal);
            Assert.DoesNotContain("AllowAnonymous", controller, StringComparison.Ordinal);
            Assert.Contains("NoStore = true", controller, StringComparison.Ordinal);
        }

        Assert.Contains("[Route(\"api/clinic-admin/clinics/{clinicId:guid}/appointments\")]", appointments, StringComparison.Ordinal);
        Assert.Matches(@"\[HttpGet\]", appointments);
        Assert.DoesNotMatch(@"\[Http(Post|Put|Patch|Delete)", appointments);
    }

    // ---------- Helpers ----------

    private static IEntityType Entity<T>(ApplicationDbContext context) =>
        context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(T))!;

    /// <summary>The text between the first pair of <c>$tag$</c> delimiters.</summary>
    private static string DollarQuoted(string text, string tag)
    {
        var delimiter = $"${tag}$";
        var start = text.IndexOf(delimiter, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{delimiter} not found");
        start += delimiter.Length;
        var end = text.IndexOf(delimiter, start, StringComparison.Ordinal);
        Assert.True(end > start, $"closing {delimiter} not found");
        return text[start..end];
    }

    /// <summary>A <c>DO $name$ ... $name$;</c> block.</summary>
    private static string Block(string sql, string name) => DollarQuoted(sql, name);

    /// <summary>The USING expression of a policy in the flattened base script.</summary>
    private static string ProposedUsing(string flattened, string name, string table)
    {
        var match = Regex.Match(flattened, $@"CREATE POLICY {name} ON public\.""{table}"" FOR SELECT TO authenticated USING \( (.*?) \);");
        Assert.True(match.Success, $"policy {name} not found in the base script");
        return match.Groups[1].Value;
    }

    private static string FunctionOf(string sql, string name)
    {
        var start = sql.IndexOf($"CREATE OR REPLACE FUNCTION public.{name}()", StringComparison.Ordinal);
        Assert.True(start >= 0, $"function {name} not found");
        var end = sql.IndexOf("\n$$;", start, StringComparison.Ordinal);
        return sql[start..end];
    }

    private static string MigrationSource() => Normalize(File.ReadAllText(FindFile("Migrations", MigrationId + ".cs")));

    private static string MigrationBody(string source, string method)
    {
        var start = source.IndexOf($"protected override void {method}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{method} not found");
        var next = source.IndexOf("protected override void ", start + 1, StringComparison.Ordinal);
        return next < 0 ? source[start..] : source[start..next];
    }

    private static string MigrationSql(string source, string method)
    {
        var body = MigrationBody(source, method);
        var open = body.IndexOf("\"\"\"", StringComparison.Ordinal) + 3;
        return body[open..body.IndexOf("\"\"\"", open, StringComparison.Ordinal)];
    }

    private static string ApplyScript() => File.ReadAllText(FindFile("Scripts", "ApplyAppointmentClinicOwnership.sql"));

    private static string RollbackScript() => File.ReadAllText(FindFile("Scripts", "RollbackAppointmentClinicOwnership.sql"));

    private static string ProposedScript() => File.ReadAllText(FindFile("Scripts", "ProposedSupabaseAuthRlsAndStorage.sql"));

    private static string Flatten(string sql) => Squash(Code(sql));

    private static string Squash(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static string Code(string sql) => Regex.Replace(Normalize(sql), "--[^\n]*", string.Empty);

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static int Count(string text, string value) => Regex.Matches(text, Regex.Escape(value)).Count;

    private static string ProjectRoot() => Path.GetDirectoryName(FindFile(string.Empty, "SmartNutrition.csproj"))!;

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
