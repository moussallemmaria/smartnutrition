-- FR-083 (proposed working label) Subscription Management: schema for owner review.
-- STATUS: PROPOSED, NOT APPLIED. Isolated project oyfkgluxjnflnppkijyb only, after explicit approval.
-- Never run on the shared project. Run as the database owner with psql -v ON_ERROR_STOP=1.
-- The EF migration 20261223184551_AddSubscriptionManagement mirrors these objects (columns, check constraints,
-- named keys and indexes); DatabaseMigrationRunner.TargetMigration stays pinned and no __EFMigrationsHistory row
-- is created. The triggers, constraint trigger and RLS policy exist only here.
-- Nothing here disables or weakens RLS, triggers, constraints or payment protections: it adds rules.
-- One transaction: any failure rolls everything back. Rollback: Scripts/RollbackProposedFr083SubscriptionManagement.sql.

BEGIN;
SET LOCAL lock_timeout = '10s';

-- 0. Prerequisites. Refuses (and changes nothing) unless the FR-069 / NFR-004 objects this script relies on exist,
--    and unless FR-083 is not already installed.
DO $pre$
DECLARE
    problems text := '';
BEGIN
    IF to_regclass('public."Subscriptions"') IS NULL OR to_regclass('public."Payments"') IS NULL
       OR to_regclass('public."Users"') IS NULL THEN
        problems := problems || 'Subscriptions, Payments or Users is missing; ';
    END IF;
    IF to_regprocedure('public.is_trusted_backend()') IS NULL THEN
        problems := problems || 'public.is_trusted_backend() is missing; ';
    END IF;
    IF to_regprocedure('public.is_admin()') IS NULL THEN
        problems := problems || 'public.is_admin() is missing; ';
    END IF;
    IF to_regprocedure('public.protect_payment_write()') IS NULL THEN
        problems := problems || 'public.protect_payment_write() (FR-069 payment protection) is missing; ';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'smartnutrition_trusted' AND rolbypassrls) THEN
        problems := problems || 'smartnutrition_trusted must exist with BYPASSRLS; ';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                   WHERE conrelid = 'public."Subscriptions"'::regclass AND conname = 'CK_Subscriptions_Status') THEN
        problems := problems || 'CK_Subscriptions_Status is missing; ';
    END IF;
    IF EXISTS (SELECT 1 FROM public."Subscriptions" WHERE "Status" NOT IN ('Active', 'Expired', 'Cancelled')) THEN
        problems := problems || 'a Subscriptions row has an unexpected Status; ';
    END IF;
    IF to_regclass('public."SubscriptionPeriods"') IS NOT NULL THEN
        problems := problems || 'SubscriptionPeriods already exists (FR-083 already applied?); ';
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'Subscriptions'
               AND column_name IN ('UserCancelledAt', 'AdminCancelledAt')) THEN
        problems := problems || 'a FR-083 Subscriptions column already exists; ';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_trigger WHERE NOT tgisinternal AND tgname IN
               ('subscriptions_protect_write', 'subscriptions_require_period', 'subscription_periods_protect_write',
                'payments_protect_subscription')) THEN
        problems := problems || 'a FR-083 trigger already exists; ';
    END IF;
    IF to_regclass('public."UX_Payments_OnePendingSubscriptionAttempt"') IS NOT NULL THEN
        problems := problems || 'UX_Payments_OnePendingSubscriptionAttempt already exists; ';
    END IF;
    IF EXISTS (SELECT 1 FROM public."Payments" WHERE "Purpose" = 'Subscription' AND "Status" = 'Pending'
               GROUP BY "UserID" HAVING count(*) > 1) THEN
        problems := problems || 'a user has more than one Pending subscription payment; ';
    END IF;
    IF problems <> '' THEN
        RAISE EXCEPTION 'fr083 apply: %nothing changed', problems;
    END IF;
END
$pre$;

-- 1. Pending status (D8): a checkout's subscription. PlanAccess grants Premium only for Active rows.
--    The new set is a superset of the old one, so every existing row stays valid.
ALTER TABLE public."Subscriptions" DROP CONSTRAINT "CK_Subscriptions_Status";
ALTER TABLE public."Subscriptions" ADD CONSTRAINT "CK_Subscriptions_Status"
    CHECK ("Status" IN ('Active', 'Expired', 'Cancelled', 'Pending'));

