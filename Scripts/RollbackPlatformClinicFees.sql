-- Rollback of FR-075 Platform Clinic Fee (Scripts/ApplyPlatformClinicFees.sql).
-- Docs/implementation/platform-clinic-fee-fr075.md
--
-- Isolated project oyfkgluxjnflnppkijyb only. Stop the API and the hold sweeper first (refused while any
-- session of smartnutrition_trusted or smartnutrition_api is connected), run as the database owner with
-- psql -v ON_ERROR_STOP=1, then start an API build from before FR-075. One transaction: all or nothing.
--
-- DESTRUCTIVE when FR-075 data exists. It permanently deletes:
--   - every PlatformFeeSchedules row (the price history and who configured it);
--   - every ClinicPlatformFees row created since FR-075 (the table was empty before it), including Paid and
--     Waived records with their payment and waiver details;
--   - every Payments row with Purpose ClinicPlatformFee (simulated fee payments and their receipts); their
--     PaymentCallbackEvents rows keep their history with PaymentID set to NULL (ON DELETE SET NULL) and their
--     PaymentConfirmationEmails rows are deleted with them (ON DELETE CASCADE);
--   - Clinics."BillingStartMonth" for every clinic.
-- It refuses to delete anything unless the owner confirms in the same session first:
--   SET smartnutrition.fr075_rollback_confirm = 'discard-platform-fee-records';
-- With no FR-075 data, no confirmation is needed.
--
-- What it restores:
--   - CK_Payments_PurposeTarget to the pre-FR-075 definition; Payments."ClinicPlatformFeeID", its foreign key
--     and its three indexes removed;
--   - ClinicPlatformFees to its pre-FR-075 columns, constraints and indexes (the existing unique (ClinicID,
--     PeriodStart) index, EX_ClinicPlatformFees_NoOverlap and clinic_fees_access are kept), and its exact
--     pre-FR-075 access list. This includes INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER and MAINTAIN
--     for authenticated and TRUNCATE, REFERENCES, TRIGGER and MAINTAIN for service_role. Row-level security
--     still blocks client writes, but TRUNCATE is not subject to it.
--   - the FR-075 triggers and functions dropped; PlatformFeeSchedules dropped.
-- It does not change protect_payment_write, payments_access, clinic_fees_access or any FR-068 to FR-074 object,
-- and verifies that every other payment, clinic (minus the removed key), user, appointment and dietitian row is
-- unchanged.

BEGIN;

SET LOCAL lock_timeout = '10s';

DO $api_stopped$
DECLARE
    api_sessions bigint;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid()
      AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr075 rollback: % sessions of the API logins are connected; stop the API and the hold sweeper first; nothing changed',
            api_sessions;
    END IF;
END
$api_stopped$;

-- Same lock order as the apply script.
LOCK TABLE public."Payments", public."ClinicPlatformFees", public."Clinics" IN ACCESS EXCLUSIVE MODE;
LOCK TABLE public."Users" IN SHARE ROW EXCLUSIVE MODE;
LOCK TABLE public."Appointments", public."Dietitians" IN SHARE MODE;
LOCK TABLE public."PaymentCallbackEvents", public."PaymentConfirmationEmails" IN ROW EXCLUSIVE MODE;
DO $lock_schedules$
BEGIN
    IF to_regclass('public."PlatformFeeSchedules"') IS NOT NULL THEN
        LOCK TABLE public."PlatformFeeSchedules" IN ACCESS EXCLUSIVE MODE;
    END IF;
END
$lock_schedules$;

