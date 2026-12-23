using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SmartNutrition.Data;

#nullable disable

namespace SmartNutrition.Migrations;

/// <summary>
/// FR-068 Deposit (BR-052). Adds the nullable booking timestamp Appointments."CreatedAt" that starts
/// the 30-minute deposit hold. Existing appointments are not given an invented value: only rows that
/// are still PendingDeposit get the time this migration runs, so an open hold gets a full 30 minutes.
/// No other column, price, currency or deposit snapshot is changed.
///
/// The trigger rules (CreatedAt set from clock_timestamp() on insert, immutable afterwards, and no
/// PendingDeposit -> Booked after the hold ends) live with the other RLS/trigger definitions outside
/// EF, in the companion script Scripts/ApplyAppointmentHoldTimestamp.sql, which also performs the
/// column change and backfill below idempotently. Apply that script to a database before deploying
/// code that reads CreatedAt.
///
/// DatabaseMigrationRunner.TargetMigration stays pinned earlier, so migrate-database does not apply this.
/// </summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261213120000_AddAppointmentCreatedAt")]
public partial class AddAppointmentCreatedAt : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            -- No default here: a volatile default on ADD COLUMN would stamp every existing row.
            ALTER TABLE public."Appointments"
                ADD COLUMN IF NOT EXISTS "CreatedAt" timestamp with time zone NULL;

            UPDATE public."Appointments"
            SET "CreatedAt" = clock_timestamp()
            WHERE "Status" = 'PendingDeposit'
              AND "CreatedAt" IS NULL;

            -- New rows only.
            ALTER TABLE public."Appointments"
                ALTER COLUMN "CreatedAt" SET DEFAULT clock_timestamp();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE public."Appointments" DROP COLUMN IF EXISTS "CreatedAt";
            """);
    }
}
