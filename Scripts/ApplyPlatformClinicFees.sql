-- FR-075 Platform Clinic Fee (BR-077 to BR-094, approved 2026-12-16).
-- Docs/implementation/platform-clinic-fee-fr075.md
--
-- Deployment order (isolated project oyfkgluxjnflnppkijyb only, never the shared or production project):
--   1. Stop the API and the hold sweeper. This script refuses while any session of smartnutrition_trusted
--      or smartnutrition_api is connected.
--   2. Run this script once as the database owner (postgres) with psql -v ON_ERROR_STOP=1. It is one
--      transaction: either everything below is applied, or nothing is.
--   3. Start the FR-075 API build. Earlier API builds must not run against this schema, and this API build
--      must not run without it (its EF model reads the new columns).
-- Re-running the script after a successful application changes nothing and passes its checks again.
--
-- Preconditions (checked first; on any failure nothing is changed):
--   - FR-069 (protect_payment_write, payments_protect_write, Payments.AttemptExpiresAt, Payments.RecordLostAt)
--     and FR-073 (public.session_actor_user_id(), Appointments.ClinicID) are applied;
--   - public.is_admin(), public.is_trusted_backend(), auth.uid() and the btree_gist extension exist;
--   - CK_Payments_PurposeTarget and the clinic_fees_access policy are exactly the pre-FR-075 definitions
--     (compared by PostgreSQL's own deparser against scratch copies created and dropped in this transaction);
--   - on the first application: no ClinicPlatformFees row and no ClinicPlatformFee payment exists.
--
-- What it does:
--   1. PlatformFeeSchedules: append-only price history (amount, USD, effective billing month, the configuring
--      System Administrator, creation time). Row-level security on, no policies, no client privileges.
--   2. Clinics."BillingStartMonth" (date, first day of a month). Existing clinics get the month this script
--      is applied in, Asia/Beirut (BR-081, go-live month). Clinics created later get the following month,
--      set by the database whatever the caller sends. It never changes afterwards.
--   3. ClinicPlatformFees gains ScheduleID, DueDate, CreatedAt, UpdatedAt, PaidAt, PaidByUserID, WaivedAt,
--      WaivedByUserID and WaiverReason, with shape constraints: a calendar-month period, due on the 10th,
--      USD only, and status fields consistent with Due, Paid or Waived. The existing unique (ClinicID,
--      PeriodStart) index and EX_ClinicPlatformFees_NoOverlap stay. Overdue is never stored.
--   4. Payments."ClinicPlatformFeeID" (FK, RESTRICT), CK_Payments_PurposeTarget replaced so that a
--      ClinicPlatformFee payment names its fee and no other purpose does, at most one Pending attempt and at
--      most one Succeeded payment per fee.
--   5. Trigger functions (SECURITY DEFINER, fixed search_path, EXECUTE revoked from PUBLIC and every client
--      and API role):
--        protect_platform_fee_schedule  PlatformFeeSchedules: INSERT only from the trusted backend with a
--          declared actor whose stored role is Admin; the effective month must be a future month (the very
--          first price ever may start in the current month) and no fee may already exist for it or later.
--          UPDATE, DELETE and TRUNCATE refused.
--        protect_clinic_billing_start   Clinics: sets BillingStartMonth on INSERT, refuses any change.
--        protect_clinic_platform_fee    ClinicPlatformFees: writes only from the trusted backend. INSERT only
--          as Due, never before the clinic's billing start or for a future month, with exactly the amount,
--          currency and schedule of the price in effect. Amount, currency, period, due date, schedule and
--          creation time never change. Due -> Paid only with a linked, verified, Succeeded payment of the
--          same amount and currency; Due -> Waived only by a declared actor whose stored role is Admin, with
--          a reason, and never while a payment attempt is Pending. Paid and Waived fees never change.
--          DELETE and TRUNCATE refused.
--        protect_platform_fee_payment   Payments (fires after payments_protect_write, which is unchanged):
--          a fee payment starts Pending, from the trusted backend, by the clinic's manager (stored role
--          ClinicAdmin), for a Due fee of the same clinic, with the fee's own amount and currency. Its
--          details never change; Succeeded only while the fee is still Due and after provider verification;
--          never Refunded (BR-089); unresolved or Succeeded fee payments are never deleted.
--   6. Privileges: ClinicPlatformFees keeps SELECT for authenticated under the unchanged clinic_fees_access
--      policy; INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER and MAINTAIN are revoked from PUBLIC, anon,
--      authenticated, service_role and smartnutrition_api; smartnutrition_trusted keeps SELECT, INSERT and
--      UPDATE (no DELETE). PlatformFeeSchedules: SELECT and INSERT for smartnutrition_trusted only.
--   7. Verifies the result: objects, triggers, functions, privileges, policy, and that every existing
--      payment (whole rows minus the new key), clinic (minus the new key), user, appointment, dietitian and
--      callback-event row is unchanged.
-- It does not change protect_payment_write, payments_access, clinic_fees_access, any FR-068 to FR-074
-- object, or __EFMigrationsHistory. No price, fee or payment row is created.
-- Rollback: Scripts/RollbackPlatformClinicFees.sql (discards fee schedules, fee records and fee payments).

BEGIN;

-- Fail instead of waiting if any lock below is held by another session.
SET LOCAL lock_timeout = '10s';

-- 0a. The API and the hold sweeper must be stopped.
DO $api_stopped$
DECLARE
    api_sessions bigint;
BEGIN
    SELECT count(*) INTO api_sessions
    FROM pg_stat_activity
    WHERE pid <> pg_backend_pid()
      AND usename IN ('smartnutrition_trusted', 'smartnutrition_api');
    IF api_sessions > 0 THEN
        RAISE EXCEPTION 'fr075: % sessions of the API logins are connected; stop the API and the hold sweeper first; nothing changed',
            api_sessions;
    END IF;
END
$api_stopped$;

-- 0b. Locks, always in this order (the rollback script uses the same order).
LOCK TABLE public."Payments", public."ClinicPlatformFees", public."Clinics" IN ACCESS EXCLUSIVE MODE;
LOCK TABLE public."Users" IN SHARE ROW EXCLUSIVE MODE;
LOCK TABLE public."Appointments", public."Dietitians", public."PaymentCallbackEvents" IN SHARE MODE;
DO $lock_schedules$
BEGIN
    IF to_regclass('public."PlatformFeeSchedules"') IS NOT NULL THEN
        LOCK TABLE public."PlatformFeeSchedules" IN ACCESS EXCLUSIVE MODE;
    END IF;
END
$lock_schedules$;

