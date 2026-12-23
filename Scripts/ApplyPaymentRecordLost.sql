-- FR-069 Payment Methods, Phase A: simulator record loss (approved option b).
-- Companion script for EF migration 20261213200000_AddPaymentRecordLost.
--
-- When the simulated provider loses the record of a RefundPending payment (an API restart), its
-- reversal can never be confirmed. The payment then stays RefundPending with its ORIGINAL reason
-- (LateAfterHold, Duplicate or AppointmentCancelled), RecordLostAt records when the loss was found,
-- automatic reversal retries skip it, and it is kept for manual reconciliation.
--
-- Needs Scripts/ApplyAppointmentHoldTimestamp.sql (FR-068) and Scripts/ApplyPaymentAttempts.sql (FR-069)
-- first. Idempotent, one transaction: any failed check rolls everything back. Only the isolated test
-- project may be targeted. Do not run it against the shared or production Supabase project without
-- separate, explicit team approval.
--
-- What it does:
--   0. Checks first and stops if FR-068 or FR-069 is missing, or if a RefundPending payment already has
--      the reason ProviderRecordLost (the new rules would refuse every later update of it).
--   1. Adds the nullable column Payments."RecordLostAt" (timestamp with time zone, no default).
--   2. Adds CK_Payments_RecordLostAt: RecordLostAt is empty unless the payment is RefundPending or Reversed.
--   3. Replaces public.protect_payment_write() with the live header and the whole FR-069 body word for
--      word, plus these rules for appointment deposits, after every existing rule:
--        - a recorded reason never changes                        (payment_status_reason_is_immutable)
--        - RecordLostAt is set once, never changed or cleared      (payment_record_lost_is_immutable)
--        - it is set only on a payment that is and stays RefundPending, and never on insert
--                                                         (payment_record_lost_requires_refund_pending)
--        - a payment whose record was lost becomes Reversed only with a reversal reference
--                                                             (payment_reversal_requires_confirmation)
--        - a RefundPending payment never has the reason ProviderRecordLost
--                                                                   (payment_status_reason_not_allowed)
--   4. Verifies that no appointment and none of the 19 existing payment columns changed.
-- It does not change protect_appointment_status, RLS policies, grants, indexes, PaymentCallbackEvents,
-- the Payments trigger itself, or __EFMigrationsHistory.

BEGIN;

-- Fingerprint of everything that must not change: all appointments and all 19 existing payment
-- columns (13 original and 6 FR-069), computed before any change.
CREATE TEMP TABLE fr069r_before ON COMMIT DROP AS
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
                  "Currency", "Method", "Purpose", "Provider", "ProviderReference", "Status", "CreatedAt",
                  "StatusReason", "AttemptExpiresAt", "VerifiedAt", "UpdatedAt", "ReversalReference",
                  "ReversalAttempts"),
        ',' ORDER BY "PaymentID"), '')) FROM public."Payments") AS payment_hash,
    EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Payments' AND column_name = 'RecordLostAt'
    ) AS column_existed;

-- 0. Pre-checks: stop before changing anything.
DO $precheck$
DECLARE
    function_source text;
    blocked bigint;
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Appointments' AND column_name = 'CreatedAt'
    ) THEN
        RAISE EXCEPTION 'fr069r: Appointments."CreatedAt" is missing; apply Scripts/ApplyAppointmentHoldTimestamp.sql first';
    END IF;

    SELECT prosrc INTO function_source
    FROM pg_proc WHERE oid = to_regprocedure('public.protect_payment_write()');
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'Payments' AND column_name = 'ReversalAttempts'
    )
       OR to_regclass('public."PaymentCallbackEvents"') IS NULL
       OR function_source IS NULL
       OR function_source NOT LIKE '%payment_status_transition_not_allowed%' THEN
        RAISE EXCEPTION 'fr069r: FR-069 is not applied; apply Scripts/ApplyPaymentAttempts.sql first';
    END IF;

    SELECT count(*) INTO blocked FROM public."Payments"
    WHERE "Purpose" = 'AppointmentDeposit' AND "Status" = 'RefundPending' AND "StatusReason" = 'ProviderRecordLost';
    IF blocked > 0 THEN
        RAISE EXCEPTION 'fr069r: % RefundPending payments have the reason ProviderRecordLost; nothing changed', blocked;
    END IF;

    RAISE NOTICE 'fr069r: pre-checks passed (FR-068 and FR-069 applied, no RefundPending payment with reason ProviderRecordLost)';
END
$precheck$;

-- 1. Column. Nullable, no default: existing rows keep NULL and the table is not rewritten.
ALTER TABLE public."Payments"
    ADD COLUMN IF NOT EXISTS "RecordLostAt" timestamp with time zone NULL;

-- 2. Only an unresolved or reversed late/duplicate payment can carry it.
ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_RecordLostAt";
ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_RecordLostAt"
    CHECK ("RecordLostAt" IS NULL OR "Status" IN ('RefundPending', 'Reversed'));

