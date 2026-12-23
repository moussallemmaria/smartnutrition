-- FR-069 Payment Methods, Phase A (BR-055 to BR-063): payment attempts, provider references,
-- callback replay protection and late-payment statuses.
-- Companion script for EF migration 20261213180000_AddPaymentAttempts.
--
-- Apply this to a database BEFORE deploying API code that uses payment attempts. It needs the FR-068
-- script (Scripts/ApplyAppointmentHoldTimestamp.sql) first, because it reads Appointments."CreatedAt".
-- It is idempotent and runs in one transaction: any failed check rolls everything back.
-- Only the isolated test project may be targeted by the FR-069 work. Do not run it against the
-- shared or production Supabase project without separate, explicit team approval.
--
-- What it does:
--   0. Checks the data first and stops if a provider reference is duplicated, an appointment has more
--      than one Pending deposit, or a payment has an unknown status.
--   1. Adds nullable Payments columns StatusReason, AttemptExpiresAt, VerifiedAt, UpdatedAt,
--      ReversalReference (no default) and ReversalAttempts (constant default 0).
--   2. Allows the statuses RefundPending and Reversed (BR-060) and a fixed list of status reasons.
--   3. Adds UX_Payments_ProviderReference and UX_Payments_OnePendingDepositAttempt (BR-058).
--      UX_Payments_OneSucceededDeposit and every other index stay as they are.
--   4. Creates PaymentCallbackEvents with row-level security on, no policies and no client access;
--      the trusted backend can only read and insert (append-only: no UPDATE or DELETE).
--   5. Replaces public.protect_payment_write() with the live header and every existing rule block
--      word for word, plus FR-069 rules for appointment deposits:
--        - a Pending or RefundPending deposit cannot be deleted (it still has to be confirmed or
--          reversed); this one block sits before the existing DELETE block and cannot overlap it,
--          which only concerns Succeeded deposits             (payment_unresolved_cannot_be_deleted)
--      and, after every existing rule:
--        - payment details are fixed after creation; FR-004 anonymisation may only clear UserID and
--          ProviderReference; a settled deposit may move to its FR-065 replacement appointment
--                                                                 (payment_details_are_immutable)
--        - ProviderReference cannot be cleared while the deposit is Pending or RefundPending
--                                                     (payment_reference_required_until_resolved)
--        - ReversalReference is set once; afterwards it can only be cleared  (payment_details_are_immutable)
--        - allowed status changes: Pending -> Succeeded, Failed or RefundPending;
--          RefundPending -> Reversed; Succeeded -> Refunded        (payment_status_transition_not_allowed)
--        - Failed and RefundPending need a reason                  (payment_status_reason_required)
--        - a Pending attempt needs a provider and reference, the exact deposit amount and currency,
--          and an appointment still awaiting its deposit with its hold running
--                     (payment_attempt_requires_provider_reference, deposit_amount_mismatch,
--                      appointment_not_awaiting_deposit, deposit_hold_expired)
--        - a deposit can become Succeeded only while its appointment awaits the deposit and the
--          hold is running, by the database clock                  (appointment_not_awaiting_deposit,
--                                                                    deposit_hold_expired)
--   6. Verifies that no appointment and none of the original 13 payment columns changed.
-- It does not change protect_appointment_status, existing RLS policies or grants, the Payments
-- trigger itself, or __EFMigrationsHistory.

BEGIN;