-- Fingerprints of everything that must not change, computed under the locks before any change. Whole rows
-- as JSON ordered by primary key; the FR-075 keys are removed before and after.
CREATE TEMP TABLE fr075_before ON COMMIT DROP AS
SELECT
    (SELECT count(*) FROM public."Payments") AS payment_count,
    (SELECT md5(coalesce(string_agg((to_jsonb(p) - 'ClinicPlatformFeeID')::text, ',' ORDER BY p."PaymentID"), ''))
     FROM public."Payments" AS p) AS payment_hash,
    (SELECT count(*) FROM public."Clinics") AS clinic_count,
    (SELECT md5(coalesce(string_agg((to_jsonb(c) - 'BillingStartMonth')::text, ',' ORDER BY c."ClinicID"), ''))
     FROM public."Clinics" AS c) AS clinic_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) AS user_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(a)::text, ',' ORDER BY a."AppointmentID"), '')) FROM public."Appointments" AS a) AS appointment_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d."DietitianID"), '')) FROM public."Dietitians" AS d) AS dietitian_hash,
    (SELECT md5(coalesce(string_agg(to_jsonb(e)::text, ',' ORDER BY e."CallbackEventID"), '')) FROM public."PaymentCallbackEvents" AS e) AS callback_hash,
    (SELECT count(*) FROM public."ClinicPlatformFees") AS fee_count,
    (SELECT count(*) FROM public."Payments" WHERE "Purpose" = 'ClinicPlatformFee') AS fee_payment_count,
    (SELECT relacl::text FROM pg_class WHERE oid = 'public."ClinicPlatformFees"'::regclass) AS fee_acl,
    NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Clinics' AND column_name = 'BillingStartMonth'
    ) AS first_application,
    date_trunc('month', now() AT TIME ZONE 'Asia/Beirut')::date AS go_live_month;

-- The definitions this script checks ('base' = pre-FR-075) and installs ('fr075'). Every comparison and the
-- constraint creation below use this one table.
CREATE TEMP TABLE fr075_definitions (
    object_name name NOT NULL,
    relation regclass NOT NULL,
    version text NOT NULL,
    definition_sql text NOT NULL,
    PRIMARY KEY (object_name, version)
) ON COMMIT DROP;

INSERT INTO fr075_definitions (object_name, relation, version, definition_sql) VALUES
('CK_Payments_PurposeTarget', 'public."Payments"', 'base', $base_purpose_target$
    ("Purpose" = 'AppointmentDeposit' AND "AppointmentID" IS NOT NULL AND "SubscriptionID" IS NULL AND "ClinicID" IS NULL)
    OR ("Purpose" = 'Subscription' AND "SubscriptionID" IS NOT NULL AND "AppointmentID" IS NULL AND "ClinicID" IS NULL)
    OR ("Purpose" = 'ClinicPlatformFee' AND "ClinicID" IS NOT NULL AND "AppointmentID" IS NULL AND "SubscriptionID" IS NULL)
$base_purpose_target$),
('CK_Payments_PurposeTarget', 'public."Payments"', 'fr075', $fr075_purpose_target$
    ("Purpose" = 'AppointmentDeposit' AND "AppointmentID" IS NOT NULL AND "SubscriptionID" IS NULL AND "ClinicID" IS NULL AND "ClinicPlatformFeeID" IS NULL)
    OR ("Purpose" = 'Subscription' AND "SubscriptionID" IS NOT NULL AND "AppointmentID" IS NULL AND "ClinicID" IS NULL AND "ClinicPlatformFeeID" IS NULL)
    OR ("Purpose" = 'ClinicPlatformFee' AND "ClinicID" IS NOT NULL AND "ClinicPlatformFeeID" IS NOT NULL AND "AppointmentID" IS NULL AND "SubscriptionID" IS NULL)
$fr075_purpose_target$),
('clinic_fees_access', 'public."ClinicPlatformFees"', 'base', $base_clinic_fees_access$
    public.is_admin()
    OR EXISTS (
        SELECT 1
        FROM public."Clinics" AS clinic
        WHERE clinic."ClinicID" = public."ClinicPlatformFees"."ClinicID"
          AND clinic."ManagerUserID" = auth.uid()
    )
$base_clinic_fees_access$);

-- True when the live CHECK constraint is exactly the given definition, as PostgreSQL deparses both. The
-- scratch copy is added NOT VALID (no row is scanned) and dropped again at once.
CREATE FUNCTION pg_temp.fr075_check_matches(wanted_name name, wanted_version text)
RETURNS boolean
LANGUAGE plpgsql
AS $check_matches$
DECLARE
    definition record;
    scratch name := 'fr075_expected_check';
    matches boolean;
BEGIN
    SELECT * INTO STRICT definition FROM fr075_definitions WHERE object_name = wanted_name AND version = wanted_version;
    EXECUTE format('ALTER TABLE %s ADD CONSTRAINT %I CHECK (%s) NOT VALID', definition.relation, scratch, definition.definition_sql);
    SELECT count(*) = 1 INTO matches
    FROM pg_constraint AS live
    JOIN pg_constraint AS expected ON expected.conrelid = live.conrelid AND expected.conname = scratch
    WHERE live.conrelid = definition.relation::oid
      AND live.conname = wanted_name
      AND live.contype = 'c'
      AND live.convalidated
      AND pg_get_expr(live.conbin, live.conrelid) = pg_get_expr(expected.conbin, expected.conrelid);
    EXECUTE format('ALTER TABLE %s DROP CONSTRAINT %I', definition.relation, scratch);
    RETURN matches;
END
$check_matches$;

-- True when the live policy is exactly the given SELECT-to-authenticated definition (FR-073 method).
CREATE FUNCTION pg_temp.fr075_policy_matches(wanted_policy name, wanted_version text)
RETURNS boolean
LANGUAGE plpgsql
AS $policy_matches$
DECLARE
    definition record;
    scratch name := 'fr075_expected_' || wanted_policy;
    matches boolean;
BEGIN
    SELECT * INTO STRICT definition FROM fr075_definitions WHERE object_name = wanted_policy AND version = wanted_version;
    EXECUTE format('CREATE POLICY %I ON %s AS PERMISSIVE FOR SELECT TO authenticated USING (%s)',
        scratch, definition.relation, definition.definition_sql);
    SELECT count(*) = 1 INTO matches
    FROM pg_policy AS live
    JOIN pg_policy AS expected ON expected.polrelid = live.polrelid AND expected.polname = scratch
    WHERE live.polrelid = definition.relation::oid
      AND live.polname = wanted_policy
      AND live.polcmd = expected.polcmd
      AND live.polpermissive = expected.polpermissive
      AND live.polroles = expected.polroles
      AND pg_get_expr(live.polqual, live.polrelid) IS NOT DISTINCT FROM pg_get_expr(expected.polqual, expected.polrelid)
      AND pg_get_expr(live.polwithcheck, live.polrelid) IS NOT DISTINCT FROM pg_get_expr(expected.polwithcheck, expected.polrelid);
    EXECUTE format('DROP POLICY %I ON %s', scratch, definition.relation);
    RETURN matches;
