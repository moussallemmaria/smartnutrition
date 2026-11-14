-- FR-010 companion to migration 20261114105432_AddMealCatalogSeed.
-- REVIEW / APPLY ONLY AFTER the EF migration has created public."MealDietaryPreferences"
-- and public."MealCuisines". Do not run against the shared database until explicitly approved.
--
-- These are catalog tables, like public."Meals": every signed-in user may read them,
-- and only an admin may change them. Same model as meals_read / meals_admin in
-- Scripts/ProposedSupabaseAuthRlsAndStorage.sql.
--
-- Security order (minimize exposure):
--   1) REVOKE broad access
--   2) ENABLE ROW LEVEL SECURITY
--   3) CREATE read and admin policies
--   4) GRANT least privilege to authenticated / smartnutrition_trusted
--   5) Keep anon and PUBLIC with no rights

BEGIN;

DO $$
BEGIN
    IF to_regclass('public."MealDietaryPreferences"') IS NULL
        OR to_regclass('public."MealCuisines"') IS NULL THEN
        RAISE EXCEPTION 'Meal catalog link tables do not exist; apply EF migration 20261114105432_AddMealCatalogSeed first';
    END IF;
END $$;

REVOKE ALL ON TABLE public."MealDietaryPreferences" FROM PUBLIC, anon, authenticated, smartnutrition_trusted;
REVOKE ALL ON TABLE public."MealCuisines" FROM PUBLIC, anon, authenticated, smartnutrition_trusted;

ALTER TABLE public."MealDietaryPreferences" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."MealCuisines" ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS meal_dietary_preferences_read ON public."MealDietaryPreferences";
CREATE POLICY meal_dietary_preferences_read ON public."MealDietaryPreferences"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS meal_dietary_preferences_admin ON public."MealDietaryPreferences";
CREATE POLICY meal_dietary_preferences_admin ON public."MealDietaryPreferences"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS meal_cuisines_read ON public."MealCuisines";
CREATE POLICY meal_cuisines_read ON public."MealCuisines"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS meal_cuisines_admin ON public."MealCuisines";
CREATE POLICY meal_cuisines_admin ON public."MealCuisines"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public."MealDietaryPreferences" TO authenticated;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public."MealCuisines" TO authenticated;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public."MealDietaryPreferences" TO smartnutrition_trusted;
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public."MealCuisines" TO smartnutrition_trusted;

COMMIT;

-- Post-apply checks (run separately as a read-only verification):
-- SELECT c.relname, c.relrowsecurity
-- FROM pg_class c
-- JOIN pg_namespace n ON n.oid = c.relnamespace
-- WHERE n.nspname = 'public' AND c.relname IN ('MealDietaryPreferences', 'MealCuisines');
-- Expected: relrowsecurity = true for both
--
-- SELECT polrelid::regclass, polname
-- FROM pg_policy
-- WHERE polrelid IN ('public."MealDietaryPreferences"'::regclass, 'public."MealCuisines"'::regclass);
-- Expected: *_read and *_admin for each table