-- 3. Trigger function: the FR-069 function (Scripts/ApplyPaymentAttempts.sql) word for word, with the
--    record-loss rules added before its final RETURN.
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


    -- FR-069 record loss (option b). The cause of a refund stays recorded, and the simulator losing a
    -- payment's record is kept separately in RecordLostAt. Appointment deposits only; runs after every
    -- rule above, so those rules keep their exact behaviour and error names.
    IF TG_OP = 'UPDATE' AND OLD."Purpose" = 'AppointmentDeposit' THEN
        -- A reason, once recorded, never changes (LateAfterHold, Duplicate or AppointmentCancelled
        -- is never replaced, for example by ProviderRecordLost).
        IF OLD."StatusReason" IS NOT NULL
           AND NEW."StatusReason" IS DISTINCT FROM OLD."StatusReason" THEN
            RAISE EXCEPTION 'payment_status_reason_is_immutable';
        END IF;

        -- RecordLostAt is set once and never changed or cleared.
        IF OLD."RecordLostAt" IS NOT NULL
           AND NEW."RecordLostAt" IS DISTINCT FROM OLD."RecordLostAt" THEN
            RAISE EXCEPTION 'payment_record_lost_is_immutable';
        END IF;

        -- It is recorded only on a RefundPending payment that stays RefundPending.
        IF OLD."RecordLostAt" IS NULL
           AND NEW."RecordLostAt" IS NOT NULL
           AND NOT (OLD."Status" = 'RefundPending' AND NEW."Status" = 'RefundPending') THEN
            RAISE EXCEPTION 'payment_record_lost_requires_refund_pending';
        END IF;

        -- A payment whose record was lost is Reversed only with a confirmed reversal reference.
        IF OLD."RecordLostAt" IS NOT NULL
           AND OLD."Status" = 'RefundPending'
           AND NEW."Status" = 'Reversed'
           AND NEW."ReversalReference" IS NULL THEN
            RAISE EXCEPTION 'payment_reversal_requires_confirmation';
        END IF;
    END IF;

    IF TG_OP = 'INSERT'
       AND NEW."Purpose" = 'AppointmentDeposit'
       AND NEW."RecordLostAt" IS NOT NULL THEN
        RAISE EXCEPTION 'payment_record_lost_requires_refund_pending';
    END IF;

    -- A payment awaiting reversal always carries its real cause, never ProviderRecordLost.
    IF NEW."Purpose" = 'AppointmentDeposit'
       AND NEW."Status" = 'RefundPending'
       AND NEW."StatusReason" = 'ProviderRecordLost' THEN
        RAISE EXCEPTION 'payment_status_reason_not_allowed';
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
        RAISE EXCEPTION 'fr069r: trigger payments_protect_write is missing or disabled; rolled back';
    END IF;

    SELECT prosecdef AND proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
    INTO function_ok
    FROM pg_proc WHERE oid = 'public.protect_payment_write'::regproc;
    IF NOT function_ok THEN
        RAISE EXCEPTION 'fr069r: protect_payment_write lost SECURITY DEFINER or its search_path; rolled back';
    END IF;
END
$trigger_check$;

-- 4. Verify nothing else changed.
DO $verify$
DECLARE
    before_row record;
    appointment_count bigint;
    appointment_hash text;
    payment_count bigint;
    payment_hash text;
    filled bigint;
BEGIN
    SELECT * INTO before_row FROM fr069r_before;

    SELECT count(*), md5(coalesce(string_agg(
        concat_ws('|', "AppointmentID", "UserID", "DietitianID", "StartsAt", "EndsAt", "Mode", "Status",
                  "ConsultationPriceSnapshot", "ConsultationCurrency", "RequiredDepositAmount",
                  "RescheduledFromAppointmentID", "CreatedAt"),
        ',' ORDER BY "AppointmentID"), ''))
    INTO appointment_count, appointment_hash
    FROM public."Appointments";

    SELECT count(*), md5(coalesce(string_agg(
        concat_ws('|', "PaymentID", "UserID", "AppointmentID", "SubscriptionID", "ClinicID", "Amount",
                  "Currency", "Method", "Purpose", "Provider", "ProviderReference", "Status", "CreatedAt",
                  "StatusReason", "AttemptExpiresAt", "VerifiedAt", "UpdatedAt", "ReversalReference",
                  "ReversalAttempts"),
        ',' ORDER BY "PaymentID"), ''))
    INTO payment_count, payment_hash
    FROM public."Payments";

    IF appointment_count <> before_row.appointment_count OR appointment_hash <> before_row.appointment_hash THEN
        RAISE EXCEPTION 'fr069r: appointment rows changed; rolled back';
    END IF;

    IF payment_count <> before_row.payment_count OR payment_hash <> before_row.payment_hash THEN
        RAISE EXCEPTION 'fr069r: payment rows changed; rolled back';
    END IF;

    SELECT count(*) INTO filled FROM public."Payments" WHERE "RecordLostAt" IS NOT NULL;
    -- On first application no payment can have a value yet. On a re-run, losses recorded since are legitimate.
    IF NOT before_row.column_existed AND filled > 0 THEN
        RAISE EXCEPTION 'fr069r: % payments received RecordLostAt; rolled back', filled;
    END IF;
    RAISE NOTICE 'fr069r: payments with RecordLostAt: %', filled;
    RAISE NOTICE 'fr069r: verified % appointments and % payments unchanged', appointment_count, payment_count;
END
$verify$;

COMMIT;