END
$policy_matches$;

-- 0c. Pre-checks. Stop before changing anything if the database is not in the expected state.
DO $precheck$
DECLARE
    before_row record;
BEGIN
    SELECT * INTO before_row FROM fr075_before;

    IF NOT EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'btree_gist') THEN
        RAISE EXCEPTION 'fr075: extension btree_gist is missing; nothing changed';
    END IF;
    IF to_regprocedure('public.is_trusted_backend()') IS NULL OR to_regprocedure('public.is_admin()') IS NULL
       OR to_regprocedure('auth.uid()') IS NULL THEN
        RAISE EXCEPTION 'fr075: public.is_trusted_backend(), public.is_admin() or auth.uid() is missing; apply the base security script first';
    END IF;
    IF to_regprocedure('public.protect_payment_write()') IS NULL OR NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'payments_protect_write' AND tgrelid = 'public."Payments"'::regclass
          AND tgfoid = 'public.protect_payment_write()'::regprocedure AND tgenabled = 'O' AND NOT tgisinternal
    ) THEN
        RAISE EXCEPTION 'fr075: FR-069 trigger payments_protect_write is missing or disabled; nothing changed';
    END IF;
    IF (SELECT count(*) FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Payments'
          AND column_name IN ('AttemptExpiresAt', 'VerifiedAt', 'UpdatedAt', 'StatusReason', 'RecordLostAt', 'ReversalReference')) <> 6 THEN
        RAISE EXCEPTION 'fr075: FR-069 payment columns are missing; apply Scripts/ApplyPaymentAttempts.sql and Scripts/ApplyPaymentRecordLost.sql first';
    END IF;
    IF to_regprocedure('public.session_actor_user_id()') IS NULL OR NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Appointments' AND column_name = 'ClinicID'
    ) THEN
        RAISE EXCEPTION 'fr075: FR-073 is not applied; apply Scripts/ApplyAppointmentClinicOwnership.sql first';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'EX_ClinicPlatformFees_NoOverlap' AND conrelid = 'public."ClinicPlatformFees"'::regclass
    ) THEN
        RAISE EXCEPTION 'fr075: EX_ClinicPlatformFees_NoOverlap is missing; nothing changed';
    END IF;
    IF NOT pg_temp.fr075_policy_matches('clinic_fees_access', 'base') THEN
        RAISE EXCEPTION 'fr075: the live clinic_fees_access policy is not the expected definition; nothing changed';
    END IF;

    IF before_row.first_application THEN
        IF before_row.fee_count <> 0 OR before_row.fee_payment_count <> 0 THEN
            RAISE EXCEPTION 'fr075: % fee records and % fee payments exist before the first application; nothing changed',
                before_row.fee_count, before_row.fee_payment_count;
        END IF;
        IF to_regclass('public."PlatformFeeSchedules"') IS NOT NULL
           OR EXISTS (SELECT 1 FROM information_schema.columns
                      WHERE table_schema = 'public'
                        AND ((table_name = 'Payments' AND column_name = 'ClinicPlatformFeeID')
                          OR (table_name = 'ClinicPlatformFees' AND column_name IN ('ScheduleID', 'DueDate', 'PaidAt', 'WaivedAt')))) THEN
            RAISE EXCEPTION 'fr075: FR-075 objects exist before the first application; unexpected partial state, nothing changed';
        END IF;
        -- The rollback script restores exactly this access list.
        IF before_row.fee_acl IS DISTINCT FROM
           '{postgres=arwdDxtm/postgres,authenticated=arwdDxtm/postgres,service_role=Dxtm/postgres,smartnutrition_trusted=arwd/postgres}' THEN
            RAISE EXCEPTION 'fr075: the ClinicPlatformFees privileges are not the expected pre-FR-075 list (%); nothing changed', before_row.fee_acl;
        END IF;
        IF NOT pg_temp.fr075_check_matches('CK_Payments_PurposeTarget', 'base') THEN
            RAISE EXCEPTION 'fr075: the live CK_Payments_PurposeTarget is not the expected pre-FR-075 definition; nothing changed';
        END IF;
    END IF;

    RAISE NOTICE 'fr075: pre-checks passed (first application: %, go-live month %)', before_row.first_application, before_row.go_live_month;
END
$precheck$;

-- 1. Price history.
CREATE TABLE IF NOT EXISTS public."PlatformFeeSchedules" (
    "ScheduleID" uuid NOT NULL,
    "Amount" numeric(10,2) NOT NULL,
    "Currency" character(3) NOT NULL,
    "EffectiveMonth" date NOT NULL,
    "CreatedByUserID" uuid NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
    CONSTRAINT "PK_PlatformFeeSchedules" PRIMARY KEY ("ScheduleID"),
    CONSTRAINT "CK_PlatformFeeSchedules_Amount" CHECK ("Amount" > 0),
    CONSTRAINT "CK_PlatformFeeSchedules_Currency" CHECK ("Currency" = 'USD'),
    CONSTRAINT "CK_PlatformFeeSchedules_EffectiveMonth" CHECK ("EffectiveMonth" = date_trunc('month', "EffectiveMonth")::date),
    CONSTRAINT "FK_PlatformFeeSchedules_Users_CreatedByUserID" FOREIGN KEY ("CreatedByUserID")
        REFERENCES public."Users" ("UserID") ON DELETE RESTRICT
);
CREATE INDEX IF NOT EXISTS "IX_PlatformFeeSchedules_EffectiveMonth_CreatedAt"
    ON public."PlatformFeeSchedules" ("EffectiveMonth", "CreatedAt");
CREATE INDEX IF NOT EXISTS "IX_PlatformFeeSchedules_CreatedByUserID"
    ON public."PlatformFeeSchedules" ("CreatedByUserID");
ALTER TABLE public."PlatformFeeSchedules" ENABLE ROW LEVEL SECURITY;

-- 2. Billing start. Existing clinics: the go-live month (first application only).
DO $billing_start$
DECLARE
    before_row record;
