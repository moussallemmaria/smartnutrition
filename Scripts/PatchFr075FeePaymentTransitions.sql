-- FR-075 C51 patch: fee-payment status transitions and immutable payment history.
-- ISOLATED project oyfkgluxjnflnppkijyb only. Run as the owner (postgres); stop on error.
--
-- Replaces ONE function, public.protect_platform_fee_payment(), with the reviewed FR-075 version plus
-- three rules for UPDATEs of ClinicPlatformFee payments:
--   * status may change only Pending -> Succeeded | Failed | RefundPending, or RefundPending -> Reversed
--     (Succeeded -> Refunded stays refused as before: paid platform fees are non-refundable);
--   * a StatusReason, once set, is never changed or cleared;
--   * a RecordLostAt, once set, is never changed or cleared.
-- Everything else in the function is byte-for-byte the applied FR-075 text. No other function, trigger,
-- table, constraint, privilege or row is touched. Deposit and subscription payments return before these
-- rules, exactly as now.
--
-- Refuses, changing nothing, unless the session is the owner, this is the isolated project (demo clinic),
-- and the function about to be replaced and protect_payment_write() both match their reviewed fingerprints.
-- After the replacement it checks the new definition's fingerprint, SECURITY DEFINER, search_path, owner,
-- the unchanged EXECUTE privileges, both Payments triggers, and that protect_payment_write() is unchanged.

\set ON_ERROR_STOP on

BEGIN;
SET LOCAL lock_timeout = '10s';
SET LOCAL statement_timeout = '60s';

DO $fr075_c51_pre$
BEGIN
    IF session_user <> 'postgres' OR current_user <> 'postgres' THEN
        RAISE EXCEPTION 'fr075 c51: refused, run as the owner (postgres)';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM public."Clinics" WHERE "ClinicID" = '4c5619f1-1c87-4861-94bf-c5947ac29852') THEN
        RAISE EXCEPTION 'fr075 c51: refused, this is not the isolated project (demo clinic missing)';
    END IF;
    IF to_regprocedure('public.protect_platform_fee_payment()') IS NULL
       OR md5(pg_get_functiondef('public.protect_platform_fee_payment()'::regprocedure)) <> '5ee48712cfce64bac1ee43c88be8d383' THEN
        RAISE EXCEPTION 'fr075 c51: refused, protect_platform_fee_payment() is not the reviewed FR-075 version';
    END IF;
    IF md5(pg_get_functiondef('public.protect_payment_write()'::regprocedure)) <> 'bfe5204c80f2e9db882e1dbb74377b06' THEN
        RAISE EXCEPTION 'fr075 c51: refused, protect_payment_write() is not the reviewed version';
    END IF;
    RAISE NOTICE 'fr075 c51: pre-checks passed';
END
$fr075_c51_pre$;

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
    -- C51 (2026-12-16): only the transitions the fee-payment service makes. Succeeded, Failed and
    -- Reversed are final; RefundPending only moves to Reversed. An unchanged status stays allowed.
    IF NEW."Status" IS DISTINCT FROM OLD."Status"
       AND NOT ((OLD."Status" = 'Pending' AND NEW."Status" IN ('Succeeded', 'Failed', 'RefundPending'))
                OR (OLD."Status" = 'RefundPending' AND NEW."Status" = 'Reversed')) THEN
        RAISE EXCEPTION 'clinic_fee_payment_status_transition_not_allowed';
    END IF;
    -- A recorded reason, and the time the provider lost its record, never change and are never cleared.
    IF OLD."StatusReason" IS NOT NULL AND NEW."StatusReason" IS DISTINCT FROM OLD."StatusReason" THEN
        RAISE EXCEPTION 'clinic_fee_payment_status_reason_is_immutable';
    END IF;
    IF OLD."RecordLostAt" IS NOT NULL AND NEW."RecordLostAt" IS DISTINCT FROM OLD."RecordLostAt" THEN
        RAISE EXCEPTION 'clinic_fee_payment_record_lost_is_immutable';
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

DO $fr075_c51_post$
DECLARE
    fn CONSTANT regprocedure := 'public.protect_platform_fee_payment()'::regprocedure;
    got text := md5(pg_get_functiondef('public.protect_platform_fee_payment()'::regprocedure));
BEGIN
    IF got <> '6779b334081592e9613ad987a02a26e4' THEN
        RAISE EXCEPTION 'fr075 c51: verification failed, new definition fingerprint %', got;
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_proc AS p
        WHERE p.oid = fn AND p.prosecdef AND p.proowner = 'postgres'::regrole
          AND p.proconfig = ARRAY['search_path=pg_catalog, public, pg_temp']
          AND p.proacl = ARRAY['postgres=X/postgres']::aclitem[]) THEN
        RAISE EXCEPTION 'fr075 c51: verification failed, owner, SECURITY DEFINER, search_path or privileges changed';
    END IF;
    IF md5(pg_get_functiondef('public.protect_payment_write()'::regprocedure)) <> 'bfe5204c80f2e9db882e1dbb74377b06' THEN
        RAISE EXCEPTION 'fr075 c51: verification failed, protect_payment_write() changed';
    END IF;
    IF (SELECT string_agg(t.tgname || ':' || t.tgfoid::regproc::text || ':' || t.tgenabled::text, ',' ORDER BY t.tgname)
        FROM pg_trigger AS t WHERE t.tgrelid = 'public."Payments"'::regclass AND NOT t.tgisinternal)
       IS DISTINCT FROM 'payments_protect_write:protect_payment_write:O,payments_protect_write_platform_fee:protect_platform_fee_payment:O' THEN
        RAISE EXCEPTION 'fr075 c51: verification failed, Payments triggers changed';
    END IF;
    RAISE NOTICE 'fr075 c51: protect_platform_fee_payment() replaced and verified';
END
$fr075_c51_post$;

COMMIT;