-- Fingerprint of everything that must not change, computed before any change. Payments cover
-- exactly the 13 original columns, so the new columns do not affect it.
CREATE TEMP TABLE fr069_before ON COMMIT DROP AS
SELECT
    (SELECT count(*) FROM public."Appointments") AS appointment_count,
    (SELECT md5(coalesce(string_agg(
        concat_ws('|', "AppointmentID", "UserID", "DietitianID", "StartsAt", "EndsAt", "Mode", "Status",
                  "ConsultationPriceSnapshot", "ConsultationCurrency", "RequiredDepositAmount",
                  "RescheduledFromAppointmentID", "CreatedAt"),
        ',' ORDER BY "AppointmentID"), '')) FROM public."Appointments") AS appointment_hash,
    (SELECT count(*) FROM public."Payments") AS payment_count,
    (SELECT md5(coalesce(string_agg(
        concat_ws('|', "PaymentID", "UserID", "AppointmentID", "SubscriptionID", "ClinicID", "Amount",
                  "Currency", "Method", "Purpose", "Provider", "ProviderReference", "Status", "CreatedAt"),
        ',' ORDER BY "PaymentID"), '')) FROM public."Payments") AS payment_hash,
    EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Payments' AND column_name = 'StatusReason'
    ) AS columns_existed;

CREATE TEMP TABLE fr069_before_ids ON COMMIT DROP AS
SELECT "PaymentID" FROM public."Payments";

-- 0. Pre-checks: stop before changing anything if the new unique rules could not hold.
DO $precheck$
DECLARE
    duplicate_references bigint;
    multiple_pending bigint;
    unknown_status bigint;
    missing_hold_column boolean;
BEGIN
    SELECT count(*) INTO duplicate_references FROM (
        SELECT 1 FROM public."Payments"
        WHERE "Provider" IS NOT NULL AND "ProviderReference" IS NOT NULL
        GROUP BY "Provider", "ProviderReference"
        HAVING count(*) > 1
    ) AS duplicates;
    IF duplicate_references > 0 THEN
        RAISE EXCEPTION 'fr069: % duplicated provider references; nothing changed', duplicate_references;
    END IF;

    SELECT count(*) INTO multiple_pending FROM (
        SELECT 1 FROM public."Payments"
        WHERE "Purpose" = 'AppointmentDeposit' AND "Status" = 'Pending'
        GROUP BY "AppointmentID"
        HAVING count(*) > 1
    ) AS pending;
    IF multiple_pending > 0 THEN
        RAISE EXCEPTION 'fr069: % appointments have more than one Pending deposit; nothing changed', multiple_pending;
    END IF;

    SELECT count(*) INTO unknown_status FROM public."Payments"
    WHERE "Status" NOT IN ('Pending', 'Succeeded', 'Failed', 'Refunded', 'RefundPending', 'Reversed');
    IF unknown_status > 0 THEN
        RAISE EXCEPTION 'fr069: % payments have an unknown status; nothing changed', unknown_status;
    END IF;

    SELECT NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Appointments' AND column_name = 'CreatedAt'
    ) INTO missing_hold_column;
    IF missing_hold_column THEN
        RAISE EXCEPTION 'fr069: Appointments."CreatedAt" is missing; apply Scripts/ApplyAppointmentHoldTimestamp.sql first';
    END IF;

    RAISE NOTICE 'fr069: pre-checks passed (no duplicate references, at most one Pending deposit per appointment)';
END
$precheck$;

-- 1. Columns. No volatile default: existing rows keep NULL, and ReversalAttempts gets the constant 0.
ALTER TABLE public."Payments"
    ADD COLUMN IF NOT EXISTS "StatusReason" character varying(40) NULL,
    ADD COLUMN IF NOT EXISTS "AttemptExpiresAt" timestamp with time zone NULL,
    ADD COLUMN IF NOT EXISTS "VerifiedAt" timestamp with time zone NULL,
    ADD COLUMN IF NOT EXISTS "UpdatedAt" timestamp with time zone NULL,
    ADD COLUMN IF NOT EXISTS "ReversalReference" character varying(160) NULL,
    ADD COLUMN IF NOT EXISTS "ReversalAttempts" integer NOT NULL DEFAULT 0;

-- 2. Statuses and reasons.
ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_Status";
ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_Status"
    CHECK ("Status" IN ('Pending', 'Succeeded', 'Failed', 'Refunded', 'RefundPending', 'Reversed'));

ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_StatusReason";
ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_StatusReason"
    CHECK ("StatusReason" IN ('Declined', 'Abandoned', 'Expired', 'Superseded', 'ProviderRecordLost', 'ProviderUnavailable', 'AppointmentCancelled', 'LateAfterHold', 'Duplicate', 'AmountMismatch'));

ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_ReversalAttempts";
ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_ReversalAttempts"
    CHECK ("ReversalAttempts" >= 0);