BEGIN
    SELECT * INTO before_row FROM fr075_before;
    IF before_row.first_application THEN
        ALTER TABLE public."Clinics" ADD COLUMN "BillingStartMonth" date NULL;
        UPDATE public."Clinics" SET "BillingStartMonth" = before_row.go_live_month;
        ALTER TABLE public."Clinics" ALTER COLUMN "BillingStartMonth" SET NOT NULL;
    END IF;
END
$billing_start$;
ALTER TABLE public."Clinics" ALTER COLUMN "BillingStartMonth"
    SET DEFAULT (date_trunc('month', now() AT TIME ZONE 'Asia/Beirut') + interval '1 month')::date;
ALTER TABLE public."Clinics" DROP CONSTRAINT IF EXISTS "CK_Clinics_BillingStartMonth";
ALTER TABLE public."Clinics" ADD CONSTRAINT "CK_Clinics_BillingStartMonth"
    CHECK ("BillingStartMonth" = date_trunc('month', "BillingStartMonth")::date);

-- 3. Fee records. The table is empty on the first application (checked above), so NOT NULL needs no default.
ALTER TABLE public."ClinicPlatformFees"
    ADD COLUMN IF NOT EXISTS "ScheduleID" uuid NOT NULL,
    ADD COLUMN IF NOT EXISTS "DueDate" date NOT NULL,
    ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone NOT NULL DEFAULT now(),
    ADD COLUMN IF NOT EXISTS "UpdatedAt" timestamp with time zone NOT NULL DEFAULT now(),
    ADD COLUMN IF NOT EXISTS "PaidAt" timestamp with time zone NULL,
    ADD COLUMN IF NOT EXISTS "PaidByUserID" uuid NULL,
    ADD COLUMN IF NOT EXISTS "WaivedAt" timestamp with time zone NULL,
    ADD COLUMN IF NOT EXISTS "WaivedByUserID" uuid NULL,
    ADD COLUMN IF NOT EXISTS "WaiverReason" character varying(500) NULL;

ALTER TABLE public."ClinicPlatformFees"
    DROP CONSTRAINT IF EXISTS "FK_ClinicPlatformFees_PlatformFeeSchedules_ScheduleID",
    DROP CONSTRAINT IF EXISTS "FK_ClinicPlatformFees_Users_PaidByUserID",
    DROP CONSTRAINT IF EXISTS "FK_ClinicPlatformFees_Users_WaivedByUserID",
    DROP CONSTRAINT IF EXISTS "CK_ClinicPlatformFees_Period",
    DROP CONSTRAINT IF EXISTS "CK_ClinicPlatformFees_DueDate",
    DROP CONSTRAINT IF EXISTS "CK_ClinicPlatformFees_Currency",
    DROP CONSTRAINT IF EXISTS "CK_ClinicPlatformFees_StatusShape";
ALTER TABLE public."ClinicPlatformFees"
    ADD CONSTRAINT "FK_ClinicPlatformFees_PlatformFeeSchedules_ScheduleID" FOREIGN KEY ("ScheduleID")
        REFERENCES public."PlatformFeeSchedules" ("ScheduleID") ON DELETE RESTRICT,
    ADD CONSTRAINT "FK_ClinicPlatformFees_Users_PaidByUserID" FOREIGN KEY ("PaidByUserID")
        REFERENCES public."Users" ("UserID") ON DELETE RESTRICT,
    ADD CONSTRAINT "FK_ClinicPlatformFees_Users_WaivedByUserID" FOREIGN KEY ("WaivedByUserID")
        REFERENCES public."Users" ("UserID") ON DELETE RESTRICT,
    ADD CONSTRAINT "CK_ClinicPlatformFees_Period" CHECK (
        "PeriodStart" = date_trunc('month', "PeriodStart")::date
        AND "PeriodEnd" = (date_trunc('month', "PeriodStart") + interval '1 month' - interval '1 day')::date),
    ADD CONSTRAINT "CK_ClinicPlatformFees_DueDate" CHECK ("DueDate" = "PeriodStart" + 9),
    ADD CONSTRAINT "CK_ClinicPlatformFees_Currency" CHECK ("Currency" = 'USD'),
    ADD CONSTRAINT "CK_ClinicPlatformFees_StatusShape" CHECK (
        ("Status" = 'Due' AND "PaymentID" IS NULL AND "PaidAt" IS NULL AND "PaidByUserID" IS NULL
            AND "WaivedAt" IS NULL AND "WaivedByUserID" IS NULL AND "WaiverReason" IS NULL)
        OR ("Status" = 'Paid' AND "PaymentID" IS NOT NULL AND "PaidAt" IS NOT NULL AND "PaidByUserID" IS NOT NULL
            AND "WaivedAt" IS NULL AND "WaivedByUserID" IS NULL AND "WaiverReason" IS NULL)
        OR ("Status" = 'Waived' AND "PaymentID" IS NULL AND "PaidAt" IS NULL AND "PaidByUserID" IS NULL
            AND "WaivedAt" IS NOT NULL AND "WaivedByUserID" IS NOT NULL
            AND "WaiverReason" IS NOT NULL AND char_length(btrim("WaiverReason")) BETWEEN 3 AND 500));
CREATE UNIQUE INDEX IF NOT EXISTS "UX_ClinicPlatformFees_PaymentID"
    ON public."ClinicPlatformFees" ("PaymentID") WHERE "PaymentID" IS NOT NULL;
CREATE INDEX IF NOT EXISTS "IX_ClinicPlatformFees_ScheduleID" ON public."ClinicPlatformFees" ("ScheduleID");
CREATE INDEX IF NOT EXISTS "IX_ClinicPlatformFees_PaidByUserID" ON public."ClinicPlatformFees" ("PaidByUserID");
CREATE INDEX IF NOT EXISTS "IX_ClinicPlatformFees_WaivedByUserID" ON public."ClinicPlatformFees" ("WaivedByUserID");
CREATE INDEX IF NOT EXISTS "IX_ClinicPlatformFees_PeriodStart_Status" ON public."ClinicPlatformFees" ("PeriodStart", "Status");

-- 4. Fee payments.
ALTER TABLE public."Payments" ADD COLUMN IF NOT EXISTS "ClinicPlatformFeeID" uuid NULL;
ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "FK_Payments_ClinicPlatformFees_ClinicPlatformFeeID";
ALTER TABLE public."Payments" ADD CONSTRAINT "FK_Payments_ClinicPlatformFees_ClinicPlatformFeeID"
    FOREIGN KEY ("ClinicPlatformFeeID") REFERENCES public."ClinicPlatformFees" ("FeeID") ON DELETE RESTRICT;