CREATE TEMP TABLE fr075_rollback_before ON COMMIT DROP AS
SELECT
    EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Payments' AND column_name = 'ClinicPlatformFeeID'
    ) AS payment_column_present,
    (SELECT count(*) FROM public."Payments" WHERE "Purpose" = 'ClinicPlatformFee') AS fee_payment_count,
    (SELECT count(*) FROM public."Payments" WHERE "Purpose" <> 'ClinicPlatformFee') AS other_payment_count,
    (SELECT md5(coalesce(string_agg((to_jsonb(p) - 'ClinicPlatformFeeID')::text, ',' ORDER BY p."PaymentID"), ''))
     FROM public."Payments" AS p WHERE p."Purpose" <> 'ClinicPlatformFee') AS other_payment_hash,
    (SELECT count(*) FROM public."ClinicPlatformFees") AS fee_count,
    (SELECT md5(coalesce(string_agg((to_jsonb(c) - 'BillingStartMonth')::text, ',' ORDER BY c."ClinicID"), ''))
     FROM public."Clinics" AS c) AS clinic_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) AS user_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(a)::text, ',' ORDER BY a."AppointmentID"), '')) FROM public."Appointments" AS a) AS appointment_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d."DietitianID"), '')) FROM public."Dietitians" AS d) AS dietitian_hash;

DO $guard$
DECLARE
    before_row record;
    schedule_count bigint := 0;
BEGIN
    SELECT * INTO before_row FROM fr075_rollback_before;
    IF to_regclass('public."PlatformFeeSchedules"') IS NOT NULL THEN
        SELECT count(*) INTO schedule_count FROM public."PlatformFeeSchedules";
    END IF;
    IF (before_row.fee_count > 0 OR before_row.fee_payment_count > 0 OR schedule_count > 0)
       AND current_setting('smartnutrition.fr075_rollback_confirm', true) IS DISTINCT FROM 'discard-platform-fee-records' THEN
        RAISE EXCEPTION 'fr075 rollback: % fee schedules, % fee records and % fee payments would be permanently deleted; set smartnutrition.fr075_rollback_confirm = ''discard-platform-fee-records'' to confirm; nothing changed',
            schedule_count, before_row.fee_count, before_row.fee_payment_count;
    END IF;
    RAISE NOTICE 'fr075 rollback: removing % fee schedules, % fee records and % fee payments',
        schedule_count, before_row.fee_count, before_row.fee_payment_count;
END
$guard$;

-- 1. Triggers first, so the records can be removed.
DROP TRIGGER IF EXISTS payments_protect_write_platform_fee ON public."Payments";
DROP TRIGGER IF EXISTS clinic_platform_fees_protect ON public."ClinicPlatformFees";
DROP TRIGGER IF EXISTS clinic_platform_fees_no_truncate ON public."ClinicPlatformFees";
DROP TRIGGER IF EXISTS clinics_protect_billing_start ON public."Clinics";
DO $drop_schedule_triggers$
BEGIN
    IF to_regclass('public."PlatformFeeSchedules"') IS NOT NULL THEN
        DROP TRIGGER IF EXISTS platform_fee_schedules_append_only ON public."PlatformFeeSchedules";
        DROP TRIGGER IF EXISTS platform_fee_schedules_no_truncate ON public."PlatformFeeSchedules";
    END IF;
END
$drop_schedule_triggers$;

-- 2. Records. The FR-069 trigger payments_protect_write accepts writes only from the trusted backend, so it
-- is disabled for this one DELETE of fee payments and enabled again immediately, inside this transaction and
-- under the ACCESS EXCLUSIVE lock (no other session can write Payments meanwhile). Foreign-key triggers stay
-- active. The verification below checks that it is enabled again.
UPDATE public."ClinicPlatformFees" SET "PaymentID" = NULL WHERE "PaymentID" IS NOT NULL;
ALTER TABLE public."Payments" DISABLE TRIGGER payments_protect_write;
DELETE FROM public."Payments" WHERE "Purpose" = 'ClinicPlatformFee';
ALTER TABLE public."Payments" ENABLE TRIGGER payments_protect_write;
DELETE FROM public."ClinicPlatformFees";

