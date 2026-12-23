-- FR-082 Goal Modification: meal-plan expiry after a goal change (EF migration 20261222131339_AddMealPlanExpiry).
-- Docs/implementation/goal-modification-fr082.md.
--
-- Deployment: isolated project oyfkgluxjnflnppkijyb only, never the shared or production project. Run once as the
-- database owner (postgres) with psql -v ON_ERROR_STOP=1. It is one transaction: either everything below is applied,
-- or nothing is. The change only adds nullable columns and constraints that every existing row already satisfies, so
-- the running API (an earlier build that does not map the new columns) keeps working; the FR-082 API build needs it.
-- Re-running after a successful application changes nothing and passes its checks again.
--
-- What it does (exactly the EF migration's Up, on public."MealPlans" only):
--   1. Columns ExpiredAt (timestamp with time zone), ExpiredByAssessmentID (uuid), ExpiredOn (date), all nullable.
--   2. Index IX_MealPlans_ExpiredByAssessmentID.
--   3. CK_MealPlans_Expiry: ("Status" = 'Expired') = ("ExpiredAt" IS NOT NULL AND "ExpiredOn" IS NOT NULL).
--   4. CK_MealPlans_Status replaced: "Status" IN ('Draft', 'Active', 'Completed', 'Expired').
--   5. FK_MealPlans_NutritionAssessments_ExpiredByAssessmentID -> public."NutritionAssessments"("AssessmentID"),
--      ON DELETE RESTRICT (the model makes every foreign key Restrict).
-- It does not change any row, any other table, RLS policy, grant or trigger, or __EFMigrationsHistory.

BEGIN;
SET LOCAL lock_timeout = '10s';

DO $pre$
BEGIN
    IF to_regclass('public."MealPlans"') IS NULL OR to_regclass('public."NutritionAssessments"') IS NULL THEN
        RAISE EXCEPTION 'fr082 apply: MealPlans or NutritionAssessments is missing; nothing changed';
    END IF;
    IF EXISTS (SELECT 1 FROM public."MealPlans" WHERE "Status" NOT IN ('Draft', 'Active', 'Completed', 'Expired')) THEN
        RAISE EXCEPTION 'fr082 apply: a MealPlans row has an unexpected Status; nothing changed';
    END IF;
END
$pre$;

LOCK TABLE public."MealPlans" IN ACCESS EXCLUSIVE MODE;

-- Existing rows, before: every original column.
CREATE TEMP TABLE fr082_mealplans_before ON COMMIT DROP AS
SELECT "PlanID", "UserID", "AssessmentID", "StartDate", "EndDate", "Status", "AdaptationLevel", "EstimatedCost", "CostCurrency"
FROM public."MealPlans";

ALTER TABLE public."MealPlans" ADD COLUMN IF NOT EXISTS "ExpiredAt" timestamp with time zone NULL;
ALTER TABLE public."MealPlans" ADD COLUMN IF NOT EXISTS "ExpiredByAssessmentID" uuid NULL;
ALTER TABLE public."MealPlans" ADD COLUMN IF NOT EXISTS "ExpiredOn" date NULL;

CREATE INDEX IF NOT EXISTS "IX_MealPlans_ExpiredByAssessmentID" ON public."MealPlans" ("ExpiredByAssessmentID");

DO $ddl$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public."MealPlans"'::regclass AND conname = 'CK_MealPlans_Expiry') THEN
        ALTER TABLE public."MealPlans" ADD CONSTRAINT "CK_MealPlans_Expiry"
            CHECK (("Status" = 'Expired') = ("ExpiredAt" IS NOT NULL AND "ExpiredOn" IS NOT NULL));
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conrelid = 'public."MealPlans"'::regclass AND conname = 'CK_MealPlans_Status'
          AND pg_get_constraintdef(oid) LIKE '%''Expired''%') THEN
        ALTER TABLE public."MealPlans" DROP CONSTRAINT IF EXISTS "CK_MealPlans_Status";
        ALTER TABLE public."MealPlans" ADD CONSTRAINT "CK_MealPlans_Status"
            CHECK ("Status" IN ('Draft', 'Active', 'Completed', 'Expired'));
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public."MealPlans"'::regclass
                   AND conname = 'FK_MealPlans_NutritionAssessments_ExpiredByAssessmentID') THEN
        ALTER TABLE public."MealPlans" ADD CONSTRAINT "FK_MealPlans_NutritionAssessments_ExpiredByAssessmentID"
            FOREIGN KEY ("ExpiredByAssessmentID") REFERENCES public."NutritionAssessments" ("AssessmentID") ON DELETE RESTRICT;
    END IF;