CREATE INDEX IF NOT EXISTS "IX_Payments_ClinicPlatformFeeID" ON public."Payments" ("ClinicPlatformFeeID");
CREATE UNIQUE INDEX IF NOT EXISTS "UX_Payments_OnePendingFeeAttempt" ON public."Payments" ("ClinicPlatformFeeID")
    WHERE "Purpose" = 'ClinicPlatformFee' AND "Status" = 'Pending';
CREATE UNIQUE INDEX IF NOT EXISTS "UX_Payments_OneSucceededFeePayment" ON public."Payments" ("ClinicPlatformFeeID")
    WHERE "Purpose" = 'ClinicPlatformFee' AND "Status" = 'Succeeded';
DO $purpose_target$
DECLARE
    definition text;
BEGIN
    SELECT definition_sql INTO STRICT definition FROM fr075_definitions
    WHERE object_name = 'CK_Payments_PurposeTarget' AND version = 'fr075';
    ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_PurposeTarget";
    EXECUTE format('ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_PurposeTarget" CHECK (%s)', definition);
END
$purpose_target$;

-- 5. Trigger functions and triggers.

-- The current billing month, Asia/Beirut (BR-080).
CREATE OR REPLACE FUNCTION public.platform_fee_current_month()
RETURNS date
LANGUAGE sql
STABLE
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT date_trunc('month', now() AT TIME ZONE 'Asia/Beirut')::date;
$$;

-- Price changes and fee creation are serialised by one transaction-level advisory lock, so a fee can never be
-- created from a price that a concurrent schedule insert makes stale.
CREATE OR REPLACE FUNCTION public.platform_fee_pricing_lock()
RETURNS void
LANGUAGE sql
VOLATILE
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT pg_advisory_xact_lock(hashtextextended('smartnutrition.fr075.platform_fee_pricing', 0));
$$;

CREATE OR REPLACE FUNCTION public.protect_platform_fee_schedule()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    actor uuid;
    current_month date;
BEGIN
    IF TG_OP <> 'INSERT' THEN
        RAISE EXCEPTION 'platform_fee_schedule_is_append_only';
    END IF;
    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'platform_fee_schedule_requires_trusted_backend';
    END IF;
    actor := public.session_actor_user_id();
    IF actor IS NULL
       OR current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'Admin'
       OR NOT EXISTS (SELECT 1 FROM public."Users" AS account WHERE account."UserID" = actor AND account."Role" = 'Admin') THEN
        RAISE EXCEPTION 'platform_fee_schedule_requires_system_administrator';
    END IF;

    PERFORM public.platform_fee_pricing_lock();
    current_month := public.platform_fee_current_month();
    NEW."CreatedByUserID" := actor;
    NEW."CreatedAt" := now();

    IF NEW."EffectiveMonth" IS NULL OR NEW."EffectiveMonth" <> date_trunc('month', NEW."EffectiveMonth")::date THEN
        RAISE EXCEPTION 'platform_fee_effective_month_invalid';
    END IF;
    -- BR-087: a new price applies to future periods only. The very first price may start in the current
    -- month: before it, no fee can exist.
    IF EXISTS (SELECT 1 FROM public."PlatformFeeSchedules") THEN
        IF NEW."EffectiveMonth" <= current_month THEN
            RAISE EXCEPTION 'platform_fee_effective_month_not_future';
        END IF;
    ELSIF NEW."EffectiveMonth" < current_month THEN
        RAISE EXCEPTION 'platform_fee_effective_month_not_future';
    END IF;
    IF NEW."EffectiveMonth" > (current_month + interval '24 months')::date THEN
        RAISE EXCEPTION 'platform_fee_effective_month_too_far';
    END IF;
    IF EXISTS (SELECT 1 FROM public."ClinicPlatformFees" AS fee WHERE fee."PeriodStart" >= NEW."EffectiveMonth") THEN
        RAISE EXCEPTION 'platform_fee_period_already_billed';
    END IF;
    RETURN NEW;
END;
$$;

CREATE OR REPLACE FUNCTION public.protect_clinic_billing_start()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        -- BR-081: the first full calendar month after creation, whatever the caller sent.
        NEW."BillingStartMonth" := (public.platform_fee_current_month() + interval '1 month')::date;
        RETURN NEW;
    END IF;
    IF NEW."BillingStartMonth" IS DISTINCT FROM OLD."BillingStartMonth" THEN
        RAISE EXCEPTION 'clinic_billing_start_is_immutable';
    END IF;
    RETURN NEW;
END;
$$;

CREATE OR REPLACE FUNCTION public.protect_clinic_platform_fee()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    billing_start date;
    price record;
    payment record;
    actor uuid;