-- 3. Payments.
ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_PurposeTarget";
ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_PurposeTarget" CHECK (
    ("Purpose" = 'AppointmentDeposit' AND "AppointmentID" IS NOT NULL AND "SubscriptionID" IS NULL AND "ClinicID" IS NULL)
    OR ("Purpose" = 'Subscription' AND "SubscriptionID" IS NOT NULL AND "AppointmentID" IS NULL AND "ClinicID" IS NULL)
    OR ("Purpose" = 'ClinicPlatformFee' AND "ClinicID" IS NOT NULL AND "AppointmentID" IS NULL AND "SubscriptionID" IS NULL));
DROP INDEX IF EXISTS public."UX_Payments_OneSucceededFeePayment";
DROP INDEX IF EXISTS public."UX_Payments_OnePendingFeeAttempt";
DROP INDEX IF EXISTS public."IX_Payments_ClinicPlatformFeeID";
ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "FK_Payments_ClinicPlatformFees_ClinicPlatformFeeID";
ALTER TABLE public."Payments" DROP COLUMN IF EXISTS "ClinicPlatformFeeID";

-- 4. Fee records back to the pre-FR-075 shape.
DROP INDEX IF EXISTS public."UX_ClinicPlatformFees_PaymentID";
DROP INDEX IF EXISTS public."IX_ClinicPlatformFees_ScheduleID";
DROP INDEX IF EXISTS public."IX_ClinicPlatformFees_PaidByUserID";
DROP INDEX IF EXISTS public."IX_ClinicPlatformFees_WaivedByUserID";
DROP INDEX IF EXISTS public."IX_ClinicPlatformFees_PeriodStart_Status";
ALTER TABLE public."ClinicPlatformFees"
    DROP CONSTRAINT IF EXISTS "FK_ClinicPlatformFees_PlatformFeeSchedules_ScheduleID",
    DROP CONSTRAINT IF EXISTS "FK_ClinicPlatformFees_Users_PaidByUserID",
    DROP CONSTRAINT IF EXISTS "FK_ClinicPlatformFees_Users_WaivedByUserID",
    DROP CONSTRAINT IF EXISTS "CK_ClinicPlatformFees_Period",
    DROP CONSTRAINT IF EXISTS "CK_ClinicPlatformFees_DueDate",
    DROP CONSTRAINT IF EXISTS "CK_ClinicPlatformFees_Currency",
    DROP CONSTRAINT IF EXISTS "CK_ClinicPlatformFees_StatusShape";
ALTER TABLE public."ClinicPlatformFees"
    DROP COLUMN IF EXISTS "ScheduleID",
    DROP COLUMN IF EXISTS "DueDate",
    DROP COLUMN IF EXISTS "CreatedAt",
    DROP COLUMN IF EXISTS "UpdatedAt",
    DROP COLUMN IF EXISTS "PaidAt",
    DROP COLUMN IF EXISTS "PaidByUserID",
    DROP COLUMN IF EXISTS "WaivedAt",
    DROP COLUMN IF EXISTS "WaivedByUserID",
    DROP COLUMN IF EXISTS "WaiverReason";
REVOKE ALL ON TABLE public."ClinicPlatformFees" FROM PUBLIC, anon, authenticated, service_role, smartnutrition_api, smartnutrition_trusted;
GRANT SELECT, INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN ON TABLE public."ClinicPlatformFees" TO authenticated;
GRANT TRUNCATE, REFERENCES, TRIGGER, MAINTAIN ON TABLE public."ClinicPlatformFees" TO service_role;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public."ClinicPlatformFees" TO smartnutrition_trusted;

-- 5. Price history and billing start.
DROP TABLE IF EXISTS public."PlatformFeeSchedules";
ALTER TABLE public."Clinics" DROP CONSTRAINT IF EXISTS "CK_Clinics_BillingStartMonth";
ALTER TABLE public."Clinics" DROP COLUMN IF EXISTS "BillingStartMonth";

