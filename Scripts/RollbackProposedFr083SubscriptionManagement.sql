-- FR-083 rollback (proposed): removes only what Scripts/ProposedFr083SubscriptionManagement.sql installed.
-- STATUS: PROPOSED, NOT APPLIED. Isolated project oyfkgluxjnflnppkijyb only, with owner approval, and only together
-- with a return to an API build without FR-083 (the FR-083 build maps the new columns and table).
-- Run as the database owner with psql -v ON_ERROR_STOP=1.
--
-- No user, subscription or payment row is deleted or changed. To guarantee that, it REFUSES (and changes nothing)
-- while any FR-083 data exists that the rollback would lose or that the old schema cannot hold:
--   * any SubscriptionPeriods row (Paid/Granted history would be lost with the table);
--   * any Subscriptions row in Status 'Pending' (the restored CK_Subscriptions_Status cannot hold it);
--   * any Subscriptions row with UserCancelledAt or AdminCancelledAt set (the cancellation record would be lost).
-- Limitations: such data must first be exported and resolved by the owner (manual reconciliation; this script never
-- does it). Subscription payments (Purpose 'Subscription') are kept as they are; after the rollback they are only
-- protected by the existing protect_payment_write rules. Pre-existing objects (protect_payment_write, the
-- Subscriptions RLS policies, grants) are not touched.

BEGIN;
SET LOCAL lock_timeout = '10s';

LOCK TABLE public."Subscriptions", public."Payments" IN SHARE ROW EXCLUSIVE MODE;

DO $pre$
DECLARE
    problems text := '';
BEGIN
    IF to_regclass('public."SubscriptionPeriods"') IS NOT NULL
       AND EXISTS (SELECT 1 FROM public."SubscriptionPeriods") THEN
        problems := problems || 'SubscriptionPeriods has rows (history would be lost); ';
    END IF;
    IF EXISTS (SELECT 1 FROM public."Subscriptions" WHERE "Status" = 'Pending') THEN
        problems := problems || 'a Subscriptions row is Pending; ';
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Subscriptions'
               AND column_name = 'UserCancelledAt')
       AND EXISTS (SELECT 1 FROM public."Subscriptions" WHERE "UserCancelledAt" IS NOT NULL) THEN
        problems := problems || 'a user renewal cancellation is recorded; ';
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Subscriptions'
               AND column_name = 'AdminCancelledAt')
       AND EXISTS (SELECT 1 FROM public."Subscriptions" WHERE "AdminCancelledAt" IS NOT NULL) THEN
        problems := problems || 'an administrator cancellation is recorded; ';
    END IF;
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr083 rollback: %nothing changed', problems;
    END IF;
END
$pre$;

DROP INDEX IF EXISTS public."UX_Payments_OnePendingSubscriptionAttempt";
DROP TRIGGER IF EXISTS payments_protect_subscription ON public."Payments";
DROP FUNCTION IF EXISTS public.protect_subscription_payment();
DROP TRIGGER IF EXISTS subscriptions_require_period ON public."Subscriptions";
DROP FUNCTION IF EXISTS public.require_subscription_period();
DROP TRIGGER IF EXISTS subscriptions_protect_write ON public."Subscriptions";
DROP FUNCTION IF EXISTS public.protect_subscription_write();
-- The table is empty (checked above), so dropping it loses no row.
DROP TABLE IF EXISTS public."SubscriptionPeriods";
DROP FUNCTION IF EXISTS public.protect_subscription_period_write();
ALTER TABLE public."Subscriptions" DROP COLUMN IF EXISTS "AdminCancelledAt";
ALTER TABLE public."Subscriptions" DROP COLUMN IF EXISTS "UserCancelledAt";
ALTER TABLE public."Subscriptions" DROP CONSTRAINT IF EXISTS "CK_Subscriptions_Status";
ALTER TABLE public."Subscriptions" ADD CONSTRAINT "CK_Subscriptions_Status"
    CHECK ("Status" IN ('Active', 'Expired', 'Cancelled'));

DO $post$
BEGIN
    IF to_regclass('public."SubscriptionPeriods"') IS NOT NULL
       OR to_regclass('public."UX_Payments_OnePendingSubscriptionAttempt"') IS NOT NULL
       OR EXISTS (SELECT 1 FROM pg_trigger WHERE NOT tgisinternal AND tgname IN
                  ('subscriptions_protect_write', 'subscriptions_require_period', 'payments_protect_subscription'))
       OR EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Subscriptions'
                  AND column_name IN ('UserCancelledAt', 'AdminCancelledAt')) THEN
        RAISE EXCEPTION 'fr083 rollback: an FR-083 object is still present';
    END IF;
    RAISE NOTICE 'fr083 rollback: verified';
END
$post$;

COMMIT;