BEGIN
    IF TG_OP IN ('DELETE', 'TRUNCATE') THEN
        RAISE EXCEPTION 'clinic_fee_records_are_permanent';
    END IF;
    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'clinic_fee_writes_require_trusted_backend';
    END IF;

    IF TG_OP = 'INSERT' THEN
        PERFORM public.platform_fee_pricing_lock();
        IF NEW."Status" IS DISTINCT FROM 'Due' THEN
            RAISE EXCEPTION 'clinic_fee_must_start_due';
        END IF;
        SELECT clinic."BillingStartMonth" INTO billing_start
        FROM public."Clinics" AS clinic
        WHERE clinic."ClinicID" = NEW."ClinicID"
        FOR SHARE;
        IF billing_start IS NULL THEN
            RAISE EXCEPTION 'clinic_fee_clinic_not_found';
        END IF;
        IF NEW."PeriodStart" < billing_start THEN
            RAISE EXCEPTION 'clinic_fee_before_billing_start';
        END IF;
        IF NEW."PeriodStart" > public.platform_fee_current_month() THEN
            RAISE EXCEPTION 'clinic_fee_period_in_future';
        END IF;
        SELECT schedule."ScheduleID", schedule."Amount", schedule."Currency" INTO price
        FROM public."PlatformFeeSchedules" AS schedule
        WHERE schedule."EffectiveMonth" <= NEW."PeriodStart"
        ORDER BY schedule."EffectiveMonth" DESC, schedule."CreatedAt" DESC, schedule."ScheduleID" DESC
        LIMIT 1;
        IF price."ScheduleID" IS NULL THEN
            RAISE EXCEPTION 'clinic_fee_no_price_in_effect';
        END IF;
        IF NEW."ScheduleID" IS DISTINCT FROM price."ScheduleID"
           OR NEW."Amount" IS DISTINCT FROM price."Amount"
           OR NEW."Currency" IS DISTINCT FROM price."Currency" THEN
            RAISE EXCEPTION 'clinic_fee_price_mismatch';
        END IF;
        NEW."CreatedAt" := now();
        NEW."UpdatedAt" := now();
        RETURN NEW;
    END IF;

    -- UPDATE
    IF NEW."FeeID" IS DISTINCT FROM OLD."FeeID"
       OR NEW."ClinicID" IS DISTINCT FROM OLD."ClinicID"
       OR NEW."PeriodStart" IS DISTINCT FROM OLD."PeriodStart"
       OR NEW."PeriodEnd" IS DISTINCT FROM OLD."PeriodEnd"
       OR NEW."Amount" IS DISTINCT FROM OLD."Amount"
       OR NEW."Currency" IS DISTINCT FROM OLD."Currency"
       OR NEW."ScheduleID" IS DISTINCT FROM OLD."ScheduleID"
       OR NEW."DueDate" IS DISTINCT FROM OLD."DueDate"
       OR NEW."CreatedAt" IS DISTINCT FROM OLD."CreatedAt" THEN
        RAISE EXCEPTION 'clinic_fee_details_are_immutable';
    END IF;
    IF OLD."Status" <> 'Due' THEN
        IF NEW IS DISTINCT FROM OLD THEN
            RAISE EXCEPTION 'clinic_fee_already_settled';
        END IF;
        RETURN NEW;
    END IF;

    IF NEW."Status" = 'Paid' THEN
        SELECT p."Purpose", p."ClinicPlatformFeeID", p."ClinicID", p."Status", p."VerifiedAt", p."Amount",
               p."Currency", p."UserID"
        INTO payment
        FROM public."Payments" AS p
        WHERE p."PaymentID" = NEW."PaymentID";
        IF payment."Purpose" IS DISTINCT FROM 'ClinicPlatformFee'
           OR payment."ClinicPlatformFeeID" IS DISTINCT FROM NEW."FeeID"
           OR payment."ClinicID" IS DISTINCT FROM NEW."ClinicID"
           OR payment."Status" IS DISTINCT FROM 'Succeeded'
           OR payment."VerifiedAt" IS NULL
           OR payment."Amount" IS DISTINCT FROM NEW."Amount"
           OR payment."Currency" IS DISTINCT FROM NEW."Currency"
           OR NEW."PaidByUserID" IS DISTINCT FROM payment."UserID" THEN
            RAISE EXCEPTION 'clinic_fee_payment_not_verified';
        END IF;
        NEW."PaidAt" := COALESCE(NEW."PaidAt", now());
    ELSIF NEW."Status" = 'Waived' THEN
        actor := public.session_actor_user_id();
        IF actor IS NULL
           OR current_setting('smartnutrition.actor_role', true) IS DISTINCT FROM 'Admin'
           OR NOT EXISTS (SELECT 1 FROM public."Users" AS account WHERE account."UserID" = actor AND account."Role" = 'Admin') THEN
            RAISE EXCEPTION 'clinic_fee_waiver_requires_system_administrator';
        END IF;
        IF EXISTS (
            SELECT 1 FROM public."Payments" AS p
            WHERE p."ClinicPlatformFeeID" = NEW."FeeID" AND p."Purpose" = 'ClinicPlatformFee' AND p."Status" = 'Pending'
        ) THEN
            RAISE EXCEPTION 'clinic_fee_waiver_blocked_by_pending_payment';
        END IF;
        NEW."WaivedByUserID" := actor;
        NEW."WaivedAt" := now();
    ELSIF NEW."Status" <> 'Due' THEN
        RAISE EXCEPTION 'clinic_fee_status_invalid';
    END IF;
    NEW."UpdatedAt" := now();
    RETURN NEW;
END;
$$;