-- 2. User cancellation (D6, C2): recorded separately; the row stays Active until EndDate.
ALTER TABLE public."Subscriptions" ADD COLUMN "UserCancelledAt" timestamp with time zone NULL;
-- Approved 2026-12-23: when an administrator ended Premium early. EndDate keeps the original scheduled end.
ALTER TABLE public."Subscriptions" ADD COLUMN "AdminCancelledAt" timestamp with time zone NULL;

-- 3. Per-period provenance (C3, C8): each month records Paid (with its payment) or Granted (admin and reason).
--    Key and foreign-key names match the EF model (ON DELETE RESTRICT, as in the migration).
CREATE TABLE public."SubscriptionPeriods" (
    "SubscriptionPeriodID" uuid NOT NULL,
    "SubscriptionID" uuid NOT NULL,
    "StartDate" date NOT NULL,
    "EndDate" date NOT NULL,
    "Source" character varying(10) NOT NULL,
    "PaymentID" uuid NULL,
    "GrantedByUserID" uuid NULL,
    "Reason" character varying(500) NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_SubscriptionPeriods" PRIMARY KEY ("SubscriptionPeriodID"),
    CONSTRAINT "FK_SubscriptionPeriods_Subscriptions_SubscriptionID" FOREIGN KEY ("SubscriptionID")
        REFERENCES public."Subscriptions" ("SubscriptionID") ON DELETE RESTRICT,
    CONSTRAINT "FK_SubscriptionPeriods_Payments_PaymentID" FOREIGN KEY ("PaymentID")
        REFERENCES public."Payments" ("PaymentID") ON DELETE RESTRICT,
    CONSTRAINT "FK_SubscriptionPeriods_Users_GrantedByUserID" FOREIGN KEY ("GrantedByUserID")
        REFERENCES public."Users" ("UserID") ON DELETE RESTRICT,
    CONSTRAINT "CK_SubscriptionPeriods_Source" CHECK ("Source" IN ('Paid', 'Granted')),
    CONSTRAINT "CK_SubscriptionPeriods_Dates" CHECK ("StartDate" <= "EndDate"),
    CONSTRAINT "CK_SubscriptionPeriods_Provenance" CHECK (
        ("Source" = 'Paid' AND "PaymentID" IS NOT NULL AND "GrantedByUserID" IS NULL)
        OR ("Source" = 'Granted' AND "PaymentID" IS NULL AND "Reason" IS NOT NULL))
);
CREATE UNIQUE INDEX "IX_SubscriptionPeriods_PaymentID" ON public."SubscriptionPeriods" ("PaymentID")
    WHERE "PaymentID" IS NOT NULL;
CREATE INDEX "IX_SubscriptionPeriods_SubscriptionID_StartDate" ON public."SubscriptionPeriods" ("SubscriptionID", "StartDate");
CREATE INDEX "IX_SubscriptionPeriods_GrantedByUserID" ON public."SubscriptionPeriods" ("GrantedByUserID");

-- M1: periods hold the granting administrator and the reason, so direct reads are for platform administrators only
-- (public.is_admin() is Role = 'Admin'; clinic administrators and dietitians are not included). Users see their
-- own Paid/Granted history only through the API, which reads with the trusted login and returns dates and source.
-- Nobody but the trusted backend writes.
ALTER TABLE public."SubscriptionPeriods" ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public."SubscriptionPeriods" FROM PUBLIC, anon;
REVOKE INSERT, UPDATE, DELETE, TRUNCATE ON TABLE public."SubscriptionPeriods" FROM authenticated;
GRANT SELECT ON TABLE public."SubscriptionPeriods" TO authenticated;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public."SubscriptionPeriods" TO smartnutrition_trusted;
CREATE POLICY subscription_periods_admin_read ON public."SubscriptionPeriods" FOR SELECT TO authenticated
    USING (public.is_admin());

