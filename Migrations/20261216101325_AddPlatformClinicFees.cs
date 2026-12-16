using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations
{
    /// <summary>
    /// FR-075 Platform Clinic Fee (BR-077 to BR-094). Adds the append-only price history PlatformFeeSchedules,
    /// Clinics.BillingStartMonth, the snapshot, due-date, payment and waiver columns of ClinicPlatformFees, and
    /// Payments.ClinicPlatformFeeID with its uniqueness rules and the updated CK_Payments_PurposeTarget.
    ///
    /// This migration performs NO DDL. These columns and tables are unsafe without the triggers, grants and
    /// constraints that live outside EF (immutable snapshots, Due -> Paid only with a verified payment, Due ->
    /// Waived only by a System Administrator and never while a payment is Pending, no deletes, revoked client
    /// privileges). The whole schema is created only by the companion script Scripts/ApplyPlatformClinicFees.sql.
    /// Up() verifies that the complete FR-075 schema and its security objects are present, and fails closed
    /// otherwise; only then may EF record the migration. Down() refuses while any FR-075 object exists: run
    /// Scripts/RollbackPlatformClinicFees.sql first.
    /// DatabaseMigrationRunner.TargetMigration is deliberately not moved to this migration.
    /// </summary>
    public partial class AddPlatformClinicFees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $fr075_guard$
                DECLARE
                    problems text := '';
                    expected record;
                    client_role text;
                    privilege text;
                    matches boolean;
                BEGIN
                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('Clinics', 'BillingStartMonth', 'date', 'NO'),
                            ('Payments', 'ClinicPlatformFeeID', 'uuid', 'YES'),
                            ('ClinicPlatformFees', 'ScheduleID', 'uuid', 'NO'),
                            ('ClinicPlatformFees', 'DueDate', 'date', 'NO'),
                            ('ClinicPlatformFees', 'CreatedAt', 'timestamp with time zone', 'NO'),
                            ('ClinicPlatformFees', 'UpdatedAt', 'timestamp with time zone', 'NO'),
                            ('ClinicPlatformFees', 'PaidAt', 'timestamp with time zone', 'YES'),
                            ('ClinicPlatformFees', 'PaidByUserID', 'uuid', 'YES'),
                            ('ClinicPlatformFees', 'WaivedAt', 'timestamp with time zone', 'YES'),
                            ('ClinicPlatformFees', 'WaivedByUserID', 'uuid', 'YES'),
                            ('ClinicPlatformFees', 'WaiverReason', 'character varying', 'YES'),
                            ('PlatformFeeSchedules', 'ScheduleID', 'uuid', 'NO'),
                            ('PlatformFeeSchedules', 'Amount', 'numeric', 'NO'),
                            ('PlatformFeeSchedules', 'Currency', 'character', 'NO'),
                            ('PlatformFeeSchedules', 'EffectiveMonth', 'date', 'NO'),
                            ('PlatformFeeSchedules', 'CreatedByUserID', 'uuid', 'NO'),
                            ('PlatformFeeSchedules', 'CreatedAt', 'timestamp with time zone', 'NO')
                        ) AS item(table_name, column_name, data_type, is_nullable)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM information_schema.columns AS c
                            WHERE c.table_schema = 'public' AND c.table_name = expected.table_name
                              AND c.column_name = expected.column_name AND c.data_type = expected.data_type
                              AND c.is_nullable = expected.is_nullable
                        ) THEN
                            problems := problems || format('column %s.%s; ', expected.table_name, expected.column_name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('PK_PlatformFeeSchedules', 'public."PlatformFeeSchedules"'),
                            ('CK_PlatformFeeSchedules_Amount', 'public."PlatformFeeSchedules"'),
                            ('CK_PlatformFeeSchedules_Currency', 'public."PlatformFeeSchedules"'),
                            ('CK_PlatformFeeSchedules_EffectiveMonth', 'public."PlatformFeeSchedules"'),
                            ('FK_PlatformFeeSchedules_Users_CreatedByUserID', 'public."PlatformFeeSchedules"'),
                            ('CK_Clinics_BillingStartMonth', 'public."Clinics"'),
                            ('FK_ClinicPlatformFees_PlatformFeeSchedules_ScheduleID', 'public."ClinicPlatformFees"'),
                            ('FK_ClinicPlatformFees_Users_PaidByUserID', 'public."ClinicPlatformFees"'),
                            ('FK_ClinicPlatformFees_Users_WaivedByUserID', 'public."ClinicPlatformFees"'),
                            ('CK_ClinicPlatformFees_Period', 'public."ClinicPlatformFees"'),
                            ('CK_ClinicPlatformFees_DueDate', 'public."ClinicPlatformFees"'),
                            ('CK_ClinicPlatformFees_Currency', 'public."ClinicPlatformFees"'),
                            ('CK_ClinicPlatformFees_StatusShape', 'public."ClinicPlatformFees"'),
                            ('EX_ClinicPlatformFees_NoOverlap', 'public."ClinicPlatformFees"'),
                            ('FK_Payments_ClinicPlatformFees_ClinicPlatformFeeID', 'public."Payments"'),
                            ('CK_Payments_PurposeTarget', 'public."Payments"')
                        ) AS item(name, relation)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_constraint
                            WHERE conname = expected.name AND conrelid = to_regclass(expected.relation) AND convalidated
                        ) THEN
                            problems := problems || format('constraint %s; ', expected.name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES ('UX_ClinicPlatformFees_PaymentID'), ('IX_ClinicPlatformFees_ClinicID_PeriodStart'),
                            ('IX_Payments_ClinicPlatformFeeID'), ('UX_Payments_OnePendingFeeAttempt'),
                            ('UX_Payments_OneSucceededFeePayment'), ('IX_PlatformFeeSchedules_EffectiveMonth_CreatedAt')) AS item(name)
                    LOOP
                        IF to_regclass(format('public.%I', expected.name)) IS NULL THEN
                            problems := problems || format('index %s; ', expected.name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES
                            ('platform_fee_schedules_append_only', 'public."PlatformFeeSchedules"', 'public.protect_platform_fee_schedule()'),
                            ('platform_fee_schedules_no_truncate', 'public."PlatformFeeSchedules"', 'public.protect_platform_fee_schedule()'),
                            ('clinics_protect_billing_start', 'public."Clinics"', 'public.protect_clinic_billing_start()'),
                            ('clinic_platform_fees_protect', 'public."ClinicPlatformFees"', 'public.protect_clinic_platform_fee()'),
                            ('clinic_platform_fees_no_truncate', 'public."ClinicPlatformFees"', 'public.protect_clinic_platform_fee()'),
                            ('payments_protect_write_platform_fee', 'public."Payments"', 'public.protect_platform_fee_payment()'),
                            ('payments_protect_write', 'public."Payments"', 'public.protect_payment_write()')
                        ) AS item(name, relation, function_signature)
                    LOOP
                        IF to_regclass(expected.relation) IS NULL OR to_regprocedure(expected.function_signature) IS NULL
                           OR NOT EXISTS (
                               SELECT 1 FROM pg_trigger
                               WHERE tgname = expected.name AND tgrelid = to_regclass(expected.relation)
                                 AND tgfoid = to_regprocedure(expected.function_signature) AND tgenabled = 'O' AND NOT tgisinternal
                           ) THEN
                            problems := problems || format('trigger %s; ', expected.name);
                        END IF;
                    END LOOP;

                    FOR expected IN
                        SELECT * FROM (VALUES ('protect_platform_fee_schedule'), ('protect_clinic_billing_start'),
                            ('protect_clinic_platform_fee'), ('protect_platform_fee_payment')) AS item(name)
                    LOOP
                        IF NOT EXISTS (
                            SELECT 1 FROM pg_proc
                            WHERE pronamespace = 'public'::regnamespace AND proname = expected.name
                              AND prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
                        ) THEN
                            problems := problems || format('function %s; ', expected.name);
                        END IF;
                    END LOOP;

                    -- Privileges and policies, only once every object exists (has_*_privilege raises on a missing one).
                    IF problems = '' THEN
                        IF NOT (SELECT relrowsecurity FROM pg_class WHERE oid = 'public."PlatformFeeSchedules"'::regclass)
                           OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."PlatformFeeSchedules"'::regclass)
                           OR NOT (SELECT relrowsecurity FROM pg_class WHERE oid = 'public."ClinicPlatformFees"'::regclass)
                           OR (SELECT count(*) FROM pg_policy WHERE polrelid = 'public."ClinicPlatformFees"'::regclass
                                 AND polname = 'clinic_fees_access' AND polcmd = 'r') <> 1
                           OR (SELECT count(*) FROM pg_policy WHERE polrelid = 'public."ClinicPlatformFees"'::regclass) <> 1 THEN
                            problems := problems || 'row-level security or policies; ';
                        END IF;
                        FOR client_role IN
                            SELECT rolname FROM pg_roles
                            WHERE rolname IN ('anon', 'authenticated', 'service_role', 'smartnutrition_api', 'smartnutrition_trusted')
                        LOOP
                            FOREACH privilege IN ARRAY ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN'] LOOP
                                IF has_table_privilege(client_role, 'public."PlatformFeeSchedules"', privilege)
                                   <> (client_role = 'smartnutrition_trusted' AND privilege IN ('SELECT', 'INSERT')) THEN
                                    problems := problems || format('%s %s on PlatformFeeSchedules; ', client_role, privilege);
                                END IF;
                                IF has_table_privilege(client_role, 'public."ClinicPlatformFees"', privilege)
                                   <> ((client_role = 'authenticated' AND privilege = 'SELECT')
                                       OR (client_role = 'smartnutrition_trusted' AND privilege IN ('SELECT', 'INSERT', 'UPDATE'))) THEN
                                    problems := problems || format('%s %s on ClinicPlatformFees; ', client_role, privilege);
                                END IF;
                            END LOOP;
                            IF EXISTS (
                                SELECT 1 FROM unnest(ARRAY['public.platform_fee_current_month()', 'public.platform_fee_pricing_lock()',
                                    'public.protect_platform_fee_schedule()', 'public.protect_clinic_billing_start()',
                                    'public.protect_clinic_platform_fee()', 'public.protect_platform_fee_payment()']) AS fn(signature)
                                WHERE to_regprocedure(fn.signature) IS NULL
                                   OR has_function_privilege(client_role, fn.signature, 'EXECUTE')
                            ) THEN
                                problems := problems || format('%s can execute an FR-075 function, or one is missing; ', client_role);
                            END IF;
                        END LOOP;

                        -- CK_Payments_PurposeTarget, compared through PostgreSQL's deparser against a scratch copy
                        -- (NOT VALID, so no row is scanned) that is dropped again inside this transaction.
                        ALTER TABLE public."Payments" ADD CONSTRAINT fr075_expected_purpose_target CHECK (
                            ("Purpose" = 'AppointmentDeposit' AND "AppointmentID" IS NOT NULL AND "SubscriptionID" IS NULL AND "ClinicID" IS NULL AND "ClinicPlatformFeeID" IS NULL)
                            OR ("Purpose" = 'Subscription' AND "SubscriptionID" IS NOT NULL AND "AppointmentID" IS NULL AND "ClinicID" IS NULL AND "ClinicPlatformFeeID" IS NULL)
                            OR ("Purpose" = 'ClinicPlatformFee' AND "ClinicID" IS NOT NULL AND "ClinicPlatformFeeID" IS NOT NULL AND "AppointmentID" IS NULL AND "SubscriptionID" IS NULL)
                        ) NOT VALID;
                        SELECT count(*) = 1 INTO matches
                        FROM pg_constraint AS live
                        JOIN pg_constraint AS scratch ON scratch.conrelid = live.conrelid AND scratch.conname = 'fr075_expected_purpose_target'
                        WHERE live.conrelid = 'public."Payments"'::regclass AND live.conname = 'CK_Payments_PurposeTarget'
                          AND pg_get_expr(live.conbin, live.conrelid) = pg_get_expr(scratch.conbin, scratch.conrelid);
                        ALTER TABLE public."Payments" DROP CONSTRAINT fr075_expected_purpose_target;
                        IF NOT matches THEN
                            problems := problems || 'CK_Payments_PurposeTarget is not the FR-075 definition; ';
                        END IF;
                    END IF;

                    IF problems <> '' THEN
                        RAISE EXCEPTION 'fr075: the FR-075 schema is missing or incomplete (%). Apply Scripts/ApplyPlatformClinicFees.sql first; this migration performs no DDL.', problems;
                    END IF;
                END
                $fr075_guard$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $rollback_guard$
                BEGIN
                    IF to_regclass('public."PlatformFeeSchedules"') IS NOT NULL
                    OR EXISTS (
                        SELECT 1 FROM information_schema.columns
                        WHERE table_schema = 'public'
                          AND ((table_name = 'Payments' AND column_name = 'ClinicPlatformFeeID')
                            OR (table_name = 'Clinics' AND column_name = 'BillingStartMonth')
                            OR (table_name = 'ClinicPlatformFees' AND column_name IN ('ScheduleID', 'DueDate', 'PaidAt', 'WaivedAt')))
                    )
                    OR EXISTS (
                        SELECT 1 FROM pg_trigger
                        WHERE NOT tgisinternal
                          AND tgname IN ('payments_protect_write_platform_fee', 'clinic_platform_fees_protect',
                                         'clinic_platform_fees_no_truncate', 'clinics_protect_billing_start')
                    )
                    OR to_regprocedure('public.protect_clinic_platform_fee()') IS NOT NULL
                    OR to_regprocedure('public.protect_platform_fee_payment()') IS NOT NULL THEN
                        RAISE EXCEPTION 'fr075 rollback refused: FR-075 objects are installed; run Scripts/RollbackPlatformClinicFees.sql instead (it requires explicit confirmation before discarding fee records)';
                    END IF;
                END
                $rollback_guard$;
                """);
        }
    }
}