CREATE OR REPLACE FUNCTION public.protect_platform_fee_payment()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    fee record;
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF OLD."Purpose" = 'ClinicPlatformFee' AND OLD."Status" IN ('Pending', 'RefundPending', 'Succeeded') THEN
            RAISE EXCEPTION 'clinic_fee_payment_cannot_be_deleted';
        END IF;
        RETURN OLD;
    END IF;

    IF TG_OP = 'UPDATE' AND (OLD."Purpose" = 'ClinicPlatformFee' OR NEW."Purpose" = 'ClinicPlatformFee')
       AND (NEW."Purpose" IS DISTINCT FROM OLD."Purpose"
            OR NEW."ClinicPlatformFeeID" IS DISTINCT FROM OLD."ClinicPlatformFeeID"
            OR NEW."ClinicID" IS DISTINCT FROM OLD."ClinicID"
            OR NEW."AppointmentID" IS DISTINCT FROM OLD."AppointmentID"
            OR NEW."SubscriptionID" IS DISTINCT FROM OLD."SubscriptionID"
            OR NEW."Amount" IS DISTINCT FROM OLD."Amount"
            OR NEW."Currency" IS DISTINCT FROM OLD."Currency"
            OR NEW."Method" IS DISTINCT FROM OLD."Method"
            OR NEW."Provider" IS DISTINCT FROM OLD."Provider"
            OR NEW."CreatedAt" IS DISTINCT FROM OLD."CreatedAt"
            OR NEW."AttemptExpiresAt" IS DISTINCT FROM OLD."AttemptExpiresAt"
            OR (NEW."UserID" IS DISTINCT FROM OLD."UserID" AND NEW."UserID" IS NOT NULL)
            OR (NEW."ProviderReference" IS DISTINCT FROM OLD."ProviderReference" AND NEW."ProviderReference" IS NOT NULL)
            OR (OLD."ReversalReference" IS NOT NULL AND NEW."ReversalReference" IS DISTINCT FROM OLD."ReversalReference"
                AND NEW."ReversalReference" IS NOT NULL)) THEN
        RAISE EXCEPTION 'clinic_fee_payment_details_are_immutable';
    END IF;
    IF TG_OP = 'UPDATE' AND NEW."ClinicPlatformFeeID" IS DISTINCT FROM OLD."ClinicPlatformFeeID" THEN
        RAISE EXCEPTION 'clinic_fee_payment_details_are_immutable';
    END IF;
    IF NEW."Purpose" IS DISTINCT FROM 'ClinicPlatformFee' THEN
        RETURN NEW;
    END IF;
    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'payment_writes_require_trusted_backend';
    END IF;

    IF TG_OP = 'INSERT' THEN
        SELECT f."ClinicID", f."Status", f."Amount", f."Currency" INTO fee
        FROM public."ClinicPlatformFees" AS f
        WHERE f."FeeID" = NEW."ClinicPlatformFeeID"
        FOR UPDATE;
        IF fee."ClinicID" IS NULL OR fee."ClinicID" IS DISTINCT FROM NEW."ClinicID" THEN
            RAISE EXCEPTION 'clinic_fee_not_found';
        END IF;
        IF fee."Status" <> 'Due' THEN
            RAISE EXCEPTION 'clinic_fee_not_due';
        END IF;
        IF NEW."Amount" IS DISTINCT FROM fee."Amount" OR NEW."Currency" IS DISTINCT FROM fee."Currency" THEN
            RAISE EXCEPTION 'clinic_fee_payment_amount_mismatch';
        END IF;
        IF NEW."Status" IS DISTINCT FROM 'Pending' OR NEW."VerifiedAt" IS NOT NULL
           OR NEW."Provider" IS NULL OR NEW."ProviderReference" IS NULL
           OR NEW."AttemptExpiresAt" IS NULL OR NEW."AttemptExpiresAt" <= now() THEN
            RAISE EXCEPTION 'clinic_fee_payment_must_start_pending';
        END IF;
        IF NEW."UserID" IS NULL OR NOT EXISTS (
            SELECT 1
            FROM public."Clinics" AS clinic
            JOIN public."Users" AS account ON account."UserID" = clinic."ManagerUserID"
            WHERE clinic."ClinicID" = NEW."ClinicID"
              AND clinic."ManagerUserID" = NEW."UserID"
              AND account."Role" = 'ClinicAdmin'
        ) THEN
            RAISE EXCEPTION 'clinic_fee_payment_requires_clinic_administrator';
        END IF;
        RETURN NEW;
    END IF;

    -- UPDATE of a fee payment.
    IF NEW."Status" = 'Refunded' THEN
        RAISE EXCEPTION 'clinic_fee_payments_are_not_refundable';
    END IF;
    IF OLD."ProviderReference" IS NOT NULL AND NEW."ProviderReference" IS NULL
       AND (OLD."Status" IN ('Pending', 'RefundPending') OR NEW."Status" IN ('Pending', 'RefundPending')) THEN
        RAISE EXCEPTION 'payment_reference_required_until_resolved';
    END IF;
    IF OLD."Status" = 'Pending' AND NEW."Status" = 'Succeeded' THEN
        SELECT f."Status", f."Amount", f."Currency" INTO fee
        FROM public."ClinicPlatformFees" AS f
        WHERE f."FeeID" = NEW."ClinicPlatformFeeID"
        FOR UPDATE;
        IF fee."Status" IS DISTINCT FROM 'Due' THEN
            RAISE EXCEPTION 'clinic_fee_already_settled';
        END IF;
        IF NEW."Amount" IS DISTINCT FROM fee."Amount" OR NEW."Currency" IS DISTINCT FROM fee."Currency" THEN
            RAISE EXCEPTION 'clinic_fee_payment_amount_mismatch';
        END IF;
        IF NEW."VerifiedAt" IS NULL THEN
            RAISE EXCEPTION 'clinic_fee_payment_not_verified';
        END IF;
    END IF;
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS platform_fee_schedules_append_only ON public."PlatformFeeSchedules";
CREATE TRIGGER platform_fee_schedules_append_only
    BEFORE INSERT OR UPDATE OR DELETE ON public."PlatformFeeSchedules"
    FOR EACH ROW EXECUTE FUNCTION public.protect_platform_fee_schedule();
DROP TRIGGER IF EXISTS platform_fee_schedules_no_truncate ON public."PlatformFeeSchedules";
CREATE TRIGGER platform_fee_schedules_no_truncate
    BEFORE TRUNCATE ON public."PlatformFeeSchedules"
    FOR EACH STATEMENT EXECUTE FUNCTION public.protect_platform_fee_schedule();

DROP TRIGGER IF EXISTS clinics_protect_billing_start ON public."Clinics";
CREATE TRIGGER clinics_protect_billing_start
    BEFORE INSERT OR UPDATE ON public."Clinics"
    FOR EACH ROW EXECUTE FUNCTION public.protect_clinic_billing_start();

DROP TRIGGER IF EXISTS clinic_platform_fees_protect ON public."ClinicPlatformFees";
CREATE TRIGGER clinic_platform_fees_protect
    BEFORE INSERT OR UPDATE OR DELETE ON public."ClinicPlatformFees"
    FOR EACH ROW EXECUTE FUNCTION public.protect_clinic_platform_fee();
DROP TRIGGER IF EXISTS clinic_platform_fees_no_truncate ON public."ClinicPlatformFees";
CREATE TRIGGER clinic_platform_fees_no_truncate
    BEFORE TRUNCATE ON public."ClinicPlatformFees"
    FOR EACH STATEMENT EXECUTE FUNCTION public.protect_clinic_platform_fee();

-- 'payments_protect_write_platform_fee' sorts after 'payments_protect_write', so the FR-069 rules run first.
DROP TRIGGER IF EXISTS payments_protect_write_platform_fee ON public."Payments";
CREATE TRIGGER payments_protect_write_platform_fee
    BEFORE INSERT OR UPDATE OR DELETE ON public."Payments"
    FOR EACH ROW EXECUTE FUNCTION public.protect_platform_fee_payment();

-- 6. Privileges.
REVOKE ALL ON FUNCTION public.platform_fee_current_month(), public.platform_fee_pricing_lock(),
    public.protect_platform_fee_schedule(), public.protect_clinic_billing_start(),
    public.protect_clinic_platform_fee(), public.protect_platform_fee_payment()
    FROM PUBLIC, anon, authenticated, service_role, smartnutrition_api, smartnutrition_trusted;

REVOKE ALL ON TABLE public."PlatformFeeSchedules"
    FROM PUBLIC, anon, authenticated, service_role, smartnutrition_api, smartnutrition_trusted;
GRANT SELECT, INSERT ON TABLE public."PlatformFeeSchedules" TO smartnutrition_trusted;

REVOKE INSERT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER, MAINTAIN ON TABLE public."ClinicPlatformFees"
    FROM PUBLIC, anon, authenticated, service_role, smartnutrition_api, smartnutrition_trusted;
REVOKE SELECT ON TABLE public."ClinicPlatformFees" FROM PUBLIC, anon, service_role, smartnutrition_api;
GRANT SELECT ON TABLE public."ClinicPlatformFees" TO authenticated;
GRANT SELECT, INSERT, UPDATE ON TABLE public."ClinicPlatformFees" TO smartnutrition_trusted;

