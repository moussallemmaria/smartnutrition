-- FR-041 hardening. At most one FoodPhotoAnalyses row may reference a FoodLogID.
-- Safe / idempotent. Aborts if duplicate FoodLogID references already exist.
-- Do not run against shared Supabase without explicit approval when using a separate process;
-- this repo's FR-041 hardening may apply it after verification.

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
