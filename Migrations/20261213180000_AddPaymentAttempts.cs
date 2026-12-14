using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SmartNutrition.Data;

#nullable disable

namespace SmartNutrition.Migrations;

/// <summary>
/// FR-069 Payment Methods, Phase A (BR-055 to BR-063). Schema for payment attempts:
/// <list type="bullet">
/// <item>Payments gains StatusReason, AttemptExpiresAt, VerifiedAt, UpdatedAt, ReversalReference
/// (all nullable, no default) and ReversalAttempts (integer, constant default 0). Existing values
/// are not changed.</item>
/// <item>Payment statuses gain RefundPending and Reversed (BR-060). Refunded keeps its FR-065 meaning.</item>
/// <item>A provider reference is unique per provider, and an appointment has at most one Pending
/// deposit attempt (BR-058). UX_Payments_OneSucceededDeposit is unchanged.</item>
/// <item>PaymentCallbackEvents records accepted provider callbacks so a replay is ignored. Row-level
/// security is enabled with no policies and client roles get no access, so only the trusted backend
/// (which bypasses RLS) can use it, and only to read and insert: the log is append-only.</item>
/// </list>
/// The trigger rules (allowed status changes, fixed payment details, no Succeeded after the hold
/// ends) live with the other trigger definitions outside EF, in the companion script
/// Scripts/ApplyPaymentAttempts.sql, which also performs everything below idempotently and verifies
/// that existing appointments and payments are unchanged. Apply that script to a database before
/// deploying code that uses these columns.
///
/// DatabaseMigrationRunner.TargetMigration stays pinned earlier, so migrate-database does not apply this.
///
/// Rollback (Down) runs in one transaction and is refused, changing nothing, when:
/// <list type="number">
/// <item>public.protect_payment_write() still contains the FR-069 rules. Down cannot restore it
/// (triggers live outside EF), and the FR-069 function reads the columns Down removes, so every
/// payment write would fail. Restore the base function from Scripts/ProposedSupabaseAuthRlsAndStorage.sql
/// first.</item>
/// <item>Any payment is Pending, RefundPending or Reversed.</item>
/// <item>Any payment has a value in a new column (StatusReason, AttemptExpiresAt, VerifiedAt, UpdatedAt,
/// ReversalReference) or a ReversalAttempts other than 0.</item>
/// <item>PaymentCallbackEvents contains any row.</item>
/// </list>
/// So Down only succeeds while FR-069 has recorded nothing, and no payment history is ever lost.
/// </summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261213180000_AddPaymentAttempts")]
public partial class AddPaymentAttempts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE public."Payments"
                ADD COLUMN IF NOT EXISTS "StatusReason" character varying(40) NULL,
                ADD COLUMN IF NOT EXISTS "AttemptExpiresAt" timestamp with time zone NULL,
                ADD COLUMN IF NOT EXISTS "VerifiedAt" timestamp with time zone NULL,
                ADD COLUMN IF NOT EXISTS "UpdatedAt" timestamp with time zone NULL,
                ADD COLUMN IF NOT EXISTS "ReversalReference" character varying(160) NULL,
                -- A constant default: no table rewrite and no existing value is touched.
                ADD COLUMN IF NOT EXISTS "ReversalAttempts" integer NOT NULL DEFAULT 0;

            ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_Status";
            ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_Status"
                CHECK ("Status" IN ('Pending', 'Succeeded', 'Failed', 'Refunded', 'RefundPending', 'Reversed'));

            ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_StatusReason";
            ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_StatusReason"
                CHECK ("StatusReason" IN ('Declined', 'Abandoned', 'Expired', 'Superseded', 'ProviderRecordLost', 'ProviderUnavailable', 'AppointmentCancelled', 'LateAfterHold', 'Duplicate', 'AmountMismatch'));

            ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_ReversalAttempts";
            ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_ReversalAttempts"
                CHECK ("ReversalAttempts" >= 0);

            CREATE UNIQUE INDEX IF NOT EXISTS "UX_Payments_ProviderReference"
                ON public."Payments" ("Provider", "ProviderReference")
                WHERE "Provider" IS NOT NULL AND "ProviderReference" IS NOT NULL;

            CREATE UNIQUE INDEX IF NOT EXISTS "UX_Payments_OnePendingDepositAttempt"
                ON public."Payments" ("AppointmentID")
                WHERE "Purpose" = 'AppointmentDeposit' AND "Status" = 'Pending';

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
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Refuses (and changes nothing) unless FR-069 has recorded no data and the base trigger
        // function is back; see the class summary. Queries on the new columns are dynamic so the
        // guard also works on a partly applied schema.
        migrationBuilder.Sql(
            """
            DO $rollback_guard$
            DECLARE
                function_source text;
                found bigint;
            BEGIN
                SELECT prosrc INTO function_source
                FROM pg_proc
                WHERE oid = to_regprocedure('public.protect_payment_write()');
                IF function_source LIKE '%payment_status_transition_not_allowed%'
                   OR function_source LIKE '%StatusReason%' THEN
                    RAISE EXCEPTION 'fr069 rollback refused: protect_payment_write still has the FR-069 rules; restore the base function from Scripts/ProposedSupabaseAuthRlsAndStorage.sql first';
                END IF;

                SELECT count(*) INTO found FROM public."Payments"
                WHERE "Status" IN ('Pending', 'RefundPending', 'Reversed');
                IF found > 0 THEN
                    RAISE EXCEPTION 'fr069 rollback refused: % Pending, RefundPending or Reversed payments exist', found;
                END IF;

                IF EXISTS (
                    SELECT 1 FROM information_schema.columns
                    WHERE table_schema = 'public' AND table_name = 'Payments' AND column_name = 'StatusReason'
                ) THEN
                    EXECUTE 'SELECT count(*) FROM public."Payments"
                             WHERE "StatusReason" IS NOT NULL OR "AttemptExpiresAt" IS NOT NULL
                                OR "VerifiedAt" IS NOT NULL OR "UpdatedAt" IS NOT NULL
                                OR "ReversalReference" IS NOT NULL OR "ReversalAttempts" <> 0'
                    INTO found;
                    IF found > 0 THEN
                        RAISE EXCEPTION 'fr069 rollback refused: % payments have values in FR-069 columns', found;
                    END IF;
                END IF;

                IF to_regclass('public."PaymentCallbackEvents"') IS NOT NULL THEN
                    EXECUTE 'SELECT count(*) FROM public."PaymentCallbackEvents"' INTO found;
                    IF found > 0 THEN
                        RAISE EXCEPTION 'fr069 rollback refused: PaymentCallbackEvents has % rows', found;
                    END IF;
                END IF;
            END
            $rollback_guard$;

            DROP TABLE IF EXISTS public."PaymentCallbackEvents";

            DROP INDEX IF EXISTS public."UX_Payments_OnePendingDepositAttempt";
            DROP INDEX IF EXISTS public."UX_Payments_ProviderReference";

            ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_ReversalAttempts";
            ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_StatusReason";
            ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_Status";
            ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_Status"
                CHECK ("Status" IN ('Pending', 'Succeeded', 'Failed', 'Refunded'));

            ALTER TABLE public."Payments"
                DROP COLUMN IF EXISTS "ReversalAttempts",
                DROP COLUMN IF EXISTS "ReversalReference",
                DROP COLUMN IF EXISTS "UpdatedAt",
                DROP COLUMN IF EXISTS "VerifiedAt",
                DROP COLUMN IF EXISTS "AttemptExpiresAt",
                DROP COLUMN IF EXISTS "StatusReason";
            """);
    }
}