-- 4. Subscription writes (D2, D3, D8): trusted backend only. Pending -> Active only with a verified Succeeded
--    subscription payment (checked when the row changes; the API saves the payment first, in the same
--    transaction). An Active row may also be inserted directly (administrator grant, D7); section 5 then
--    requires a period for it before the transaction commits.
CREATE OR REPLACE FUNCTION public.protect_subscription_write()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp AS $$
BEGIN
    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'subscription_writes_require_trusted_backend';
    END IF;
    IF TG_OP = 'UPDATE' AND OLD."Status" = 'Pending' AND NEW."Status" = 'Active'
       AND NOT EXISTS (SELECT 1 FROM public."Payments" p
                       WHERE p."SubscriptionID" = NEW."SubscriptionID" AND p."Purpose" = 'Subscription'
                         AND p."Status" = 'Succeeded' AND p."VerifiedAt" IS NOT NULL) THEN
        RAISE EXCEPTION 'subscription_activation_requires_verified_payment';
    END IF;
    IF TG_OP = 'INSERT' AND NEW."Status" NOT IN ('Pending', 'Active') THEN
        RAISE EXCEPTION 'subscription_insert_status_not_allowed';
    END IF;
    -- Admin cancellation date: never set on insert; set only together with Active -> Cancelled; then immutable.
    IF TG_OP = 'INSERT' AND NEW."AdminCancelledAt" IS NOT NULL THEN
        RAISE EXCEPTION 'subscription_admin_cancellation_not_allowed_on_insert';
    END IF;
    IF TG_OP = 'UPDATE' AND OLD."AdminCancelledAt" IS NOT NULL
       AND NEW."AdminCancelledAt" IS DISTINCT FROM OLD."AdminCancelledAt" THEN
        RAISE EXCEPTION 'subscription_admin_cancellation_is_immutable';
    END IF;
    IF TG_OP = 'UPDATE' AND OLD."AdminCancelledAt" IS NULL AND NEW."AdminCancelledAt" IS NOT NULL
       AND NOT (OLD."Status" = 'Active' AND NEW."Status" = 'Cancelled') THEN
        RAISE EXCEPTION 'subscription_admin_cancellation_requires_cancel';
    END IF;
    RETURN COALESCE(NEW, OLD);
END $$;
DROP TRIGGER IF EXISTS subscriptions_protect_write ON public."Subscriptions";
CREATE TRIGGER subscriptions_protect_write BEFORE INSERT OR UPDATE OR DELETE ON public."Subscriptions"
    FOR EACH ROW EXECUTE FUNCTION public.protect_subscription_write();

-- 5. M2: a subscription that becomes Active from now on (inserted Active, or moved to Active from another status)
--    must have at least one Paid or Granted period when the transaction commits. Deferred, so the period may be
--    inserted after the subscription row in the same transaction (grant and paid activation both do this).
--    Existing rows are never checked: the trigger fires only on new writes, and an update that keeps an existing
--    Active row Active (renewal, anonymisation, cancellation flags) is not a new activation. Existing Free and
--    Premium accounts (including Active rows from before FR-083 without periods) are therefore unaffected.
CREATE OR REPLACE FUNCTION public.require_subscription_period()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp AS $$
BEGIN
    IF NEW."Status" = 'Active'
       AND (TG_OP = 'INSERT' OR OLD."Status" IS DISTINCT FROM 'Active')
       AND EXISTS (SELECT 1 FROM public."Subscriptions" s
                   WHERE s."SubscriptionID" = NEW."SubscriptionID" AND s."Status" = 'Active')
       AND NOT EXISTS (SELECT 1 FROM public."SubscriptionPeriods" p WHERE p."SubscriptionID" = NEW."SubscriptionID") THEN
        RAISE EXCEPTION 'active_subscription_requires_period';
    END IF;
    RETURN NULL;
END $$;
CREATE CONSTRAINT TRIGGER subscriptions_require_period AFTER INSERT OR UPDATE ON public."Subscriptions"
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW EXECUTE FUNCTION public.require_subscription_period();

