using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SmartNutrition.Data;

#nullable disable

namespace SmartNutrition.Migrations;

/// <summary>
/// FR-070 payment confirmation emails. Adds PaymentConfirmationEmails: one row per payment whose confirmation
/// email was claimed (the payment ID is the key), so a confirmation is sent at most once however often
/// callbacks or verifications repeat. No address or other personal data is stored. Deleting a payment row
/// (FR-004) removes its row. Row-level security is on with no policy: only the trusted login can use it.
///
/// The companion script Scripts/ApplyPaymentConfirmationEmails.sql contains the same schema statements in one
/// checked transaction. Payments, appointments, triggers and existing grants are not changed.
///
/// DatabaseMigrationRunner.TargetMigration stays pinned earlier, so migrate-database does not apply this.
///
/// Rollback (Down) is refused, changing nothing, while any confirmation email has been recorded as sent, so
/// the evidence that a payer was already emailed is never lost.
/// </summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261214120000_AddPaymentConfirmationEmails")]
public partial class AddPaymentConfirmationEmails : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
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
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DO $rollback_guard$
            BEGIN
                IF to_regclass('public."PaymentConfirmationEmails"') IS NOT NULL THEN
                    IF EXISTS (SELECT 1 FROM public."PaymentConfirmationEmails" WHERE "Status" = 'Sent') THEN
                        RAISE EXCEPTION 'FR-070 rollback refused: confirmation emails have been sent.';
                    END IF;
                END IF;
            END
            $rollback_guard$;

            DROP TABLE IF EXISTS public."PaymentConfirmationEmails";
            """);
    }
}
