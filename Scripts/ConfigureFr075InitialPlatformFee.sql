-- FR-075 initial billing configuration, approved 2026-12-16. ISOLATED project oyfkgluxjnflnppkijyb only.
--
-- Records the first platform-wide monthly fee: 30.00 USD per clinic, effective January 2027, created by the
-- synthetic System Administrator 4ddf1eaa-e84f-446e-947d-c11d65ff7428. This is what PlatformFeeService.
-- ConfigureAsync does: the trusted backend login declares the Admin actor for this transaction and appends one
-- PlatformFeeSchedules row; protect_platform_fee_schedule() re-checks the actor, the month rules and stamps
-- CreatedByUserID and CreatedAt.
--
-- Clinics."BillingStartMonth" is NOT changed (it is immutable by design). The demo clinic's stored value
-- stays 2026-12-01; its first billed month is the later of that and the first price's month, i.e. January
-- 2027, and no December 2026 fee can be created because no price is in effect for December.
--
-- No fee, payment attempt or waiver is created. Refuses, changing nothing, unless the session is the trusted
-- login, the Admin exists, the demo clinic is as reviewed, and there is no price, fee or fee payment yet.

\set ON_ERROR_STOP on

BEGIN;
SET LOCAL lock_timeout = '10s';
SET LOCAL statement_timeout = '30s';

DO $fr075_price_pre$
BEGIN
    IF session_user <> 'smartnutrition_trusted' OR NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'fr075 price: refused, run through the trusted backend login only';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM public."Clinics"
                   WHERE "ClinicID" = '4c5619f1-1c87-4861-94bf-c5947ac29852' AND "BillingStartMonth" = DATE '2026-12-01')
       OR (SELECT count(*) FROM public."Clinics") <> 1 THEN
        RAISE EXCEPTION 'fr075 price: refused, clinics are not as reviewed (one demo clinic, billing start 2026-12-01)';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM public."Users"
                   WHERE "UserID" = '4ddf1eaa-e84f-446e-947d-c11d65ff7428' AND "Role" = 'Admin'
                     AND "Email" = 'fr075-platform-admin@smartnutrition.test') THEN
        RAISE EXCEPTION 'fr075 price: refused, the synthetic System Administrator is missing';
    END IF;
    IF EXISTS (SELECT 1 FROM public."PlatformFeeSchedules")
       OR EXISTS (SELECT 1 FROM public."ClinicPlatformFees")
       OR EXISTS (SELECT 1 FROM public."Payments" WHERE "Purpose" = 'ClinicPlatformFee') THEN
        RAISE EXCEPTION 'fr075 price: refused, a price, fee or fee payment already exists';
    END IF;
    IF date_trunc('month', now() AT TIME ZONE 'Asia/Beirut')::date <> DATE '2026-12-01' THEN
        RAISE EXCEPTION 'fr075 price: refused, the Beirut month is no longer December 2026; re-review first';
    END IF;
    IF md5(pg_get_functiondef('public.protect_platform_fee_payment()'::regprocedure)) <> '6779b334081592e9613ad987a02a26e4' THEN
        RAISE EXCEPTION 'fr075 price: refused, the C51-patched fee-payment rules are not in place';
    END IF;
    -- The Admin actor, transaction-local, exactly as PlatformFeeActorSession declares it.
    PERFORM set_config('smartnutrition.actor_user_id', '4ddf1eaa-e84f-446e-947d-c11d65ff7428', true);
    PERFORM set_config('smartnutrition.actor_role', 'Admin', true);
    RAISE NOTICE 'fr075 price: pre-checks passed';
END
$fr075_price_pre$;

INSERT INTO public."PlatformFeeSchedules" ("ScheduleID", "Amount", "Currency", "EffectiveMonth", "CreatedByUserID", "CreatedAt")
VALUES (gen_random_uuid(), 30.00, 'USD', DATE '2027-01-01', '4ddf1eaa-e84f-446e-947d-c11d65ff7428', now());

DO $fr075_price_post$
BEGIN
    IF (SELECT count(*) FROM public."PlatformFeeSchedules") <> 1
       OR NOT EXISTS (SELECT 1 FROM public."PlatformFeeSchedules"
                      WHERE "Amount" = 30.00 AND "Currency" = 'USD' AND "EffectiveMonth" = DATE '2027-01-01'
                        AND "CreatedByUserID" = '4ddf1eaa-e84f-446e-947d-c11d65ff7428') THEN
        RAISE EXCEPTION 'fr075 price: verification failed, the price history is not exactly as approved';
    END IF;
    IF EXISTS (SELECT 1 FROM public."PlatformFeeSchedules" WHERE "EffectiveMonth" <= DATE '2026-12-01') THEN
        RAISE EXCEPTION 'fr075 price: verification failed, a price would apply to December 2026';
    END IF;
    IF EXISTS (SELECT 1 FROM public."ClinicPlatformFees")
       OR EXISTS (SELECT 1 FROM public."Payments" WHERE "Purpose" = 'ClinicPlatformFee')
       OR NOT EXISTS (SELECT 1 FROM public."Clinics"
                      WHERE "ClinicID" = '4c5619f1-1c87-4861-94bf-c5947ac29852' AND "BillingStartMonth" = DATE '2026-12-01') THEN
        RAISE EXCEPTION 'fr075 price: verification failed, fees, fee payments or the clinic changed';
    END IF;
    RAISE NOTICE 'fr075 price: 30.00 USD from January 2027 recorded by the System Administrator; no fee created';
END
$fr075_price_post$;

COMMIT;
