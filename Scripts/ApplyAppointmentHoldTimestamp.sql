-- FR-068 Deposit (BR-050 to BR-054): appointment booking timestamp and 30-minute deposit hold.
-- Companion script for EF migration 20261213120000_AddAppointmentCreatedAt.
--
-- Apply this to a database BEFORE deploying API code that reads Appointments."CreatedAt".
-- It is idempotent and runs in one transaction: any failed check rolls everything back.
-- Only the isolated test project may be targeted by the FR-068 work. Do not run it against the
-- shared or production Supabase project without separate, explicit team approval.
--
-- What it does:
--   1. Adds the nullable column Appointments."CreatedAt" (no default yet, so existing rows stay NULL).
--   2. Backfills CreatedAt only for appointments that are still PendingDeposit (fresh 30-minute hold).
--      Booked, Cancelled, Rescheduled and Completed appointments keep NULL: nothing is invented.
--   3. Sets the column default to clock_timestamp() for new rows.
--   4. Replaces public.protect_appointment_status() with the existing rules unchanged plus:
--        - INSERT: CreatedAt := clock_timestamp()
--        - UPDATE: CreatedAt is immutable                      (appointment_created_at_is_immutable)
--        - PendingDeposit -> Booked refused once the hold ends  (deposit_hold_expired)
--   5. Verifies that no appointment identity, time, status, price, currency or deposit snapshot and
--      no payment row changed.
-- It does not change RLS policies, grants, the Payments rules, or __EFMigrationsHistory.

BEGIN;

-- Fingerprint of everything that must not change (computed before any change).
CREATE TEMP TABLE fr068_before ON COMMIT DROP AS
SELECT
    (SELECT count(*) FROM public."Appointments") AS appointment_count,
    (SELECT md5(coalesce(string_agg(
        concat_ws('|', "AppointmentID", "UserID", "DietitianID", "StartsAt", "EndsAt", "Mode", "Status",
                  "ConsultationPriceSnapshot", "ConsultationCurrency", "RequiredDepositAmount",
                  "RescheduledFromAppointmentID"),
        ',' ORDER BY "AppointmentID"), '')) FROM public."Appointments") AS appointment_hash,
    (SELECT count(*) FROM public."Payments") AS payment_count,
    (SELECT md5(coalesce(string_agg(
        concat_ws('|', "PaymentID", "UserID", "AppointmentID", "Amount", "Currency", "Method", "Purpose",
                  "Provider", "ProviderReference", "Status", "CreatedAt"),
        ',' ORDER BY "PaymentID"), '')) FROM public."Payments") AS payment_hash;

-- 1. Column without a default (a volatile default on ADD COLUMN would fill every existing row).
ALTER TABLE public."Appointments"
    ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone NULL;

-- 2. Backfill open holds only. Runs before the immutability rule below is installed.
DO $backfill$
DECLARE
    touched integer;
BEGIN
    UPDATE public."Appointments"
    SET "CreatedAt" = clock_timestamp()
    WHERE "Status" = 'PendingDeposit'
      AND "CreatedAt" IS NULL;
    GET DIAGNOSTICS touched = ROW_COUNT;
    RAISE NOTICE 'fr068: PendingDeposit rows given a fresh 30-minute hold: %', touched;
END
$backfill$;

-- 3. Default for new rows (the trigger also sets it on every insert).
ALTER TABLE public."Appointments"
    ALTER COLUMN "CreatedAt" SET DEFAULT clock_timestamp();

