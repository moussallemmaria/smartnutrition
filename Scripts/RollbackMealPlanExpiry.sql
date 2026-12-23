-- FR-082 rollback: removes what Scripts/ApplyMealPlanExpiry.sql installed (the EF migration's Down).
-- Emergency use only, with owner approval, and only together with a return to an API build without FR-082 plan
-- expiry (the FR-082 build maps the expiry columns). Run as the database owner with psql -v ON_ERROR_STOP=1.
--
-- Refuses while any plan is Expired, because the old status constraint cannot hold it and the expiry history would
-- be lost. Nothing is deleted and no row is changed. Every other object is kept.

BEGIN;
SET LOCAL lock_timeout = '10s';

LOCK TABLE public."MealPlans" IN ACCESS EXCLUSIVE MODE;

DO $pre$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'public' AND table_name = 'MealPlans' AND column_name = 'ExpiredAt') THEN
        IF EXISTS (SELECT 1 FROM public."MealPlans" WHERE "Status" = 'Expired') THEN
            RAISE EXCEPTION 'fr082 rollback: % plans are Expired; their history would be lost; nothing changed',
                (SELECT count(*) FROM public."MealPlans" WHERE "Status" = 'Expired');
        END IF;
    END IF;
END
$pre$;

ALTER TABLE public."MealPlans" DROP CONSTRAINT IF EXISTS "FK_MealPlans_NutritionAssessments_ExpiredByAssessmentID";
DROP INDEX IF EXISTS public."IX_MealPlans_ExpiredByAssessmentID";
ALTER TABLE public."MealPlans" DROP CONSTRAINT IF EXISTS "CK_MealPlans_Expiry";
ALTER TABLE public."MealPlans" DROP CONSTRAINT IF EXISTS "CK_MealPlans_Status";
ALTER TABLE public."MealPlans" DROP COLUMN IF EXISTS "ExpiredAt";
ALTER TABLE public."MealPlans" DROP COLUMN IF EXISTS "ExpiredByAssessmentID";
ALTER TABLE public."MealPlans" DROP COLUMN IF EXISTS "ExpiredOn";
ALTER TABLE public."MealPlans" ADD CONSTRAINT "CK_MealPlans_Status" CHECK ("Status" IN ('Draft', 'Active', 'Completed'));

DO $post$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'MealPlans'
               AND column_name IN ('ExpiredAt', 'ExpiredByAssessmentID', 'ExpiredOn')) THEN
        RAISE EXCEPTION 'fr082 rollback: expiry columns still present';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'public."MealPlans"'::regclass AND conname = 'CK_MealPlans_Status'
               AND pg_get_constraintdef(oid) LIKE '%''Expired''%') THEN
        RAISE EXCEPTION 'fr082 rollback: CK_MealPlans_Status still accepts Expired';
    END IF;
    RAISE NOTICE 'fr082 rollback: verified';
END
$post$;

COMMIT;