-- 3. Unique rules (BR-058).
CREATE UNIQUE INDEX IF NOT EXISTS "UX_Payments_ProviderReference"
    ON public."Payments" ("Provider", "ProviderReference")
    WHERE "Provider" IS NOT NULL AND "ProviderReference" IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS "UX_Payments_OnePendingDepositAttempt"
    ON public."Payments" ("AppointmentID")
    WHERE "Purpose" = 'AppointmentDeposit' AND "Status" = 'Pending';

-- 4. Callback replay log: trusted backend only.
CREATE TABLE IF NOT EXISTS public."PaymentCallbackEvents" (
    "CallbackEventID" uuid NOT NULL,
    "Provider" character varying(30) NOT NULL,
    "ProviderEventID" character varying(160) NOT NULL,
    "PaymentID" uuid NULL,
    "Outcome" character varying(20) NOT NULL,
    "ReceivedAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_PaymentCallbackEvents" PRIMARY KEY ("CallbackEventID"),
    CONSTRAINT "FK_PaymentCallbackEvents_Payments_PaymentID" FOREIGN KEY ("PaymentID")
        REFERENCES public."Payments" ("PaymentID") ON DELETE SET NULL,
    CONSTRAINT "CK_PaymentCallbackEvents_Outcome"
        CHECK ("Outcome" IN ('Applied', 'NoChange', 'Unverified', 'PaymentNotFound'))
);

CREATE UNIQUE INDEX IF NOT EXISTS "UX_PaymentCallbackEvents_ProviderEvent"
    ON public."PaymentCallbackEvents" ("Provider", "ProviderEventID");

CREATE INDEX IF NOT EXISTS "IX_PaymentCallbackEvents_PaymentID"
    ON public."PaymentCallbackEvents" ("PaymentID");

ALTER TABLE public."PaymentCallbackEvents" ENABLE ROW LEVEL SECURITY;

-- Supabase default privileges would otherwise give client roles access to a new table.
DO $grants$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'anon') THEN
        REVOKE ALL ON public."PaymentCallbackEvents" FROM anon;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'authenticated') THEN
        REVOKE ALL ON public."PaymentCallbackEvents" FROM authenticated;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'smartnutrition_api') THEN
        REVOKE ALL ON public."PaymentCallbackEvents" FROM smartnutrition_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'smartnutrition_trusted') THEN
        -- Append-only replay log: the default privileges would also give UPDATE and DELETE.
        REVOKE UPDATE, DELETE ON public."PaymentCallbackEvents" FROM smartnutrition_trusted;
        GRANT SELECT, INSERT ON public."PaymentCallbackEvents" TO smartnutrition_trusted;
    END IF;
END
$grants$;

-- 5. Trigger function. Header exactly as live (2026-12-13, isolated project). Apart from the one
-- marked FR-069 DELETE block, the body up to the "FR-069 Phase A" marker is the live body unchanged;
-- the other FR-069 rules run after every existing rule.
CREATE OR REPLACE FUNCTION public.protect_payment_write()
 RETURNS trigger
 LANGUAGE plpgsql
 SECURITY DEFINER
 SET search_path TO 'pg_catalog', 'public', 'pg_temp'
