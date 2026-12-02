-- FR-014 companion.
-- Filtered unique index: at most one Source=Plan FoodLog per MealSlotID.
--
-- REVIEW / APPLY ONLY AFTER explicit approval. Do not run against the shared
-- Supabase project until approved. This script does not change Manual or AI logs.
--
-- DatabaseMigrationRunner.TargetMigration stays pinned earlier, so migrate-database
-- will not auto-apply Migrations/20261202191500_AddPlanFoodLogMealSlotUniqueIndex.
-- Prefer this script when the team wants the index without advancing TargetMigration.
--
-- Duplicate cleanup (deterministic):
--   For each MealSlotID with more than one Source='Plan' row:
--   1. Prefer the row whose MealID equals MealSlots.SelectedMealID (when set).
--   2. Otherwise keep the earliest FoodLogID.
--   3. Delete FoodLogItems for discarded rows, then the discarded FoodLogs.
--   4. Abort if a discarded Plan log is referenced by FoodPhotoAnalyses
--      (plan_food_log_cleanup_blocked_by_photo_analysis) — investigate manually.
--
-- Index:
--   UNIQUE ("MealSlotID") WHERE "Source" = 'Plan' AND "MealSlotID" IS NOT NULL
--   Name: UX_FoodLogs_PlanMealSlot
--   Matches Data/Model/TrackingModel.cs and the EF migration above.

BEGIN;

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

CREATE UNIQUE INDEX IF NOT EXISTS "UX_FoodLogs_PlanMealSlot"
    ON public."FoodLogs" ("MealSlotID")
    WHERE "Source" = 'Plan' AND "MealSlotID" IS NOT NULL;

COMMIT;
