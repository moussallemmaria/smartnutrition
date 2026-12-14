-- FR-070 Payment History and Receipts: payment confirmation emails.
-- Companion script for EF migration 20261214120000_AddPaymentConfirmationEmails.
--
-- Adds public."PaymentConfirmationEmails": one row per payment whose confirmation email was claimed, keyed by
-- the payment, so a confirmation is sent at most once however often callbacks or verifications repeat. It
-- holds no address or other personal data. Deleting a payment row (FR-004) removes its row.
--
-- Needs Scripts/ApplyPaymentAttempts.sql (FR-069) first. Idempotent, one transaction: any failed check rolls
-- everything back. Only the isolated test project may be targeted. Do not run it against the shared or
-- production Supabase project without separate, explicit team approval.
--
-- It does not change Payments, Appointments, PaymentCallbackEvents, any trigger or function, any existing
-- RLS policy or grant, or __EFMigrationsHistory.

BEGIN;

DO $checks$
BEGIN
    IF to_regclass('public."PaymentCallbackEvents"') IS NULL THEN
        RAISE EXCEPTION 'FR-069 is not applied: run Scripts/ApplyPaymentAttempts.sql first.';
    END IF;
END
$checks$;

CREATE TEMP TABLE fr070_before ON COMMIT DROP AS
SELECT
    (SELECT count(*) FROM public."Payments") AS payment_count,
    (SELECT md5(coalesce(string_agg(concat_ws('|', "PaymentID", "Status", "Amount", "Currency", "UpdatedAt"),
        ',' ORDER BY "PaymentID"), '')) FROM public."Payments") AS payment_hash,
    (SELECT count(*) FROM public."Appointments") AS appointment_count;

CREATE TABLE IF NOT EXISTS public."PaymentConfirmationEmails" (
    "PaymentID" uuid NOT NULL,
    "Status" character varying(10) NOT NULL,
    "Attempts" integer NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "LastAttemptAt" timestamp with time zone NOT NULL,
    "SentAt" timestamp with time zone NULL,
    CONSTRAINT "PK_PaymentConfirmationEmails" PRIMARY KEY ("PaymentID"),
    CONSTRAINT "FK_PaymentConfirmationEmails_Payments_PaymentID" FOREIGN KEY ("PaymentID")
        REFERENCES public."Payments" ("PaymentID") ON DELETE CASCADE,
    CONSTRAINT "CK_PaymentConfirmationEmails_Status" CHECK ("Status" IN ('Sending', 'Sent', 'Failed')),
    CONSTRAINT "CK_PaymentConfirmationEmails_Attempts" CHECK ("Attempts" >= 0)
);

ALTER TABLE public."PaymentConfirmationEmails" ENABLE ROW LEVEL SECURITY;

-- Supabase default privileges would otherwise give client roles access to a new table.
DO $grants$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'anon') THEN
        REVOKE ALL ON public."PaymentConfirmationEmails" FROM anon;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'authenticated') THEN
        REVOKE ALL ON public."PaymentConfirmationEmails" FROM authenticated;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'smartnutrition_api') THEN
        REVOKE ALL ON public."PaymentConfirmationEmails" FROM smartnutrition_api;
    END IF;
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'smartnutrition_trusted') THEN
        -- The email worker claims (INSERT) and records the result (UPDATE); it never deletes.
        REVOKE DELETE ON public."PaymentConfirmationEmails" FROM smartnutrition_trusted;
        GRANT SELECT, INSERT, UPDATE ON public."PaymentConfirmationEmails" TO smartnutrition_trusted;
    END IF;
END
$grants$;

DO $verify$
DECLARE
    before_row fr070_before%ROWTYPE;
BEGIN
    SELECT * INTO before_row FROM fr070_before;
    IF before_row.payment_count <> (SELECT count(*) FROM public."Payments")
       OR before_row.payment_hash <> (SELECT md5(coalesce(string_agg(concat_ws('|', "PaymentID", "Status", "Amount", "Currency", "UpdatedAt"),
            ',' ORDER BY "PaymentID"), '')) FROM public."Payments")
       OR before_row.appointment_count <> (SELECT count(*) FROM public."Appointments") THEN
        RAISE EXCEPTION 'FR-070: payments or appointments changed; rolling back.';
    END IF;
END
$verify$;

COMMIT;