AS $function$
BEGIN
    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'payment_writes_require_trusted_backend';
    END IF;

    -- FR-069 DELETE: an unresolved deposit still has to be confirmed or reversed with the provider.
    IF TG_OP = 'DELETE'
       AND OLD."Purpose" = 'AppointmentDeposit'
       AND OLD."Status" IN ('Pending', 'RefundPending') THEN
        RAISE EXCEPTION 'payment_unresolved_cannot_be_deleted';
    END IF;

    IF TG_OP = 'DELETE' THEN
        IF OLD."Purpose" = 'AppointmentDeposit'
           AND OLD."Status" = 'Succeeded'
           AND EXISTS (
               SELECT 1
               FROM public."Appointments" AS appointment
               WHERE appointment."AppointmentID" = OLD."AppointmentID"
                 AND appointment."Status" = 'Booked'
           ) THEN
            RAISE EXCEPTION 'cannot_delete_deposit_for_booked_appointment';
        END IF;
        RETURN OLD;
    END IF;

    IF TG_OP = 'UPDATE'
       AND OLD."Status" = 'Refunded'
       AND NEW."Status" = 'Succeeded' THEN
        RAISE EXCEPTION 'refunded_payment_cannot_succeed';
    END IF;

    IF NEW."Purpose" = 'AppointmentDeposit'
       AND NEW."Status" IN ('Succeeded', 'Refunded')
       AND EXISTS (
           SELECT 1
           FROM public."Payments" AS payment
           WHERE payment."AppointmentID" = NEW."AppointmentID"
             AND payment."Purpose" = 'AppointmentDeposit'
             AND payment."Status" IN ('Succeeded', 'Refunded')
             AND payment."PaymentID" IS DISTINCT FROM NEW."PaymentID"
       ) THEN
        RAISE EXCEPTION 'deposit_already_settled';
    END IF;

    -- FR-069 compares the deposit with half the consultation price only when the
    -- currency codes are the same. No conversion rate is applied.
    -- Budgets, dish prices, food prices, and plan costs are not compared here.
    IF NEW."Purpose" = 'AppointmentDeposit' AND NEW."Status" = 'Succeeded' THEN
        IF NOT EXISTS (
            SELECT 1
            FROM public."Appointments" AS appointment
            WHERE appointment."AppointmentID" = NEW."AppointmentID"
              AND NEW."Amount" = ROUND(appointment."ConsultationPriceSnapshot" * 0.5, 2)
              AND NEW."Currency" = appointment."ConsultationCurrency"
        ) THEN
            RAISE EXCEPTION 'deposit_amount_mismatch';
        END IF;
    END IF;

    IF TG_OP = 'UPDATE'
       AND OLD."Purpose" = 'AppointmentDeposit'
       AND OLD."Status" = 'Succeeded'
       AND NEW."Status" = 'Refunded'
       AND EXISTS (
           SELECT 1
           FROM public."Appointments" AS appointment
           WHERE appointment."AppointmentID" = NEW."AppointmentID"
             AND appointment."Status" = 'Booked'
       ) THEN
        RAISE EXCEPTION 'refund_requires_unbooked_appointment';
    END IF;

    -- FR-069 Phase A (BR-055 to BR-063): appointment deposits only. Runs after every rule above,
    -- so those rules keep their exact behaviour and error names.
    IF TG_OP = 'UPDATE' AND OLD."Purpose" = 'AppointmentDeposit' THEN
        -- Details are fixed once created. FR-004 anonymisation may only clear UserID and
        -- ProviderReference.
        IF NEW."Purpose" IS DISTINCT FROM OLD."Purpose"
           OR NEW."Amount" IS DISTINCT FROM OLD."Amount"
           OR NEW."Currency" IS DISTINCT FROM OLD."Currency"
           OR NEW."Method" IS DISTINCT FROM OLD."Method"
           OR NEW."Provider" IS DISTINCT FROM OLD."Provider"
           OR NEW."CreatedAt" IS DISTINCT FROM OLD."CreatedAt"
           OR (NEW."UserID" IS DISTINCT FROM OLD."UserID" AND NEW."UserID" IS NOT NULL)
           OR (NEW."ProviderReference" IS DISTINCT FROM OLD."ProviderReference"
               AND NEW."ProviderReference" IS NOT NULL) THEN
            RAISE EXCEPTION 'payment_details_are_immutable';
        END IF;

        -- The provider reference is needed until the deposit is resolved (confirmed, failed or reversed).
        IF OLD."ProviderReference" IS NOT NULL
           AND NEW."ProviderReference" IS NULL
           AND (OLD."Status" IN ('Pending', 'RefundPending') OR NEW."Status" IN ('Pending', 'RefundPending')) THEN
            RAISE EXCEPTION 'payment_reference_required_until_resolved';
        END IF;

        -- ReversalReference is set once; afterwards it may only be cleared (FR-004 anonymisation).
        IF OLD."ReversalReference" IS NOT NULL
           AND NEW."ReversalReference" IS NOT NULL
           AND NEW."ReversalReference" IS DISTINCT FROM OLD."ReversalReference" THEN
            RAISE EXCEPTION 'payment_details_are_immutable';
        END IF;

        -- FR-065: a settled deposit moves to the replacement appointment on reschedule; nothing else moves.
        IF NEW."AppointmentID" IS DISTINCT FROM OLD."AppointmentID"
           AND NOT (OLD."Status" = 'Succeeded' AND NEW."Status" = 'Succeeded') THEN
            RAISE EXCEPTION 'payment_details_are_immutable';
        END IF;

        IF NEW."Status" IS DISTINCT FROM OLD."Status"
           AND NOT (
               (OLD."Status" = 'Pending' AND NEW."Status" IN ('Succeeded', 'Failed', 'RefundPending'))
               OR (OLD."Status" = 'RefundPending' AND NEW."Status" = 'Reversed')
               OR (OLD."Status" = 'Succeeded' AND NEW."Status" = 'Refunded')
           ) THEN
            RAISE EXCEPTION 'payment_status_transition_not_allowed';
        END IF;

        IF NEW."Status" IS DISTINCT FROM OLD."Status"
           AND NEW."Status" IN ('Failed', 'RefundPending')
           AND NEW."StatusReason" IS NULL THEN
            RAISE EXCEPTION 'payment_status_reason_required';
        END IF;
    END IF;

    IF TG_OP = 'INSERT' AND NEW."Purpose" = 'AppointmentDeposit' THEN
        -- RefundPending and Reversed are only reached from a verified Pending attempt.
        IF NEW."Status" IN ('RefundPending', 'Reversed') THEN
            RAISE EXCEPTION 'payment_status_transition_not_allowed';
        END IF;

        IF NEW."Status" = 'Pending' THEN
            IF NEW."Provider" IS NULL OR NEW."ProviderReference" IS NULL THEN
                RAISE EXCEPTION 'payment_attempt_requires_provider_reference';
            END IF;

            IF NOT EXISTS (
                SELECT 1
                FROM public."Appointments" AS appointment
                WHERE appointment."AppointmentID" = NEW."AppointmentID"
                  AND NEW."Amount" = ROUND(appointment."ConsultationPriceSnapshot" * 0.5, 2)
                  AND NEW."Currency" = appointment."ConsultationCurrency"
            ) THEN
                RAISE EXCEPTION 'deposit_amount_mismatch';
            END IF;
        END IF;
    END IF;

    -- A new attempt, and any deposit becoming Succeeded, needs an appointment that is still awaiting
    -- its deposit with its hold running (FR-068, judged by the database clock). A late provider
    -- confirmation therefore can only be recorded as RefundPending (BR-060).
    IF NEW."Purpose" = 'AppointmentDeposit'
       AND (
           (TG_OP = 'INSERT' AND NEW."Status" IN ('Pending', 'Succeeded'))
           OR (TG_OP = 'UPDATE' AND NEW."Status" = 'Succeeded' AND OLD."Status" IS DISTINCT FROM 'Succeeded')
       ) THEN
        IF NOT EXISTS (
            SELECT 1
            FROM public."Appointments" AS appointment
            WHERE appointment."AppointmentID" = NEW."AppointmentID"
              AND appointment."Status" = 'PendingDeposit'
        ) THEN
            RAISE EXCEPTION 'appointment_not_awaiting_deposit';
        END IF;

        IF EXISTS (
            SELECT 1
            FROM public."Appointments" AS appointment
            WHERE appointment."AppointmentID" = NEW."AppointmentID"
              AND clock_timestamp() >= LEAST(appointment."CreatedAt" + interval '30 minutes', appointment."StartsAt")
        ) THEN
            RAISE EXCEPTION 'deposit_hold_expired';
        END IF;
    END IF;

    RETURN NEW;
