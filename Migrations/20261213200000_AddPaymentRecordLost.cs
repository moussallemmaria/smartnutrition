using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SmartNutrition.Data;

#nullable disable

namespace SmartNutrition.Migrations;

/// <summary>
/// FR-069 Phase A, approved option (b): simulator record loss is recorded separately from the reason.
/// <list type="bullet">
/// <item>Payments gains RecordLostAt (nullable timestamp, no default). Existing rows keep NULL.</item>
/// <item>CK_Payments_RecordLostAt: it is empty unless the payment is RefundPending or Reversed.</item>
/// </list>
/// The trigger rules (a recorded reason never changes, RecordLostAt is set once and only on a payment
/// that stays RefundPending, a payment whose record was lost is Reversed only with a reversal
/// reference, a RefundPending payment never has the reason ProviderRecordLost) live outside EF, in the
/// companion script Scripts/ApplyPaymentRecordLost.sql, which also performs everything below
/// idempotently and verifies that existing appointments and payments are unchanged. It needs the FR-068
/// and FR-069 scripts first. Apply it before deploying code that uses RecordLostAt.
///
/// DatabaseMigrationRunner.TargetMigration stays pinned earlier, so migrate-database does not apply this.
///
/// Rollback (Down) runs in one transaction and is refused, changing nothing, when:
/// <list type="number">
/// <item>public.protect_payment_write() still contains the record-loss rules. Down cannot restore it
/// (triggers live outside EF), and that function reads the column Down removes, so every payment
/// write would fail. Restore the FR-069 function from Scripts/ApplyPaymentAttempts.sql first.</item>
/// <item>Any payment has a RecordLostAt value.</item>
/// </list>
/// So Down only succeeds while no record loss has been recorded, and no reconciliation evidence is lost.
/// </summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261213200000_AddPaymentRecordLost")]
public partial class AddPaymentRecordLost : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE public."Payments"
                ADD COLUMN IF NOT EXISTS "RecordLostAt" timestamp with time zone NULL;

            ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_RecordLostAt";
            ALTER TABLE public."Payments" ADD CONSTRAINT "CK_Payments_RecordLostAt"
                CHECK ("RecordLostAt" IS NULL OR "Status" IN ('RefundPending', 'Reversed'));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Refuses (and changes nothing) unless no record loss is recorded and the FR-069 function is
        // back; see the class summary. The data query is dynamic so the guard also works when the
        // column is already gone.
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
                IF function_source LIKE '%RecordLostAt%' THEN
                    RAISE EXCEPTION 'fr069r rollback refused: protect_payment_write still has the record-loss rules; restore the FR-069 function from Scripts/ApplyPaymentAttempts.sql first';
                END IF;

                IF EXISTS (
                    SELECT 1 FROM information_schema.columns
                    WHERE table_schema = 'public' AND table_name = 'Payments' AND column_name = 'RecordLostAt'
                ) THEN
                    EXECUTE 'SELECT count(*) FROM public."Payments" WHERE "RecordLostAt" IS NOT NULL' INTO found;
                    IF found > 0 THEN
                        RAISE EXCEPTION 'fr069r rollback refused: % payments have RecordLostAt', found;
                    END IF;
                END IF;
            END
            $rollback_guard$;

            ALTER TABLE public."Payments" DROP CONSTRAINT IF EXISTS "CK_Payments_RecordLostAt";
            ALTER TABLE public."Payments" DROP COLUMN IF EXISTS "RecordLostAt";
            """);
    }
}