-- 6. Functions.
DROP FUNCTION IF EXISTS public.protect_platform_fee_payment();
DROP FUNCTION IF EXISTS public.protect_clinic_platform_fee();
DROP FUNCTION IF EXISTS public.protect_clinic_billing_start();
DROP FUNCTION IF EXISTS public.protect_platform_fee_schedule();
DROP FUNCTION IF EXISTS public.platform_fee_pricing_lock();
DROP FUNCTION IF EXISTS public.platform_fee_current_month();

-- 7. Verification.
DO $verify$
DECLARE
    before_row record;
    problems text := '';
BEGIN
    SELECT * INTO before_row FROM fr075_rollback_before;
    IF (SELECT count(*) FROM public."Payments") <> before_row.other_payment_count
       OR (SELECT md5(coalesce(string_agg(to_jsonb(p)::text, ',' ORDER BY p."PaymentID"), '')) FROM public."Payments" AS p)
          <> before_row.other_payment_hash THEN
        problems := problems || 'other payments changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(c)::text, ',' ORDER BY c."ClinicID"), '')) FROM public."Clinics" AS c) <> before_row.clinic_hash
       OR (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) <> before_row.user_hash
       OR (SELECT md5(coalesce(string_agg(to_jsonb(a)::text, ',' ORDER BY a."AppointmentID"), '')) FROM public."Appointments" AS a) <> before_row.appointment_hash
       OR (SELECT md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d."DietitianID"), '')) FROM public."Dietitians" AS d) <> before_row.dietitian_hash THEN
        problems := problems || 'clinics, users, appointments or dietitians changed; ';
    END IF;
    IF EXISTS (SELECT 1 FROM public."ClinicPlatformFees") THEN
        problems := problems || 'fee records remain; ';
    END IF;
    IF to_regclass('public."PlatformFeeSchedules"') IS NOT NULL
       OR EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public'
                  AND ((table_name = 'Payments' AND column_name = 'ClinicPlatformFeeID')
                    OR (table_name = 'Clinics' AND column_name = 'BillingStartMonth')
                    OR (table_name = 'ClinicPlatformFees' AND column_name NOT IN
                        ('FeeID', 'ClinicID', 'PeriodStart', 'PeriodEnd', 'Amount', 'Currency', 'Status', 'PaymentID'))))
       OR EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN
                  ('protect_platform_fee_payment', 'protect_clinic_platform_fee', 'protect_clinic_billing_start',
                   'protect_platform_fee_schedule', 'platform_fee_pricing_lock', 'platform_fee_current_month'))
       OR EXISTS (SELECT 1 FROM pg_trigger WHERE NOT tgisinternal AND tgname IN
                  ('payments_protect_write_platform_fee', 'clinic_platform_fees_protect', 'clinic_platform_fees_no_truncate',
                   'clinics_protect_billing_start')) THEN
        problems := problems || 'FR-075 objects remain; ';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'EX_ClinicPlatformFees_NoOverlap')
       OR NOT EXISTS (SELECT 1 FROM pg_policy WHERE polname = 'clinic_fees_access' AND polrelid = 'public."ClinicPlatformFees"'::regclass)
       OR to_regclass('public."IX_ClinicPlatformFees_ClinicID_PeriodStart"') IS NULL
       OR NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'payments_protect_write' AND tgrelid = 'public."Payments"'::regclass
                      AND tgfoid = 'public.protect_payment_write()'::regprocedure AND tgenabled = 'O' AND NOT tgisinternal) THEN
        problems := problems || 'pre-FR-075 objects missing; ';
    END IF;
    IF (SELECT relacl::text FROM pg_class WHERE oid = 'public."ClinicPlatformFees"'::regclass) IS DISTINCT FROM
       '{postgres=arwdDxtm/postgres,authenticated=arwdDxtm/postgres,service_role=Dxtm/postgres,smartnutrition_trusted=arwd/postgres}' THEN
        problems := problems || 'ClinicPlatformFees privileges not restored; ';
    END IF;
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr075 rollback: verification failed: %', problems;
    END IF;
    RAISE NOTICE 'fr075 rollback: complete and verified';
END
$verify$;

COMMIT;