-- 6. Periods: trusted backend only; a Paid period needs its verified Succeeded subscription payment.
CREATE OR REPLACE FUNCTION public.protect_subscription_period_write()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp AS $$
BEGIN
    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'subscription_writes_require_trusted_backend';
    END IF;
    IF TG_OP = 'INSERT' AND NEW."Source" = 'Paid' AND NOT EXISTS (
        SELECT 1 FROM public."Payments" p
        WHERE p."PaymentID" = NEW."PaymentID" AND p."SubscriptionID" = NEW."SubscriptionID"
          AND p."Purpose" = 'Subscription' AND p."Status" = 'Succeeded' AND p."VerifiedAt" IS NOT NULL) THEN
        RAISE EXCEPTION 'paid_period_requires_verified_payment';
    END IF;
    RETURN COALESCE(NEW, OLD);
END $$;
CREATE TRIGGER subscription_periods_protect_write BEFORE INSERT OR UPDATE OR DELETE ON public."SubscriptionPeriods"
    FOR EACH ROW EXECUTE FUNCTION public.protect_subscription_period_write();

-- 7. Subscription payments. Runs alongside the existing protect_payment_write, which already requires the trusted
--    backend for every payment write and refuses Refunded -> Succeeded. Its other rules are AppointmentDeposit-only,
--    so this trigger gives Subscription payments the equivalent protection. It returns at once for deposit and fee
--    rows (first check), so appointment-payment and clinic-fee protections are unchanged.
CREATE OR REPLACE FUNCTION public.protect_subscription_payment()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp AS $$
BEGIN
    IF (TG_OP = 'INSERT' AND NEW."Purpose" IS DISTINCT FROM 'Subscription')
       OR (TG_OP IN ('UPDATE', 'DELETE') AND OLD."Purpose" IS DISTINCT FROM 'Subscription'
           AND (TG_OP = 'DELETE' OR NEW."Purpose" IS DISTINCT FROM 'Subscription')) THEN
        RETURN COALESCE(NEW, OLD);
    END IF;

    -- A deposit or fee row can never be turned into a subscription payment, or the reverse.
    IF TG_OP = 'UPDATE' AND NEW."Purpose" IS DISTINCT FROM OLD."Purpose" THEN
        RAISE EXCEPTION 'payment_details_are_immutable';
    END IF;

    -- An unresolved payment still needs its provider record (confirmation or reversal).
    IF TG_OP = 'DELETE' THEN
        IF OLD."Status" IN ('Pending', 'RefundPending') THEN
            RAISE EXCEPTION 'payment_unresolved_cannot_be_deleted';
        END IF;
        RETURN OLD;
    END IF;

    -- D2, D3, D8: a new attempt is exactly USD 25.00, Pending, with a provider reference and one subscription.
    IF TG_OP = 'INSERT' THEN
        IF NEW."Amount" <> 25.00 OR NEW."Currency" <> 'USD'
           OR NEW."Provider" IS NULL OR NEW."ProviderReference" IS NULL
           OR NEW."Status" <> 'Pending' OR NEW."SubscriptionID" IS NULL
           OR NEW."AttemptExpiresAt" IS NULL OR NEW."ReversalReference" IS NOT NULL THEN
            RAISE EXCEPTION 'subscription_payment_must_be_pending_usd_25';
        END IF;
        RETURN NEW;
    END IF;

    -- Details are fixed once created.
    IF NEW."Amount" IS DISTINCT FROM OLD."Amount"
       OR NEW."Currency" IS DISTINCT FROM OLD."Currency"
       OR NEW."Method" IS DISTINCT FROM OLD."Method"
       OR NEW."Provider" IS DISTINCT FROM OLD."Provider"
       OR NEW."SubscriptionID" IS DISTINCT FROM OLD."SubscriptionID"
       OR NEW."AppointmentID" IS DISTINCT FROM OLD."AppointmentID"
       OR NEW."ClinicID" IS DISTINCT FROM OLD."ClinicID"
       OR NEW."ClinicPlatformFeeID" IS DISTINCT FROM OLD."ClinicPlatformFeeID"
       OR NEW."CreatedAt" IS DISTINCT FROM OLD."CreatedAt"
       OR NEW."AttemptExpiresAt" IS DISTINCT FROM OLD."AttemptExpiresAt"
       OR (NEW."UserID" IS DISTINCT FROM OLD."UserID" AND NEW."UserID" IS NOT NULL)
       OR (NEW."ProviderReference" IS DISTINCT FROM OLD."ProviderReference" AND NEW."ProviderReference" IS NOT NULL)
       OR (NEW."ReversalReference" IS DISTINCT FROM OLD."ReversalReference" AND OLD."ReversalReference" IS NOT NULL
           AND NEW."ReversalReference" IS NOT NULL) THEN
        RAISE EXCEPTION 'payment_details_are_immutable';
    END IF;

    -- FR-004 anonymisation (UserID, ProviderReference and ReversalReference cleared to NULL) only once the payment
    -- is resolved; DeletionSql runs it only after UnresolvedDepositCount is zero.
    IF NEW."Status" IN ('Pending', 'RefundPending')
       AND ((OLD."UserID" IS NOT NULL AND NEW."UserID" IS NULL)
            OR (OLD."ProviderReference" IS NOT NULL AND NEW."ProviderReference" IS NULL)) THEN
        RAISE EXCEPTION 'payment_reference_required_until_resolved';
    END IF;

    -- A reversal reference is recorded only with the RefundPending -> Reversed move (refund reversal).
    IF OLD."ReversalReference" IS NULL AND NEW."ReversalReference" IS NOT NULL
       AND NOT (OLD."Status" = 'RefundPending' AND NEW."Status" = 'Reversed') THEN
        RAISE EXCEPTION 'payment_reversal_reference_requires_reversal';
    END IF;

    -- Allowed moves: Pending -> Succeeded, Failed or RefundPending; RefundPending -> Reversed.
    IF NEW."Status" IS DISTINCT FROM OLD."Status"
       AND NOT ((OLD."Status" = 'Pending' AND NEW."Status" IN ('Succeeded', 'Failed', 'RefundPending'))
                OR (OLD."Status" = 'RefundPending' AND NEW."Status" = 'Reversed')) THEN
        RAISE EXCEPTION 'payment_status_transition_not_allowed';
    END IF;

    IF NEW."Status" IS DISTINCT FROM OLD."Status"
       AND NEW."Status" IN ('Failed', 'RefundPending') AND NEW."StatusReason" IS NULL THEN
        RAISE EXCEPTION 'payment_status_reason_required';
    END IF;

    -- D8: Succeeded only after the backend confirmed the payment with the provider.
    IF NEW."Status" = 'Succeeded' AND OLD."Status" IS DISTINCT FROM 'Succeeded' AND NEW."VerifiedAt" IS NULL THEN
        RAISE EXCEPTION 'subscription_payment_requires_provider_verification';
    END IF;

    RETURN NEW;