-- 7. Verification. Any failure raises and rolls the whole script back.
DO $verify$
DECLARE
    before_row record;
    after_payment_hash text;
    after_clinic_hash text;
    problems text := '';
    expected record;
    client_role text;
    privilege text;
BEGIN
    SELECT * INTO before_row FROM fr075_before;

    SELECT md5(coalesce(string_agg((to_jsonb(p) - 'ClinicPlatformFeeID')::text, ',' ORDER BY p."PaymentID"), ''))
    INTO after_payment_hash FROM public."Payments" AS p;
    SELECT md5(coalesce(string_agg((to_jsonb(c) - 'BillingStartMonth')::text, ',' ORDER BY c."ClinicID"), ''))
    INTO after_clinic_hash FROM public."Clinics" AS c;
    IF (SELECT count(*) FROM public."Payments") <> before_row.payment_count OR after_payment_hash <> before_row.payment_hash THEN
        problems := problems || 'payments changed; ';
    END IF;
    IF (SELECT count(*) FROM public."Clinics") <> before_row.clinic_count OR after_clinic_hash <> before_row.clinic_hash THEN
        problems := problems || 'clinics changed; ';
    END IF;
    IF (SELECT md5(coalesce(string_agg(to_jsonb(u)::text, ',' ORDER BY u."UserID"), '')) FROM public."Users" AS u) <> before_row.user_hash
       OR (SELECT md5(coalesce(string_agg(to_jsonb(a)::text, ',' ORDER BY a."AppointmentID"), '')) FROM public."Appointments" AS a) <> before_row.appointment_hash
       OR (SELECT md5(coalesce(string_agg(to_jsonb(d)::text, ',' ORDER BY d."DietitianID"), '')) FROM public."Dietitians" AS d) <> before_row.dietitian_hash
       OR (SELECT md5(coalesce(string_agg(to_jsonb(e)::text, ',' ORDER BY e."CallbackEventID"), '')) FROM public."PaymentCallbackEvents" AS e) <> before_row.callback_hash THEN
        problems := problems || 'users, appointments, dietitians or callback events changed; ';
    END IF;
    IF (SELECT count(*) FROM public."ClinicPlatformFees") <> before_row.fee_count THEN
        problems := problems || 'fee records changed; ';
    END IF;
    IF (SELECT count(*) FROM public."Payments" WHERE "ClinicPlatformFeeID" IS NOT NULL) <> before_row.fee_payment_count THEN
        problems := problems || 'payments linked to fees unexpectedly; ';
    END IF;
    IF before_row.first_application THEN
        IF EXISTS (SELECT 1 FROM public."Clinics" WHERE "BillingStartMonth" IS DISTINCT FROM before_row.go_live_month) THEN
            problems := problems || 'existing clinics not set to the go-live month; ';
        END IF;
        IF EXISTS (SELECT 1 FROM public."PlatformFeeSchedules") THEN
            problems := problems || 'a fee schedule exists after the first application; ';
        END IF;
    END IF;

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
            ('CK_ClinicPlatformFees_Amount', 'public."ClinicPlatformFees"'),
            ('CK_ClinicPlatformFees_Status', 'public."ClinicPlatformFees"'),
            ('EX_ClinicPlatformFees_NoOverlap', 'public."ClinicPlatformFees"'),
            ('FK_ClinicPlatformFees_Payments_PaymentID', 'public."ClinicPlatformFees"'),
            ('FK_ClinicPlatformFees_Clinics_ClinicID', 'public."ClinicPlatformFees"'),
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
    IF NOT pg_temp.fr075_check_matches('CK_Payments_PurposeTarget', 'fr075') THEN
        problems := problems || 'CK_Payments_PurposeTarget is not the FR-075 definition; ';
    END IF;
    FOR expected IN
        SELECT * FROM (VALUES
            ('IX_ClinicPlatformFees_ClinicID_PeriodStart'), ('UX_ClinicPlatformFees_PaymentID'),
            ('IX_ClinicPlatformFees_ScheduleID'), ('IX_ClinicPlatformFees_PaidByUserID'),
            ('IX_ClinicPlatformFees_WaivedByUserID'), ('IX_ClinicPlatformFees_PeriodStart_Status'),
            ('IX_Payments_ClinicPlatformFeeID'), ('UX_Payments_OnePendingFeeAttempt'),
            ('UX_Payments_OneSucceededFeePayment'), ('IX_PlatformFeeSchedules_EffectiveMonth_CreatedAt'),
            ('IX_PlatformFeeSchedules_CreatedByUserID'), ('UX_Payments_OnePendingDepositAttempt'),
            ('UX_Payments_OneSucceededDeposit'), ('UX_Payments_ProviderReference')
        ) AS item(name)
    LOOP
        IF to_regclass(format('public.%I', expected.name)) IS NULL THEN
            problems := problems || format('index %s; ', expected.name);
        END IF;
    END LOOP;
    IF NOT EXISTS (SELECT 1 FROM pg_index WHERE indexrelid = to_regclass('public."IX_ClinicPlatformFees_ClinicID_PeriodStart"') AND indisunique) THEN
        problems := problems || 'IX_ClinicPlatformFees_ClinicID_PeriodStart is not unique; ';
    END IF;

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
        IF NOT EXISTS (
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

    IF NOT (SELECT relrowsecurity FROM pg_class WHERE oid = 'public."PlatformFeeSchedules"'::regclass)
       OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = 'public."PlatformFeeSchedules"'::regclass) THEN
        problems := problems || 'PlatformFeeSchedules must have row-level security on and no policies; ';
    END IF;
    IF NOT (SELECT relrowsecurity FROM pg_class WHERE oid = 'public."ClinicPlatformFees"'::regclass)
       OR (SELECT count(*) FROM pg_policy WHERE polrelid = 'public."ClinicPlatformFees"'::regclass) <> 1
       OR NOT pg_temp.fr075_policy_matches('clinic_fees_access', 'base') THEN
        problems := problems || 'ClinicPlatformFees policy changed; ';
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
            -- smartnutrition_api is NOINHERIT: it reads as authenticated only after SET ROLE.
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
            WHERE has_function_privilege(client_role, fn.signature, 'EXECUTE')
        ) THEN
            problems := problems || format('%s can execute an FR-075 function; ', client_role);
        END IF;
    END LOOP;

    IF problems <> '' THEN
        RAISE EXCEPTION 'fr075: verification failed: %', problems;
    END IF;
    RAISE NOTICE 'fr075: applied and verified (payments %, clinics %, fee records %, go-live month %)',
        before_row.payment_count, before_row.clinic_count, before_row.fee_count, before_row.go_live_month;
END
$verify$;

COMMIT;