-- 4. Trigger function: existing rules unchanged, FR-068 rules added at the top.
CREATE OR REPLACE FUNCTION public.protect_appointment_status()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    deposit numeric(10, 2) := ROUND(NEW."ConsultationPriceSnapshot" * 0.5, 2);
BEGIN
    -- FR-068 (BR-052): the database clock sets the booking time; a client cannot back- or forward-date it.
    IF TG_OP = 'INSERT' THEN
        NEW."CreatedAt" := clock_timestamp();
    END IF;

    -- FR-068: the hold start never changes afterwards, for any login (a hold cannot be extended).
    IF TG_OP = 'UPDATE' AND NEW."CreatedAt" IS DISTINCT FROM OLD."CreatedAt" THEN
        RAISE EXCEPTION 'appointment_created_at_is_immutable';
    END IF;

    -- FR-068: an unpaid hold cannot be confirmed after it ends: 30 minutes after creation, or the
    -- start time if sooner. clock_timestamp() (not now()) so a payment that waited for a row lock
    -- is judged at the moment it confirms. LEAST ignores NULL, so rows from before FR-068 use StartsAt.
    -- Same formula as AppointmentHold.ExpiresAt in the API.
    IF TG_OP = 'UPDATE'
       AND OLD."Status" = 'PendingDeposit'
       AND NEW."Status" = 'Booked'
       AND clock_timestamp() >= LEAST(OLD."CreatedAt" + interval '30 minutes', OLD."StartsAt") THEN
        RAISE EXCEPTION 'deposit_hold_expired';
    END IF;

    IF TG_OP = 'INSERT'
       OR (
           TG_OP = 'UPDATE'
           AND NEW."Status" = 'Booked'
           AND OLD."Status" IS DISTINCT FROM 'Booked'
       ) THEN
        IF NOT EXISTS (
            SELECT 1
            FROM public."Dietitians" AS dietitian
            WHERE dietitian."DietitianID" = NEW."DietitianID"
              AND dietitian."VerificationStatus" = 'Verified'
        ) THEN
            RAISE EXCEPTION 'booking_requires_verified_dietitian';
        END IF;
    END IF;

    IF TG_OP = 'UPDATE'
       AND (
           NEW."ConsultationPriceSnapshot" IS DISTINCT FROM OLD."ConsultationPriceSnapshot"
           OR NEW."ConsultationCurrency" IS DISTINCT FROM OLD."ConsultationCurrency"
       )
       AND EXISTS (
           SELECT 1
           FROM public."Payments" AS payment
           WHERE payment."AppointmentID" = NEW."AppointmentID"
             AND payment."Purpose" = 'AppointmentDeposit'
             AND payment."Status" = 'Succeeded'
       ) THEN
        RAISE EXCEPTION 'price_locked_after_deposit';
    END IF;

    IF public.is_trusted_backend() THEN
        IF NEW."Status" = 'Booked'
           AND (TG_OP = 'INSERT' OR OLD."Status" IS DISTINCT FROM 'Booked')
           AND NOT EXISTS (
               SELECT 1
               FROM public."Payments" AS payment
               WHERE payment."AppointmentID" = NEW."AppointmentID"
                 AND payment."Purpose" = 'AppointmentDeposit'
                 AND payment."Status" = 'Succeeded'
                 AND payment."Amount" = deposit
                 AND payment."Currency" = NEW."ConsultationCurrency"
           ) THEN
            RAISE EXCEPTION 'booked_requires_matching_deposit';
        END IF;
        RETURN NEW;
    END IF;

    IF TG_OP = 'INSERT' THEN
        IF NEW."UserID" IS DISTINCT FROM auth.uid()
           OR NEW."Status" IS DISTINCT FROM 'PendingDeposit' THEN
            RAISE EXCEPTION 'client_can_only_request_pending_appointment';
        END IF;
        RETURN NEW;
    END IF;

    IF NEW."UserID" IS DISTINCT FROM OLD."UserID"
       OR NEW."DietitianID" IS DISTINCT FROM OLD."DietitianID"
       OR NEW."ConsultationPriceSnapshot" IS DISTINCT FROM OLD."ConsultationPriceSnapshot"
       OR NEW."ConsultationCurrency" IS DISTINCT FROM OLD."ConsultationCurrency" THEN
        RAISE EXCEPTION 'appointment_identity_and_price_are_immutable';
    END IF;

    -- PendingDeposit may still change its requested time. Booked, cancelled,
    -- completed, and rescheduled rows keep the time and mode that were stored.
    -- FR-066 changes status. It does not rewrite a booked visit in place.
    IF OLD."Status" IS DISTINCT FROM 'PendingDeposit'
       AND (
           NEW."StartsAt" IS DISTINCT FROM OLD."StartsAt"
           OR NEW."EndsAt" IS DISTINCT FROM OLD."EndsAt"
           OR NEW."Mode" IS DISTINCT FROM OLD."Mode"
       ) THEN
        RAISE EXCEPTION 'appointment_schedule_is_immutable';
    END IF;

    IF NEW."Status" IS NOT DISTINCT FROM OLD."Status" THEN
        RETURN NEW;
    END IF;

    IF OLD."UserID" = auth.uid()
       AND (
           (OLD."Status" = 'PendingDeposit' AND NEW."Status" = 'Cancelled')
           OR (OLD."Status" = 'Booked' AND NEW."Status" IN ('Cancelled', 'Rescheduled'))
       ) THEN
        RETURN NEW;
    END IF;

    IF OLD."DietitianID" = auth.uid()
       AND OLD."Status" = 'Booked'
       AND NEW."Status" = 'Completed' THEN
        RETURN NEW;
    END IF;

    RAISE EXCEPTION 'appointment_status_transition_not_allowed';