END $$;
CREATE TRIGGER payments_protect_subscription BEFORE INSERT OR UPDATE OR DELETE ON public."Payments"
    FOR EACH ROW EXECUTE FUNCTION public.protect_subscription_payment();

-- 8. M4: one open subscription checkout per user (also in the EF model and migration).
CREATE UNIQUE INDEX "UX_Payments_OnePendingSubscriptionAttempt" ON public."Payments" ("UserID")
    WHERE "Purpose" = 'Subscription' AND "Status" = 'Pending';

-- Trigger functions run with their owner's rights; nobody calls them directly.
REVOKE ALL ON FUNCTION public.protect_subscription_write() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.require_subscription_period() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.protect_subscription_period_write() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.protect_subscription_payment() FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.protect_subscription_write() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.require_subscription_period() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.protect_subscription_period_write() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.protect_subscription_payment() TO smartnutrition_trusted;

-- 9. Post-check: every object is present before the transaction commits.
DO $post$
BEGIN
    IF to_regclass('public."SubscriptionPeriods"') IS NULL
       OR to_regclass('public."UX_Payments_OnePendingSubscriptionAttempt"') IS NULL
       OR (SELECT count(*) FROM pg_trigger WHERE NOT tgisinternal AND tgname IN
           ('subscriptions_protect_write', 'subscriptions_require_period', 'subscription_periods_protect_write',
            'payments_protect_subscription')) <> 4
       OR NOT EXISTS (SELECT 1 FROM pg_policies WHERE schemaname = 'public' AND tablename = 'SubscriptionPeriods'
                      AND policyname = 'subscription_periods_admin_read') THEN
        RAISE EXCEPTION 'fr083 apply: verification failed; nothing changed';
    END IF;
    RAISE NOTICE 'fr083 apply: verified';
END
$post$;

COMMIT;