END
$ddl$;

-- Postconditions: any failure rolls the whole transaction back.
DO $post$
DECLARE
    changed bigint;
BEGIN
    IF (SELECT count(*) FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name = 'MealPlans' AND is_nullable = 'YES'
          AND ((column_name = 'ExpiredAt' AND data_type = 'timestamp with time zone')
            OR (column_name = 'ExpiredByAssessmentID' AND data_type = 'uuid')
            OR (column_name = 'ExpiredOn' AND data_type = 'date'))) <> 3 THEN
        RAISE EXCEPTION 'fr082 apply: expiry columns missing or wrong type';
    END IF;
    IF to_regclass('public."IX_MealPlans_ExpiredByAssessmentID"') IS NULL THEN
        RAISE EXCEPTION 'fr082 apply: index IX_MealPlans_ExpiredByAssessmentID missing';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public."MealPlans"'::regclass AND conname = 'CK_MealPlans_Status'
                   AND convalidated AND pg_get_constraintdef(oid) LIKE '%''Draft''%''Active''%''Completed''%''Expired''%') THEN
        RAISE EXCEPTION 'fr082 apply: CK_MealPlans_Status does not accept Expired';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public."MealPlans"'::regclass AND conname = 'CK_MealPlans_Expiry' AND convalidated) THEN
        RAISE EXCEPTION 'fr082 apply: CK_MealPlans_Expiry missing';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public."MealPlans"'::regclass
                   AND conname = 'FK_MealPlans_NutritionAssessments_ExpiredByAssessmentID' AND contype = 'f'
                   AND confrelid = 'public."NutritionAssessments"'::regclass AND confdeltype = 'r' AND convalidated) THEN
        RAISE EXCEPTION 'fr082 apply: FK_MealPlans_NutritionAssessments_ExpiredByAssessmentID missing or not RESTRICT';
    END IF;
    SELECT count(*) INTO changed FROM (
        (SELECT * FROM fr082_mealplans_before
         EXCEPT ALL
         SELECT "PlanID", "UserID", "AssessmentID", "StartDate", "EndDate", "Status", "AdaptationLevel", "EstimatedCost", "CostCurrency" FROM public."MealPlans")
        UNION ALL
        (SELECT "PlanID", "UserID", "AssessmentID", "StartDate", "EndDate", "Status", "AdaptationLevel", "EstimatedCost", "CostCurrency" FROM public."MealPlans"
         EXCEPT ALL
         SELECT * FROM fr082_mealplans_before)) AS diff;
    IF changed <> 0 THEN
        RAISE EXCEPTION 'fr082 apply: % existing MealPlans rows differ', changed;
    END IF;
    IF EXISTS (SELECT 1 FROM public."MealPlans" WHERE "Status" <> 'Expired'
               AND ("ExpiredAt" IS NOT NULL OR "ExpiredOn" IS NOT NULL OR "ExpiredByAssessmentID" IS NOT NULL)) THEN
        RAISE EXCEPTION 'fr082 apply: a non-expired plan carries expiry metadata';
    END IF;
    RAISE NOTICE 'fr082 apply: verified; % MealPlans rows unchanged', (SELECT count(*) FROM fr082_mealplans_before);
END
$post$;

COMMIT;
