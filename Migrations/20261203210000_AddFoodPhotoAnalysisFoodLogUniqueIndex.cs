using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SmartNutrition.Data;

#nullable disable

namespace SmartNutrition.Migrations;

/// <summary>
/// FR-041 hardening. Filtered unique index so at most one FoodPhotoAnalyses row
/// references a given FoodLogID (confirmed analyses). Complements FOR UPDATE locking
/// in ConfirmAsync for multi-instance safety.
///
/// DatabaseMigrationRunner.TargetMigration remains pinned earlier unless intentionally
/// advanced for a deployment that should auto-apply this migration.
/// Companion script: Scripts/ApplyFoodPhotoAnalysisFoodLogUnique.sql.
/// </summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261203210000_AddFoodPhotoAnalysisFoodLogUniqueIndex")]
public partial class AddFoodPhotoAnalysisFoodLogUniqueIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DO $check$
            BEGIN
                IF EXISTS (
                    SELECT 1
                    FROM public."FoodPhotoAnalyses"
                    WHERE "FoodLogID" IS NOT NULL
                    GROUP BY "FoodLogID"
                    HAVING COUNT(*) > 1
                ) THEN
                    RAISE EXCEPTION 'food_photo_foodlog_unique_blocked_by_duplicates';
                END IF;
            END
            $check$;

            CREATE UNIQUE INDEX IF NOT EXISTS "UX_FoodPhotoAnalyses_FoodLog"
            ON public."FoodPhotoAnalyses" ("FoodLogID")
            WHERE "FoodLogID" IS NOT NULL;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DROP INDEX IF EXISTS public."UX_FoodPhotoAnalyses_FoodLog";
            """);
    }
}