END;
$$;

-- The trigger itself (BEFORE INSERT OR UPDATE, FOR EACH ROW) already exists and is unchanged.
DO $trigger_check$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'appointments_protect_status'
          AND tgrelid = 'public."Appointments"'::regclass
          AND NOT tgisinternal
    ) THEN
        RAISE EXCEPTION 'fr068: trigger appointments_protect_status is missing; apply the base security script first';
    END IF;
END
$trigger_check$;

-- 5. Verify nothing else changed.
DO $verify$
DECLARE
    before_row record;
    appointment_count bigint;
    appointment_hash text;
    payment_count bigint;
    payment_hash text;
    historic_stamped bigint;
BEGIN
    SELECT * INTO before_row FROM fr068_before;

    SELECT count(*), md5(coalesce(string_agg(
        concat_ws('|', "AppointmentID", "UserID", "DietitianID", "StartsAt", "EndsAt", "Mode", "Status",
                  "ConsultationPriceSnapshot", "ConsultationCurrency", "RequiredDepositAmount",
                  "RescheduledFromAppointmentID"),
        ',' ORDER BY "AppointmentID"), ''))
    INTO appointment_count, appointment_hash
    FROM public."Appointments";

    SELECT count(*), md5(coalesce(string_agg(
        concat_ws('|', "PaymentID", "UserID", "AppointmentID", "Amount", "Currency", "Method", "Purpose",
                  "Provider", "ProviderReference", "Status", "CreatedAt"),
        ',' ORDER BY "PaymentID"), ''))
    INTO payment_count, payment_hash
    FROM public."Payments";

    IF appointment_count <> before_row.appointment_count OR appointment_hash <> before_row.appointment_hash THEN
        RAISE EXCEPTION 'fr068: appointment rows or snapshots changed; rolled back';
    END IF;

    IF payment_count <> before_row.payment_count OR payment_hash <> before_row.payment_hash THEN
        RAISE EXCEPTION 'fr068: payment rows changed; rolled back';
    END IF;

    SELECT count(*) INTO historic_stamped
    FROM public."Appointments"
    WHERE "Status" <> 'PendingDeposit' AND "CreatedAt" IS NOT NULL;
    -- Historic rows stay NULL on first application. (On a re-run, rows created after FR-068 and
    -- since confirmed or cancelled legitimately carry a CreatedAt, so this is reported, not enforced.)
    RAISE NOTICE 'fr068: non-PendingDeposit rows with CreatedAt: %', historic_stamped;
    RAISE NOTICE 'fr068: verified % appointments and % payments unchanged', appointment_count, payment_count;
END
$verify$;

COMMIT;