END;
$function$;

-- The existing trigger is kept as it is; check it is still attached and enabled, and that the
-- function kept its owner rights and search_path.
DO $trigger_check$
DECLARE
    trigger_ok boolean;
    function_ok boolean;
BEGIN
    SELECT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'payments_protect_write'
          AND tgrelid = 'public."Payments"'::regclass
          AND tgenabled = 'O'
          AND NOT tgisinternal
    ) INTO trigger_ok;
    IF NOT trigger_ok THEN
        RAISE EXCEPTION 'fr069: trigger payments_protect_write is missing or disabled; rolled back';
    END IF;

    SELECT prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
    INTO function_ok
    FROM pg_proc WHERE oid = 'public.protect_payment_write'::regproc;
    IF NOT function_ok THEN
        RAISE EXCEPTION 'fr069: protect_payment_write lost SECURITY DEFINER or its search_path; rolled back';
    END IF;
END
$trigger_check$;

-- 6. Verify nothing else changed.
DO $verify$
DECLARE
    before_row record;
    appointment_count bigint;
    appointment_hash text;
    payment_count bigint;
    payment_hash text;
    filled bigint;
BEGIN
    SELECT * INTO before_row FROM fr069_before;

    SELECT count(*), md5(coalesce(string_agg(
        concat_ws('|', "AppointmentID", "UserID", "DietitianID", "StartsAt", "EndsAt", "Mode", "Status",
                  "ConsultationPriceSnapshot", "ConsultationCurrency", "RequiredDepositAmount",
                  "RescheduledFromAppointmentID", "CreatedAt"),
        ',' ORDER BY "AppointmentID"), ''))
    INTO appointment_count, appointment_hash
    FROM public."Appointments";

    SELECT count(*), md5(coalesce(string_agg(
        concat_ws('|', "PaymentID", "UserID", "AppointmentID", "SubscriptionID", "ClinicID", "Amount",
                  "Currency", "Method", "Purpose", "Provider", "ProviderReference", "Status", "CreatedAt"),
        ',' ORDER BY "PaymentID"), ''))
    INTO payment_count, payment_hash
    FROM public."Payments";

    IF appointment_count <> before_row.appointment_count OR appointment_hash <> before_row.appointment_hash THEN
        RAISE EXCEPTION 'fr069: appointment rows changed; rolled back';
    END IF;

    IF payment_count <> before_row.payment_count OR payment_hash <> before_row.payment_hash THEN
        RAISE EXCEPTION 'fr069: payment rows changed; rolled back';
    END IF;

    SELECT count(*) INTO filled
    FROM public."Payments" AS payment
    JOIN fr069_before_ids AS before_id ON before_id."PaymentID" = payment."PaymentID"
    WHERE payment."StatusReason" IS NOT NULL
       OR payment."AttemptExpiresAt" IS NOT NULL
       OR payment."VerifiedAt" IS NOT NULL
       OR payment."UpdatedAt" IS NOT NULL
       OR payment."ReversalReference" IS NOT NULL
       OR payment."ReversalAttempts" <> 0;
    -- On first application every existing payment must have empty new columns. On a re-run, attempts
    -- created since legitimately carry values, so this is reported, not enforced.
    IF NOT before_row.columns_existed AND filled > 0 THEN
        RAISE EXCEPTION 'fr069: % existing payments received values in new columns; rolled back', filled;
    END IF;
    RAISE NOTICE 'fr069: existing payments with values in new columns: %', filled;
    RAISE NOTICE 'fr069: verified % appointments and % payments unchanged', appointment_count, payment_count;
END
$verify$;

COMMIT;
