using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <summary>
    /// FR-073 Clinic Appointments and Availability. Records which clinic an appointment belongs to and
    /// where that attribution comes from, and adds two append-only histories.
    ///
    /// Appointments: nullable ClinicID (FK to Clinics, RESTRICT) and ClinicAttribution (Booking,
    /// Independent or Unresolved, constant default Unresolved). Existing appointments are NOT
    /// backfilled: they keep ClinicID NULL and become Unresolved, because their original clinic cannot
    /// be established (read-only audit of 2026-12-15). DietitianClinicChanges and
    /// DietitianAvailabilityChanges are written only by database triggers.
    ///
    /// This migration performs NO DDL. The columns, tables and constraints are useless, and unsafe, without
    /// the triggers, policies, grants and exclusion constraint that live outside EF, so the whole schema is
    /// created only by the companion script Scripts/ApplyAppointmentClinicOwnership.sql. Up() verifies that
    /// the complete FR-073 schema and its security objects are present and correct, and fails closed
    /// otherwise; only then may EF record the migration. An ordinary "dotnet ef database update" can
    /// therefore never apply FR-073 partially. Down() refuses while any FR-073 object exists: run
    /// Scripts/RollbackAppointmentClinicOwnership.sql first.
    /// DatabaseMigrationRunner.TargetMigration is deliberately not moved to this migration.
    /// </summary>
    public partial class AddAppointmentClinicOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $fr073_guard$
                DECLARE
                    problems text := '';
                    expected record;
                    client_role text;
                    privilege text;
                    matches boolean;
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'public' AND table_name = 'Appointments' AND column_name = 'ClinicID'
                          AND data_type = 'uuid' AND is_nullable = 'YES'
                    ) THEN
                        problems := problems || 'column Appointments.ClinicID; ';
                    END IF;
                    IF NOT EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'public' AND table_name = 'Appointments' AND column_name = 'ClinicAttribution'
                          AND data_type = 'character varying' AND character_maximum_length = 20 AND is_nullable = 'NO'
                          AND column_default LIKE '''Unresolved''%'
                    ) THEN
                        problems := problems || 'column Appointments.ClinicAttribution; ';
                    END IF;

                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('FK_Appointments_Clinics_ClinicID', 'public."Appointments"'),
                            ('CK_Appointments_ClinicAttribution', 'public."Appointments"'),
                            ('CK_Appointments_ClinicAttributionClinic', 'public."Appointments"'),
                            ('EX_DietitianAvailability_Open_NoOverlap', 'public."DietitianAvailability"'),
                            ('PK_DietitianClinicChanges', 'public."DietitianClinicChanges"'),
                            ('CK_DietitianClinicChanges_Source', 'public."DietitianClinicChanges"'),
                            ('CK_DietitianClinicChanges_Shape', 'public."DietitianClinicChanges"'),
                            ('PK_DietitianAvailabilityChanges', 'public."DietitianAvailabilityChanges"'),
                            ('CK_DietitianAvailabilityChanges_Action', 'public."DietitianAvailabilityChanges"'),
                            ('CK_DietitianAvailabilityChanges_ActorType', 'public."DietitianAvailabilityChanges"'),
                            ('CK_DietitianAvailabilityChanges_Actor', 'public."DietitianAvailabilityChanges"')
                        ) AS item(name, relation)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_constraint
                            WHERE conname = expected.name AND conrelid = to_regclass(expected.relation)
                        ) THEN
                            problems := problems || format('constraint %s; ', expected.name);
                        END IF;
                    END LOOP;
                    IF to_regclass('public."IX_Appointments_ClinicID_StartsAt"') IS NULL THEN
                        problems := problems || 'index IX_Appointments_ClinicID_StartsAt; ';
                    END IF;

                    IF EXISTS (
                        SELECT 1 FROM (VALUES ('public."DietitianClinicChanges"'), ('public."DietitianAvailabilityChanges"')) AS item(relation)
                        WHERE to_regclass(item.relation) IS NULL
                           OR NOT (SELECT relrowsecurity FROM pg_class WHERE oid = to_regclass(item.relation)::oid)
                           OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = to_regclass(item.relation)::oid)
                    ) THEN
                        problems := problems || 'history tables with row-level security on and no policies; ';
                    END IF;
                    -- The SECURITY DEFINER writers must own the tables they write (RLS without policies, no FORCE).
                    IF to_regprocedure('public.record_dietitian_clinic_change()') IS NULL
                       OR to_regprocedure('public.record_availability_change()') IS NULL
                       OR to_regclass('public."DietitianClinicChanges"') IS NULL
                       OR to_regclass('public."DietitianAvailabilityChanges"') IS NULL
                       OR EXISTS (
                           SELECT 1
                           FROM (VALUES
                               ('public."DietitianClinicChanges"', 'public.record_dietitian_clinic_change()'),
                               ('public."DietitianAvailabilityChanges"', 'public.record_availability_change()')
                           ) AS item(relation, function_signature)
                           JOIN pg_class AS history ON history.oid = to_regclass(item.relation)::oid
                           JOIN pg_proc AS writer ON writer.oid = to_regprocedure(item.function_signature)::oid
                           WHERE history.relowner <> writer.proowner OR history.relforcerowsecurity
                       ) THEN
                        problems := problems || 'history tables owned by their trigger functions'' owner without FORCE ROW LEVEL SECURITY; ';
                    END IF;

                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('appointments_clinic_ownership', 'public."Appointments"', 'public.assign_appointment_clinic()'),
                            ('dietitians_protect_clinic', 'public."Dietitians"', 'public.protect_dietitian_clinic()'),
                            ('dietitians_record_clinic_change', 'public."Dietitians"', 'public.record_dietitian_clinic_change()'),
                            ('dietitian_availability_record_change', 'public."DietitianAvailability"', 'public.record_availability_change()'),
                            ('dietitian_clinic_changes_append_only', 'public."DietitianClinicChanges"', 'public.protect_audit_history()'),
                            ('dietitian_clinic_changes_no_truncate', 'public."DietitianClinicChanges"', 'public.protect_audit_history()'),
                            ('dietitian_availability_changes_append_only', 'public."DietitianAvailabilityChanges"', 'public.protect_audit_history()'),
                            ('dietitian_availability_changes_no_truncate', 'public."DietitianAvailabilityChanges"', 'public.protect_audit_history()')
                        ) AS item(name, relation, function_signature)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_trigger
                            WHERE tgname = expected.name
                              AND tgrelid = to_regclass(expected.relation)
                              AND tgfoid = to_regprocedure(expected.function_signature)
                              AND tgenabled = 'O'
                              AND NOT tgisinternal
                        ) THEN
                            problems := problems || format('trigger %s; ', expected.name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES ('assign_appointment_clinic'), ('protect_dietitian_clinic'),
                            ('record_dietitian_clinic_change'), ('record_availability_change'), ('protect_audit_history')) AS item(name)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_proc
                            WHERE pronamespace = 'public'::regnamespace AND proname = expected.name
                              AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
                        ) THEN
                            problems := problems || format('function %s; ', expected.name);
                        END IF;
                    END LOOP;
                    IF to_regprocedure('public.session_actor_user_id()') IS NULL THEN
                        problems := problems || 'function session_actor_user_id; ';
                    END IF;

                    -- Privileges, only once every object exists (has_*_privilege raises on a missing one).
                    IF problems = '' THEN
                        FOR client_role IN
                            SELECT rolname FROM pg_roles
                            WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
                        LOOP
                            FOREACH privilege IN ARRAY ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER'] LOOP
                                IF has_table_privilege(client_role, 'public."DietitianClinicChanges"', privilege)
                                   OR has_table_privilege(client_role, 'public."DietitianAvailabilityChanges"', privilege) THEN
                                    problems := problems || format('%s has %s on a history table; ', client_role, privilege);
                                END IF;
                            END LOOP;
                            IF EXISTS (
                                SELECT 1 FROM unnest(ARRAY['public.session_actor_user_id()', 'public.assign_appointment_clinic()',
                                    'public.protect_dietitian_clinic()', 'public.record_dietitian_clinic_change()',
                                    'public.record_availability_change()', 'public.protect_audit_history()']) AS fn(signature)
                                WHERE has_function_privilege(client_role, fn.signature, 'EXECUTE')
                            ) THEN
                                problems := problems || format('%s can execute an FR-073 function; ', client_role);
                            END IF;
                        END LOOP;
                    END IF;

                    -- Policies, compared exactly through PostgreSQL's deparser against scratch copies that are
                    -- created and dropped inside this migration's transaction. Same text as the companion script.
                    IF problems = '' THEN
                        FOR expected IN
                            SELECT * FROM (VALUES
                                ('appointments_read', 'public."Appointments"', $fr073_appointments_read$
                                    "UserID" = auth.uid()
                                    OR "DietitianID" = auth.uid()
                                    OR public.is_admin()
                                    OR (
                                        "ClinicID" IS NOT NULL
                                        AND EXISTS (
                                            SELECT 1
                                            FROM public."Clinics" AS clinic
                                            WHERE clinic."ClinicID" = public."Appointments"."ClinicID"
                                              AND clinic."ManagerUserID" = auth.uid()
                                        )
                                    )
                                $fr073_appointments_read$),
                                ('payments_access', 'public."Payments"', $fr073_payments_access$
                                    "UserID" = auth.uid()
                                    OR public.is_admin()
                                    OR EXISTS (
                                        SELECT 1
                                        FROM public."Clinics" AS clinic
                                        WHERE clinic."ClinicID" = public."Payments"."ClinicID"
                                          AND clinic."ManagerUserID" = auth.uid()
                                    )
                                    OR (
                                        "Purpose" = 'AppointmentDeposit'
                                        AND EXISTS (
                                            SELECT 1
                                            FROM public."Appointments" AS appointment
                                            JOIN public."Clinics" AS clinic ON clinic."ClinicID" = appointment."ClinicID"
                                            WHERE appointment."AppointmentID" = public."Payments"."AppointmentID"
                                              AND clinic."ManagerUserID" = auth.uid()
                                        )
                                    )
                                $fr073_payments_access$)
                            ) AS item(name, relation, using_sql)
                        LOOP
                            EXECUTE format('CREATE POLICY %I ON %s AS PERMISSIVE FOR SELECT TO authenticated USING (%s)',
                                'fr073_expected_' || expected.name, expected.relation, expected.using_sql);
                            SELECT count(*) = 1 INTO matches
                            FROM pg_policy AS live
                            JOIN pg_policy AS scratch
                              ON scratch.polrelid = live.polrelid AND scratch.polname = 'fr073_expected_' || expected.name
                            WHERE live.polrelid = to_regclass(expected.relation)::oid
                              AND live.polname = expected.name
                              AND live.polcmd = scratch.polcmd
                              AND live.polpermissive = scratch.polpermissive
                              AND live.polroles = scratch.polroles
                              AND pg_get_expr(live.polqual, live.polrelid) IS NOT DISTINCT FROM pg_get_expr(scratch.polqual, scratch.polrelid)
                              AND pg_get_expr(live.polwithcheck, live.polrelid) IS NOT DISTINCT FROM pg_get_expr(scratch.polwithcheck, scratch.polrelid);
                            EXECUTE format('DROP POLICY %I ON %s', 'fr073_expected_' || expected.name, expected.relation);
                            IF NOT matches THEN
                                problems := problems || format('policy %s; ', expected.name);
                            END IF;
                        END LOOP;
                    END IF;

                    IF problems <> '' THEN
                        RAISE EXCEPTION 'fr073 migration refused: run Scripts/ApplyAppointmentClinicOwnership.sql first; missing or incorrect: %', problems;
                    END IF;
                END
                $fr073_guard$;
                """);
        }

        /// <summary>
        /// Refuses while any FR-073 object exists: the recorded ownership and histories cannot be reconstructed,
        /// and only Scripts/RollbackAppointmentClinicOwnership.sql removes the triggers, functions, policies and
        /// constraints together (after explicit confirmation). Once that script has run, this performs no DDL and
        /// only lets EF remove its history record.
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $rollback_guard$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'public' AND table_name = 'Appointments'
                          AND column_name IN ('ClinicID', 'ClinicAttribution')
                    )
                    OR to_regclass('public."DietitianClinicChanges"') IS NOT NULL
                    OR to_regclass('public."DietitianAvailabilityChanges"') IS NOT NULL
                    OR EXISTS (
                        SELECT 1 FROM pg_trigger
                        WHERE NOT tgisinternal
                          AND tgname IN ('appointments_clinic_ownership', 'dietitians_protect_clinic',
                                         'dietitians_record_clinic_change', 'dietitian_availability_record_change')
                    )
                    OR EXISTS (
                        SELECT 1 FROM pg_constraint
                        WHERE conname = 'EX_DietitianAvailability_Open_NoOverlap'
                          AND conrelid = to_regclass('public."DietitianAvailability"')
                    )
                    OR to_regprocedure('public.assign_appointment_clinic()') IS NOT NULL
                    OR to_regprocedure('public.session_actor_user_id()') IS NOT NULL THEN
                        RAISE EXCEPTION 'fr073 rollback refused: FR-073 objects are installed; run Scripts/RollbackAppointmentClinicOwnership.sql instead (it requires explicit confirmation before discarding recorded ownership)';
                    END IF;
                END
                $rollback_guard$;
                """);
        }
    }
}
