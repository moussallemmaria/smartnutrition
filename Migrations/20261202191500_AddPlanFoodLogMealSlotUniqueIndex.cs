using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartNutrition.Migrations;

/// <summary>
/// FR-014. Filtered unique index: at most one Source=Plan FoodLog per MealSlotID.
/// Up() first removes duplicate Plan logs deterministically (keeps the row matching
/// MealSlots.SelectedMealID when present, otherwise the earliest FoodLogID), then
/// creates UX_FoodLogs_PlanMealSlot. Manual/AI logs are never deleted.
///
/// Do not apply to the shared Supabase project without explicit approval — prefer
/// Scripts/ApplyPlanFoodLogMealSlotUnique.sql when approved.
/// DatabaseMigrationRunner.TargetMigration remains pinned earlier, so migrate-database
/// will not apply this until that constant is intentionally advanced.
/// </summary>
public partial class AddPlanFoodLogMealSlotUniqueIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DO $cleanup$
            BEGIN
                IF EXISTS (
                    SELECT 1
                    FROM public."FoodLogs" AS log
                    JOIN public."FoodPhotoAnalyses" AS analysis
                      ON analysis."FoodLogID" = log."FoodLogID"
                    WHERE log."Source" = 'Plan'
                      AND log."MealSlotID" IS NOT NULL
                      AND log."FoodLogID" IN (
                          SELECT ranked."FoodLogID"
                          FROM (
                              SELECT
                                  candidate."FoodLogID",
                                  ROW_NUMBER() OVER (
                                      PARTITION BY candidate."MealSlotID"
                                      ORDER BY
                                          CASE
                                              WHEN slot."SelectedMealID" IS NOT NULL
                                                   AND candidate."MealID" = slot."SelectedMealID"
                                              THEN 0
                                              ELSE 1
                                          END,
                                          candidate."FoodLogID"
                                  ) AS rn
                              FROM public."FoodLogs" AS candidate
                              LEFT JOIN public."MealSlots" AS slot
                                ON slot."SlotID" = candidate."MealSlotID"
                              WHERE candidate."Source" = 'Plan'
                                AND candidate."MealSlotID" IS NOT NULL
                          ) AS ranked
                          WHERE ranked.rn > 1
                      )
                ) THEN
                    RAISE EXCEPTION 'plan_food_log_cleanup_blocked_by_photo_analysis';
                END IF;
            END
            $cleanup$;

            WITH ranked AS (
                SELECT
                    candidate."FoodLogID",
                    ROW_NUMBER() OVER (
                        PARTITION BY candidate."MealSlotID"
                        ORDER BY
                            CASE
                                WHEN slot."SelectedMealID" IS NOT NULL
                                     AND candidate."MealID" = slot."SelectedMealID"
                                THEN 0
                                ELSE 1
                            END,
                            candidate."FoodLogID"
                    ) AS rn
                FROM public."FoodLogs" AS candidate
                LEFT JOIN public."MealSlots" AS slot
                  ON slot."SlotID" = candidate."MealSlotID"
                WHERE candidate."Source" = 'Plan'
                  AND candidate."MealSlotID" IS NOT NULL
            ),
            dupes AS (
                SELECT "FoodLogID"
                FROM ranked
                WHERE rn > 1
            )
            DELETE FROM public."FoodLogItems" AS item
            USING dupes
            WHERE item."FoodLogID" = dupes."FoodLogID";

            WITH ranked AS (
                SELECT
                    candidate."FoodLogID",
                    ROW_NUMBER() OVER (
                        PARTITION BY candidate."MealSlotID"
                        ORDER BY
                            CASE
                                WHEN slot."SelectedMealID" IS NOT NULL
                                     AND candidate."MealID" = slot."SelectedMealID"
                                THEN 0
                                ELSE 1
                            END,
                            candidate."FoodLogID"
                    ) AS rn
                FROM public."FoodLogs" AS candidate
                LEFT JOIN public."MealSlots" AS slot
                  ON slot."SlotID" = candidate."MealSlotID"
                WHERE candidate."Source" = 'Plan'
                  AND candidate."MealSlotID" IS NOT NULL
            ),
            dupes AS (
                SELECT "FoodLogID"
                FROM ranked
                WHERE rn > 1
            )
            DELETE FROM public."FoodLogs" AS log
            USING dupes
            WHERE log."FoodLogID" = dupes."FoodLogID";
            """);

        migrationBuilder.CreateIndex(
            name: "UX_FoodLogs_PlanMealSlot",
            schema: "public",
            table: "FoodLogs",
            column: "MealSlotID",
            unique: true,
            filter: "\"Source\" = 'Plan' AND \"MealSlotID\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "UX_FoodLogs_PlanMealSlot",
            schema: "public",
            table: "FoodLogs");
    }
}
