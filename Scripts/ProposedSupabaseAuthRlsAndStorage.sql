-- Proposed Supabase security script for SmartNutrition.
-- This file has NOT been applied and has NOT been executed on PostgreSQL.
-- Apply it only after EF Core migrations through the pinned target are recorded:
--   20261016120848_CreateUsersTable
--   20261016123442_AddSmartNutritionSchema
--   20261016132306_AddQuotaTimezoneAndPaymentGuards
--   20261016145619_AddConfirmedRequirementGaps
--   20261016151152_AddCurrencyAndTrackingGuards
--   20261016152351_AddConsultationCurrencyCodes
--   20261016153651_AddSrsStorageGaps
--   … through DatabaseMigrationRunner.TargetMigration
--   20261114105432_AddMealCatalogSeed
--   (creates MealCuisines and MealDietaryPreferences; required before this script).
--
-- Prerequisites that this file does not create:
--   auth.users, auth.uid(), the anon role, and the authenticated role.
--   storage.buckets, storage.objects, and storage.foldername(text).
--   Permission to CREATE EXTENSION btree_gist if it is not already installed.
--   A login with CREATEROLE and permission to grant BYPASSRLS.
-- PostgreSQL 16 and later let a role that already has BYPASSRLS grant it.
-- Superuser is not required for that grant on PostgreSQL 17.
--
-- This script does not create or edit auth.users. It only references auth.users.id.
-- It does not contain passwords, API keys, or service-role keys.
--
-- These policies protect sessions whose database role is authenticated and
-- whose auth.uid() is the validated user. They do not constrain the postgres
-- login: that login owns the tables and has BYPASSRLS, and this script does
-- not enable FORCE ROW LEVEL SECURITY. The .NET DefaultConnection uses
-- postgres, so applying this file does not make the web app subject to RLS.
-- A null auth.uid() is not a trusted backend. Privileged writes must log in
-- as smartnutrition_trusted. SET ROLE does not qualify, because session_user
-- stays the original login.
--
-- Non-idempotent setup, run once and separately from the transaction below.
-- PostgreSQL rejects CREATE ROLE inside a transaction, including a DO block.
-- Skip this statement when the role already exists. The transaction fails if
-- the role is missing. Do not add a PASSWORD clause here. When the role is
-- needed, set the password interactively with psql's \password command and
-- store it only in .NET User Secrets as ConnectionStrings:TrustedConnection.
-- The web app does not read that key.

CREATE ROLE smartnutrition_trusted NOINHERIT LOGIN BYPASSRLS;

BEGIN;

-- ---------------------------------------------------------------------------
-- Link application users to Supabase Auth without changing auth.users.
-- ---------------------------------------------------------------------------

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'FK_Users_auth_users_id'
    ) THEN
        ALTER TABLE public."Users"
            ADD CONSTRAINT "FK_Users_auth_users_id"
            FOREIGN KEY ("UserID")
            REFERENCES auth.users (id)
            ON DELETE RESTRICT;
    END IF;
END $$;

-- ---------------------------------------------------------------------------
-- Prevent two active appointments from occupying one dietitian at the same time.
-- Cancelled, completed, and rescheduled rows do not block the time.
-- ---------------------------------------------------------------------------

CREATE EXTENSION IF NOT EXISTS btree_gist;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'EX_Appointments_Dietitian_NoOverlap'
    ) THEN
        ALTER TABLE public."Appointments"
            ADD CONSTRAINT "EX_Appointments_Dietitian_NoOverlap"
            EXCLUDE USING gist (
                "DietitianID" WITH =,
                tstzrange("StartsAt", "EndsAt", '[)') WITH &&
            )
            WHERE ("Status" IN ('PendingDeposit', 'Booked'));
    END IF;
END $$;

-- ---------------------------------------------------------------------------
-- smartnutrition_trusted is created above, outside this transaction.
-- session_user stays that login inside SECURITY DEFINER functions. SET ROLE on
-- the table-owner connection does not change session_user. BYPASSRLS lets the
-- privileged login write tables whose policies name only authenticated.
-- The triggers still decide which of those writes are allowed.
-- ---------------------------------------------------------------------------

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_catalog.pg_roles
        WHERE rolname = 'smartnutrition_trusted'
    ) THEN
        RAISE EXCEPTION 'smartnutrition_trusted must be created before this transaction';
    END IF;
END $$;

-- ---------------------------------------------------------------------------
-- Helper functions. SECURITY DEFINER avoids recursive policy checks.
-- search_path lists pg_catalog, then public, then pg_temp, so a temporary
-- object cannot shadow these functions. Table and auth references are qualified.
-- ---------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION public.is_admin()
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."Users"
        WHERE "UserID" = auth.uid()
          AND "Role" = 'Admin'
    );
$$;

CREATE OR REPLACE FUNCTION public.is_assigned_dietitian(client_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."ClientAssignments"
        WHERE "UserID" = client_id
          AND "DietitianID" = auth.uid()
          AND "Status" = 'Active'
    );
$$;

CREATE OR REPLACE FUNCTION public.can_access_plan(plan_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."MealPlans" AS plan
        WHERE plan."PlanID" = plan_id
          AND (
              plan."UserID" = auth.uid()
              OR public.is_assigned_dietitian(plan."UserID")
              OR public.is_admin()
          )
    );
$$;

CREATE OR REPLACE FUNCTION public.can_access_plan_day(plan_day_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."PlanDays" AS day
        WHERE day."PlanDayID" = plan_day_id
          AND public.can_access_plan(day."PlanID")
    );
$$;

CREATE OR REPLACE FUNCTION public.can_access_slot(slot_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."MealSlots" AS slot
        WHERE slot."SlotID" = slot_id
          AND public.can_access_plan_day(slot."PlanDayID")
    );
$$;

-- FR-062 lets an assigned dietitian view plans. FR-015, FR-020, FR-021, FR-045,
-- and FR-054 through FR-056 give the plan changes, swaps, water tracking, and
-- questionnaire answers to the user. These helpers exclude the dietitian.
CREATE OR REPLACE FUNCTION public.can_modify_plan(plan_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."MealPlans" AS plan
        WHERE plan."PlanID" = plan_id
          AND (
              plan."UserID" = auth.uid()
              OR public.is_admin()
          )
    );
$$;

CREATE OR REPLACE FUNCTION public.can_modify_plan_day(plan_day_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."PlanDays" AS day
        WHERE day."PlanDayID" = plan_day_id
          AND public.can_modify_plan(day."PlanID")
    );
$$;

CREATE OR REPLACE FUNCTION public.can_modify_slot(slot_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."MealSlots" AS slot
        WHERE slot."SlotID" = slot_id
          AND public.can_modify_plan_day(slot."PlanDayID")
    );
$$;

CREATE OR REPLACE FUNCTION public.can_modify_questionnaire(questionnaire_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."PlanQuestionnaires" AS questionnaire
        WHERE questionnaire."QuestionnaireID" = questionnaire_id
          AND (
              questionnaire."UserID" = auth.uid()
              OR public.is_admin()
          )
    );
$$;

CREATE OR REPLACE FUNCTION public.can_access_questionnaire(questionnaire_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."PlanQuestionnaires" AS questionnaire
        WHERE questionnaire."QuestionnaireID" = questionnaire_id
          AND (
              questionnaire."UserID" = auth.uid()
              OR public.is_assigned_dietitian(questionnaire."UserID")
              OR public.is_admin()
          )
    );
$$;

CREATE OR REPLACE FUNCTION public.can_access_food_log(food_log_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."FoodLogs" AS log
        WHERE log."FoodLogID" = food_log_id
          AND (
              log."UserID" = auth.uid()
              OR public.is_assigned_dietitian(log."UserID")
              OR public.is_admin()
          )
    );
$$;

CREATE OR REPLACE FUNCTION public.can_access_analysis(analysis_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."FoodPhotoAnalyses" AS analysis
        WHERE analysis."AnalysisID" = analysis_id
          AND (
              analysis."UserID" = auth.uid()
              OR public.is_assigned_dietitian(analysis."UserID")
              OR public.is_admin()
          )
    );
$$;

CREATE OR REPLACE FUNCTION public.can_access_grocery_list(grocery_list_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."GroceryLists" AS list
        WHERE list."GroceryListID" = grocery_list_id
          AND (list."UserID" = auth.uid() OR public.is_admin())
    );
$$;

CREATE OR REPLACE FUNCTION public.can_access_conversation(conversation_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."AiConversations" AS conversation
        WHERE conversation."ConversationID" = conversation_id
          AND (conversation."UserID" = auth.uid() OR public.is_admin())
    );
$$;

CREATE OR REPLACE FUNCTION public.can_access_progress(progress_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public."ProgressRecords" AS record
        WHERE record."ProgressID" = progress_id
          AND (
              record."UserID" = auth.uid()
              OR public.is_assigned_dietitian(record."UserID")
              OR public.is_admin()
          )
    );
$$;

CREATE OR REPLACE FUNCTION public.assignment_has_booked_appointment(
    dietitian_id uuid,
    client_id uuid
)
RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
    -- A signed-in caller may test only their own dietitian id, or any pair
    -- when they are an administrator. The privileged server login may test
    -- the pair needed to create an assignment. A null auth.uid() is not enough.
    SELECT CASE
        WHEN session_user = 'smartnutrition_trusted'
          OR dietitian_id = auth.uid()
          OR public.is_admin()
        THEN EXISTS (
            SELECT 1
            FROM public."Appointments"
            WHERE "DietitianID" = dietitian_id
              AND "UserID" = client_id
              AND "Status" IN ('Booked', 'Completed')
        )
        ELSE false
    END;
$$;

CREATE OR REPLACE FUNCTION public.storage_folder_owner(object_name text)
RETURNS uuid
LANGUAGE plpgsql
STABLE
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    folder text := split_part(object_name, '/', 1);
BEGIN
    IF folder ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$' THEN
        RETURN folder::uuid;
    END IF;
    RETURN NULL;
END;
$$;

REVOKE ALL ON FUNCTION public.is_admin() FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.is_assigned_dietitian(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_access_plan(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_access_plan_day(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_access_slot(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_modify_plan(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_modify_plan_day(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_modify_slot(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_modify_questionnaire(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_access_questionnaire(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_access_food_log(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_access_analysis(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_access_grocery_list(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_access_conversation(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.can_access_progress(uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.assignment_has_booked_appointment(uuid, uuid) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.storage_folder_owner(text) FROM PUBLIC, anon;

-- Authenticated users must not create functions that could bypass these checks.
REVOKE CREATE ON SCHEMA public FROM PUBLIC, anon, authenticated;

GRANT EXECUTE ON FUNCTION public.is_admin() TO authenticated;
GRANT EXECUTE ON FUNCTION public.is_assigned_dietitian(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_access_plan(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_access_plan_day(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_access_slot(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_modify_plan(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_modify_plan_day(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_modify_slot(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_modify_questionnaire(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_access_questionnaire(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_access_food_log(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_access_analysis(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_access_grocery_list(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_access_conversation(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.can_access_progress(uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.assignment_has_booked_appointment(uuid, uuid) TO authenticated;
GRANT EXECUTE ON FUNCTION public.storage_folder_owner(text) TO authenticated;

-- ---------------------------------------------------------------------------
-- Grants. Row-level security still denies rows that no policy allows.
-- The anonymous role receives no access to application tables.
-- ---------------------------------------------------------------------------

REVOKE ALL ON ALL TABLES IN SCHEMA public FROM PUBLIC, anon;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO authenticated;
GRANT USAGE ON SCHEMA public TO smartnutrition_trusted;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO smartnutrition_trusted;
ALTER DEFAULT PRIVILEGES IN SCHEMA public
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO smartnutrition_trusted;
REVOKE ALL ON TABLE public."__EFMigrationsHistory" FROM PUBLIC, anon, authenticated, smartnutrition_trusted;
-- NFR-004 (2026-12-23, owner-approved; applied to the isolated project): Supabase's default grants give the
-- client roles TRUNCATE, which ignores row-level security. The grants above never include it; remove it
-- from every existing table and from tables postgres creates later. The application never truncates.
REVOKE TRUNCATE ON ALL TABLES IN SCHEMA public FROM anon, authenticated;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public REVOKE TRUNCATE ON TABLES FROM anon, authenticated;

-- ---------------------------------------------------------------------------
-- Enable row-level security. Missing policies deny authenticated access.
-- ---------------------------------------------------------------------------

ALTER TABLE public."Users" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."UserProfiles" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Allergens" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."UserAllergies" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."DietaryPreferences" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."UserDietaryPreferences" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Cuisines" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."UserCuisines" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."UserFoodDislikes" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."MedicalConditions" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."GoalChanges" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."AccountDeletionRequests" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."PlatformSettings" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Foods" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."FoodAllergens" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Meals" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."MealIngredients" ENABLE ROW LEVEL SECURITY;
-- FR-010 meal-catalog link tables (created by 20261114105432_AddMealCatalogSeed).
ALTER TABLE public."MealCuisines" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."MealDietaryPreferences" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."UserFavoriteMeals" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Restaurants" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."RestaurantDishes" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."DishAllergens" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."NutritionAssessments" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."BodyAssessments" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."MediaFiles" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."MealPlans" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."DailyMealSwapQuotas" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."PlanDays" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."ScheduledWaterIntakes" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."MealSlots" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."MealOptions" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."MealChanges" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."RestaurantSlotOptions" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."PlanQuestionnaires" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."PlanQuestionnaireAnswers" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."FoodLogs" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."FoodLogItems" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."FoodPrices" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."WaterLogs" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."ActivityLogs" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."ProgressRecords" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."ProgressMeasurements" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."FoodPhotoAnalyses" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."FoodPhotoAnalysisItems" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."GroceryLists" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."GroceryListItems" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."AiConversations" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."AiMessages" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."WeeklyNutritionReports" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Clinics" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Dietitians" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."DietitianLanguages" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."DietitianAvailability" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."ClientAssignments" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Appointments" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."SubscriptionPlans" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."PlanEntitlements" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."FeatureUsageEvents" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Subscriptions" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Payments" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."ClinicPlatformFees" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."Notifications" ENABLE ROW LEVEL SECURITY;
ALTER TABLE public."NotificationPreferences" ENABLE ROW LEVEL SECURITY;

-- Owner policies. Dietitian and admin access is added separately where required.

-- A policy cannot compare the old and new Role. protect_user_role rejects
-- every change unless session_user is smartnutrition_trusted and auth.uid()
-- is null. The postgres login is not that role, even when auth.uid() is null.
DROP POLICY IF EXISTS users_own ON public."Users";
DROP POLICY IF EXISTS users_select ON public."Users";
CREATE POLICY users_select ON public."Users"
    FOR SELECT TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS users_insert ON public."Users";
CREATE POLICY users_insert ON public."Users"
    FOR INSERT TO authenticated
    WITH CHECK ("UserID" = auth.uid() AND "Role" = 'User');

DROP POLICY IF EXISTS users_update ON public."Users";
CREATE POLICY users_update ON public."Users"
    FOR UPDATE TO authenticated
    USING ("UserID" = auth.uid())
    WITH CHECK ("UserID" = auth.uid());

DROP POLICY IF EXISTS user_profiles_own ON public."UserProfiles";
CREATE POLICY user_profiles_own ON public."UserProfiles"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS user_profiles_dietitian_read ON public."UserProfiles";
CREATE POLICY user_profiles_dietitian_read ON public."UserProfiles"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS user_allergies_own ON public."UserAllergies";
CREATE POLICY user_allergies_own ON public."UserAllergies"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS user_allergies_dietitian_read ON public."UserAllergies";
CREATE POLICY user_allergies_dietitian_read ON public."UserAllergies"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS user_preferences_own ON public."UserDietaryPreferences";
CREATE POLICY user_preferences_own ON public."UserDietaryPreferences"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS user_preferences_dietitian_read ON public."UserDietaryPreferences";
CREATE POLICY user_preferences_dietitian_read ON public."UserDietaryPreferences"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS user_cuisines_own ON public."UserCuisines";
CREATE POLICY user_cuisines_own ON public."UserCuisines"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS user_cuisines_dietitian_read ON public."UserCuisines";
CREATE POLICY user_cuisines_dietitian_read ON public."UserCuisines"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS user_dislikes_own ON public."UserFoodDislikes";
CREATE POLICY user_dislikes_own ON public."UserFoodDislikes"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS user_dislikes_dietitian_read ON public."UserFoodDislikes";
CREATE POLICY user_dislikes_dietitian_read ON public."UserFoodDislikes"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS medical_conditions_own ON public."MedicalConditions";
CREATE POLICY medical_conditions_own ON public."MedicalConditions"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS medical_conditions_dietitian_read ON public."MedicalConditions";
CREATE POLICY medical_conditions_dietitian_read ON public."MedicalConditions"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS goal_changes_own ON public."GoalChanges";
CREATE POLICY goal_changes_own ON public."GoalChanges"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS goal_changes_dietitian_read ON public."GoalChanges";
CREATE POLICY goal_changes_dietitian_read ON public."GoalChanges"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

-- FR-004. The user can submit and read a deletion request.
-- Dietitians are not granted access. Processing the request is not defined here.
DROP POLICY IF EXISTS deletion_requests_select ON public."AccountDeletionRequests";
CREATE POLICY deletion_requests_select ON public."AccountDeletionRequests"
    FOR SELECT TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS deletion_requests_insert ON public."AccountDeletionRequests";
CREATE POLICY deletion_requests_insert ON public."AccountDeletionRequests"
    FOR INSERT TO authenticated
    WITH CHECK ("UserID" = auth.uid());

-- The signed-in user can cancel their own request. The policy does not grant
-- deletion of the row or of any other account data.
DROP POLICY IF EXISTS deletion_requests_update ON public."AccountDeletionRequests";
CREATE POLICY deletion_requests_update ON public."AccountDeletionRequests"
    FOR UPDATE TO authenticated
    USING ("UserID" = auth.uid())
    WITH CHECK ("UserID" = auth.uid() AND "Status" = 'Cancelled');

DROP POLICY IF EXISTS favorites_own ON public."UserFavoriteMeals";
CREATE POLICY favorites_own ON public."UserFavoriteMeals"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS assessments_own ON public."NutritionAssessments";
CREATE POLICY assessments_own ON public."NutritionAssessments"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS assessments_dietitian_read ON public."NutritionAssessments";
CREATE POLICY assessments_dietitian_read ON public."NutritionAssessments"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS body_assessments_own ON public."BodyAssessments";
CREATE POLICY body_assessments_own ON public."BodyAssessments"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS body_assessments_dietitian_read ON public."BodyAssessments";
CREATE POLICY body_assessments_dietitian_read ON public."BodyAssessments"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS media_own ON public."MediaFiles";
CREATE POLICY media_own ON public."MediaFiles"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK (
        ("UserID" = auth.uid() OR public.is_admin())
        AND "StoragePath" ~ ('^' || "UserID"::text || '/[A-Za-z0-9._-]{1,200}$')
    );

DROP POLICY IF EXISTS media_dietitian_read ON public."MediaFiles";
CREATE POLICY media_dietitian_read ON public."MediaFiles"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

-- FR-006 pending Storage cleanup rows. Owner (or admin) only; dietitians do not manage cleanup.
ALTER TABLE IF EXISTS public."BodyPhotoStorageCleanups" ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS body_photo_cleanups_own ON public."BodyPhotoStorageCleanups";
CREATE POLICY body_photo_cleanups_own ON public."BodyPhotoStorageCleanups"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK (
        ("UserID" = auth.uid() OR public.is_admin())
        AND "Bucket" = 'nutrition-photos'
        AND "StoragePath" ~ ('^' || "UserID"::text || '/[A-Za-z0-9._-]{1,200}$')
    );

-- FR-062: an assigned dietitian can view the client's plan. The SRS does not
-- authorize that dietitian to change the plan, its days, slots, options,
-- restaurant options, scheduled water, questionnaires, or questionnaire answers.
DROP POLICY IF EXISTS meal_plans_access ON public."MealPlans";
DROP POLICY IF EXISTS meal_plans_select ON public."MealPlans";
CREATE POLICY meal_plans_select ON public."MealPlans"
    FOR SELECT TO authenticated
    USING (public.can_access_plan("PlanID"));
DROP POLICY IF EXISTS meal_plans_insert ON public."MealPlans";
CREATE POLICY meal_plans_insert ON public."MealPlans"
    FOR INSERT TO authenticated
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());
DROP POLICY IF EXISTS meal_plans_update ON public."MealPlans";
CREATE POLICY meal_plans_update ON public."MealPlans"
    FOR UPDATE TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());
DROP POLICY IF EXISTS meal_plans_delete ON public."MealPlans";
CREATE POLICY meal_plans_delete ON public."MealPlans"
    FOR DELETE TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS scheduled_water_access ON public."ScheduledWaterIntakes";
DROP POLICY IF EXISTS scheduled_water_select ON public."ScheduledWaterIntakes";
CREATE POLICY scheduled_water_select ON public."ScheduledWaterIntakes"
    FOR SELECT TO authenticated
    USING (public.can_access_plan_day("PlanDayID"));
DROP POLICY IF EXISTS scheduled_water_write ON public."ScheduledWaterIntakes";
CREATE POLICY scheduled_water_write ON public."ScheduledWaterIntakes"
    FOR INSERT TO authenticated
    WITH CHECK (public.can_modify_plan_day("PlanDayID"));
DROP POLICY IF EXISTS scheduled_water_update ON public."ScheduledWaterIntakes";
CREATE POLICY scheduled_water_update ON public."ScheduledWaterIntakes"
    FOR UPDATE TO authenticated
    USING (public.can_modify_plan_day("PlanDayID"))
    WITH CHECK (public.can_modify_plan_day("PlanDayID"));
DROP POLICY IF EXISTS scheduled_water_delete ON public."ScheduledWaterIntakes";
CREATE POLICY scheduled_water_delete ON public."ScheduledWaterIntakes"
    FOR DELETE TO authenticated
    USING (public.can_modify_plan_day("PlanDayID"));

DROP POLICY IF EXISTS plan_days_access ON public."PlanDays";
DROP POLICY IF EXISTS plan_days_select ON public."PlanDays";
CREATE POLICY plan_days_select ON public."PlanDays"
    FOR SELECT TO authenticated
    USING (public.can_access_plan_day("PlanDayID"));
DROP POLICY IF EXISTS plan_days_insert ON public."PlanDays";
CREATE POLICY plan_days_insert ON public."PlanDays"
    FOR INSERT TO authenticated
    WITH CHECK (public.can_modify_plan("PlanID"));
DROP POLICY IF EXISTS plan_days_update ON public."PlanDays";
CREATE POLICY plan_days_update ON public."PlanDays"
    FOR UPDATE TO authenticated
    USING (public.can_modify_plan_day("PlanDayID"))
    WITH CHECK (public.can_modify_plan("PlanID"));
DROP POLICY IF EXISTS plan_days_delete ON public."PlanDays";
CREATE POLICY plan_days_delete ON public."PlanDays"
    FOR DELETE TO authenticated
    USING (public.can_modify_plan_day("PlanDayID"));

DROP POLICY IF EXISTS meal_slots_access ON public."MealSlots";
DROP POLICY IF EXISTS meal_slots_select ON public."MealSlots";
CREATE POLICY meal_slots_select ON public."MealSlots"
    FOR SELECT TO authenticated
    USING (public.can_access_slot("SlotID"));
DROP POLICY IF EXISTS meal_slots_insert ON public."MealSlots";
CREATE POLICY meal_slots_insert ON public."MealSlots"
    FOR INSERT TO authenticated
    WITH CHECK (public.can_modify_plan_day("PlanDayID"));
DROP POLICY IF EXISTS meal_slots_update ON public."MealSlots";
CREATE POLICY meal_slots_update ON public."MealSlots"
    FOR UPDATE TO authenticated
    USING (public.can_modify_slot("SlotID"))
    WITH CHECK (public.can_modify_plan_day("PlanDayID"));
DROP POLICY IF EXISTS meal_slots_delete ON public."MealSlots";
CREATE POLICY meal_slots_delete ON public."MealSlots"
    FOR DELETE TO authenticated
    USING (public.can_modify_slot("SlotID"));

DROP POLICY IF EXISTS meal_options_access ON public."MealOptions";
DROP POLICY IF EXISTS meal_options_select ON public."MealOptions";
CREATE POLICY meal_options_select ON public."MealOptions"
    FOR SELECT TO authenticated
    USING (public.can_access_slot("SlotID"));
DROP POLICY IF EXISTS meal_options_insert ON public."MealOptions";
CREATE POLICY meal_options_insert ON public."MealOptions"
    FOR INSERT TO authenticated
    WITH CHECK (public.can_modify_slot("SlotID"));
DROP POLICY IF EXISTS meal_options_update ON public."MealOptions";
CREATE POLICY meal_options_update ON public."MealOptions"
    FOR UPDATE TO authenticated
    USING (public.can_modify_slot("SlotID"))
    WITH CHECK (public.can_modify_slot("SlotID"));
DROP POLICY IF EXISTS meal_options_delete ON public."MealOptions";
CREATE POLICY meal_options_delete ON public."MealOptions"
    FOR DELETE TO authenticated
    USING (public.can_modify_slot("SlotID"));

-- A dietitian may read swap history. Only the plan owner may write it.
-- Updating MealSlots does not insert MealChanges and does not consume the quota.
-- The application service must update the slot and insert the MealChanges row
-- in one transaction. This script does not make those two writes atomic.
DROP POLICY IF EXISTS meal_changes_access ON public."MealChanges";
DROP POLICY IF EXISTS meal_changes_select ON public."MealChanges";
CREATE POLICY meal_changes_select ON public."MealChanges"
    FOR SELECT TO authenticated
    USING (public.can_access_slot("SlotID"));
DROP POLICY IF EXISTS meal_changes_insert ON public."MealChanges";
CREATE POLICY meal_changes_insert ON public."MealChanges"
    FOR INSERT TO authenticated
    WITH CHECK (
        "UserID" = auth.uid()
        AND public.can_modify_slot("SlotID")
    );
DROP POLICY IF EXISTS meal_changes_update ON public."MealChanges";
CREATE POLICY meal_changes_update ON public."MealChanges"
    FOR UPDATE TO authenticated
    USING ("UserID" = auth.uid() AND public.can_modify_slot("SlotID"))
    WITH CHECK ("UserID" = auth.uid() AND public.can_modify_slot("SlotID"));
DROP POLICY IF EXISTS meal_changes_delete ON public."MealChanges";
CREATE POLICY meal_changes_delete ON public."MealChanges"
    FOR DELETE TO authenticated
    USING ("UserID" = auth.uid() AND public.can_modify_slot("SlotID"));

DROP POLICY IF EXISTS meal_swap_quotas_read ON public."DailyMealSwapQuotas";
CREATE POLICY meal_swap_quotas_read ON public."DailyMealSwapQuotas"
    FOR SELECT TO authenticated
    USING (
        "UserID" = auth.uid()
        OR public.is_assigned_dietitian("UserID")
        OR public.is_admin()
    );

DROP POLICY IF EXISTS restaurant_options_access ON public."RestaurantSlotOptions";
DROP POLICY IF EXISTS restaurant_options_select ON public."RestaurantSlotOptions";
CREATE POLICY restaurant_options_select ON public."RestaurantSlotOptions"
    FOR SELECT TO authenticated
    USING (public.can_access_slot("SlotID"));
DROP POLICY IF EXISTS restaurant_options_insert ON public."RestaurantSlotOptions";
CREATE POLICY restaurant_options_insert ON public."RestaurantSlotOptions"
    FOR INSERT TO authenticated
    WITH CHECK (public.can_modify_slot("SlotID"));
DROP POLICY IF EXISTS restaurant_options_update ON public."RestaurantSlotOptions";
CREATE POLICY restaurant_options_update ON public."RestaurantSlotOptions"
    FOR UPDATE TO authenticated
    USING (public.can_modify_slot("SlotID"))
    WITH CHECK (public.can_modify_slot("SlotID"));
DROP POLICY IF EXISTS restaurant_options_delete ON public."RestaurantSlotOptions";
CREATE POLICY restaurant_options_delete ON public."RestaurantSlotOptions"
    FOR DELETE TO authenticated
    USING (public.can_modify_slot("SlotID"));

DROP POLICY IF EXISTS questionnaires_access ON public."PlanQuestionnaires";
DROP POLICY IF EXISTS questionnaires_select ON public."PlanQuestionnaires";
CREATE POLICY questionnaires_select ON public."PlanQuestionnaires"
    FOR SELECT TO authenticated
    USING (public.can_access_questionnaire("QuestionnaireID"));
DROP POLICY IF EXISTS questionnaires_insert ON public."PlanQuestionnaires";
CREATE POLICY questionnaires_insert ON public."PlanQuestionnaires"
    FOR INSERT TO authenticated
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());
DROP POLICY IF EXISTS questionnaires_update ON public."PlanQuestionnaires";
CREATE POLICY questionnaires_update ON public."PlanQuestionnaires"
    FOR UPDATE TO authenticated
    USING (public.can_modify_questionnaire("QuestionnaireID"))
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());
DROP POLICY IF EXISTS questionnaires_delete ON public."PlanQuestionnaires";
CREATE POLICY questionnaires_delete ON public."PlanQuestionnaires"
    FOR DELETE TO authenticated
    USING (public.can_modify_questionnaire("QuestionnaireID"));

DROP POLICY IF EXISTS questionnaire_answers_access ON public."PlanQuestionnaireAnswers";
DROP POLICY IF EXISTS questionnaire_answers_select ON public."PlanQuestionnaireAnswers";
CREATE POLICY questionnaire_answers_select ON public."PlanQuestionnaireAnswers"
    FOR SELECT TO authenticated
    USING (public.can_access_questionnaire("QuestionnaireID"));
DROP POLICY IF EXISTS questionnaire_answers_insert ON public."PlanQuestionnaireAnswers";
CREATE POLICY questionnaire_answers_insert ON public."PlanQuestionnaireAnswers"
    FOR INSERT TO authenticated
    WITH CHECK (public.can_modify_questionnaire("QuestionnaireID"));
DROP POLICY IF EXISTS questionnaire_answers_update ON public."PlanQuestionnaireAnswers";
CREATE POLICY questionnaire_answers_update ON public."PlanQuestionnaireAnswers"
    FOR UPDATE TO authenticated
    USING (public.can_modify_questionnaire("QuestionnaireID"))
    WITH CHECK (public.can_modify_questionnaire("QuestionnaireID"));
DROP POLICY IF EXISTS questionnaire_answers_delete ON public."PlanQuestionnaireAnswers";
CREATE POLICY questionnaire_answers_delete ON public."PlanQuestionnaireAnswers"
    FOR DELETE TO authenticated
    USING (public.can_modify_questionnaire("QuestionnaireID"));

DROP POLICY IF EXISTS food_logs_own ON public."FoodLogs";
CREATE POLICY food_logs_own ON public."FoodLogs"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS food_logs_dietitian_read ON public."FoodLogs";
CREATE POLICY food_logs_dietitian_read ON public."FoodLogs"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS food_log_items_own ON public."FoodLogItems";
CREATE POLICY food_log_items_own ON public."FoodLogItems"
    FOR ALL TO authenticated
    USING (
        EXISTS (
            SELECT 1
            FROM public."FoodLogs" AS log
            WHERE log."FoodLogID" = public."FoodLogItems"."FoodLogID"
              AND (log."UserID" = auth.uid() OR public.is_admin())
        )
    )
    WITH CHECK (
        EXISTS (
            SELECT 1
            FROM public."FoodLogs" AS log
            WHERE log."FoodLogID" = public."FoodLogItems"."FoodLogID"
              AND (log."UserID" = auth.uid() OR public.is_admin())
        )
    );

DROP POLICY IF EXISTS food_log_items_dietitian_read ON public."FoodLogItems";
CREATE POLICY food_log_items_dietitian_read ON public."FoodLogItems"
    FOR SELECT TO authenticated
    USING (public.can_access_food_log("FoodLogID"));

DROP POLICY IF EXISTS water_logs_own ON public."WaterLogs";
CREATE POLICY water_logs_own ON public."WaterLogs"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS water_logs_dietitian_read ON public."WaterLogs";
CREATE POLICY water_logs_dietitian_read ON public."WaterLogs"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS activity_logs_own ON public."ActivityLogs";
CREATE POLICY activity_logs_own ON public."ActivityLogs"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS activity_logs_dietitian_read ON public."ActivityLogs";
CREATE POLICY activity_logs_dietitian_read ON public."ActivityLogs"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS progress_own ON public."ProgressRecords";
CREATE POLICY progress_own ON public."ProgressRecords"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS progress_dietitian_read ON public."ProgressRecords";
CREATE POLICY progress_dietitian_read ON public."ProgressRecords"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS progress_measurements_read ON public."ProgressMeasurements";
CREATE POLICY progress_measurements_read ON public."ProgressMeasurements"
    FOR SELECT TO authenticated
    USING (public.can_access_progress("ProgressID"));

DROP POLICY IF EXISTS progress_measurements_write ON public."ProgressMeasurements";
CREATE POLICY progress_measurements_write ON public."ProgressMeasurements"
    FOR INSERT TO authenticated
    WITH CHECK (
        EXISTS (
            SELECT 1
            FROM public."ProgressRecords" AS record
            WHERE record."ProgressID" = public."ProgressMeasurements"."ProgressID"
              AND (record."UserID" = auth.uid() OR public.is_admin())
        )
    );

DROP POLICY IF EXISTS progress_measurements_update ON public."ProgressMeasurements";
CREATE POLICY progress_measurements_update ON public."ProgressMeasurements"
    FOR UPDATE TO authenticated
    USING (
        EXISTS (
            SELECT 1
            FROM public."ProgressRecords" AS record
            WHERE record."ProgressID" = public."ProgressMeasurements"."ProgressID"
              AND (record."UserID" = auth.uid() OR public.is_admin())
        )
    )
    WITH CHECK (
        EXISTS (
            SELECT 1
            FROM public."ProgressRecords" AS record
            WHERE record."ProgressID" = public."ProgressMeasurements"."ProgressID"
              AND (record."UserID" = auth.uid() OR public.is_admin())
        )
    );

DROP POLICY IF EXISTS food_analysis_own ON public."FoodPhotoAnalyses";
CREATE POLICY food_analysis_own ON public."FoodPhotoAnalyses"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS food_analysis_dietitian_read ON public."FoodPhotoAnalyses";
CREATE POLICY food_analysis_dietitian_read ON public."FoodPhotoAnalyses"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

DROP POLICY IF EXISTS food_analysis_items_read ON public."FoodPhotoAnalysisItems";
CREATE POLICY food_analysis_items_read ON public."FoodPhotoAnalysisItems"
    FOR SELECT TO authenticated
    USING (public.can_access_analysis("AnalysisID"));

DROP POLICY IF EXISTS food_analysis_items_write ON public."FoodPhotoAnalysisItems";
CREATE POLICY food_analysis_items_write ON public."FoodPhotoAnalysisItems"
    FOR INSERT TO authenticated
    WITH CHECK (
        EXISTS (
            SELECT 1
            FROM public."FoodPhotoAnalyses" AS analysis
            WHERE analysis."AnalysisID" = public."FoodPhotoAnalysisItems"."AnalysisID"
              AND (analysis."UserID" = auth.uid() OR public.is_admin())
        )
    );

DROP POLICY IF EXISTS food_analysis_items_update ON public."FoodPhotoAnalysisItems";
CREATE POLICY food_analysis_items_update ON public."FoodPhotoAnalysisItems"
    FOR UPDATE TO authenticated
    USING (
        EXISTS (
            SELECT 1
            FROM public."FoodPhotoAnalyses" AS analysis
            WHERE analysis."AnalysisID" = public."FoodPhotoAnalysisItems"."AnalysisID"
              AND (analysis."UserID" = auth.uid() OR public.is_admin())
        )
    )
    WITH CHECK (
        EXISTS (
            SELECT 1
            FROM public."FoodPhotoAnalyses" AS analysis
            WHERE analysis."AnalysisID" = public."FoodPhotoAnalysisItems"."AnalysisID"
              AND (analysis."UserID" = auth.uid() OR public.is_admin())
        )
    );

DROP POLICY IF EXISTS grocery_lists_own ON public."GroceryLists";
CREATE POLICY grocery_lists_own ON public."GroceryLists"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS grocery_items_access ON public."GroceryListItems";
CREATE POLICY grocery_items_access ON public."GroceryListItems"
    FOR ALL TO authenticated
    USING (public.can_access_grocery_list("GroceryListID"))
    WITH CHECK (public.can_access_grocery_list("GroceryListID"));

DROP POLICY IF EXISTS ai_conversations_own ON public."AiConversations";
CREATE POLICY ai_conversations_own ON public."AiConversations"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS ai_messages_access ON public."AiMessages";
CREATE POLICY ai_messages_access ON public."AiMessages"
    FOR ALL TO authenticated
    USING (public.can_access_conversation("ConversationID"))
    WITH CHECK (public.can_access_conversation("ConversationID"));

DROP POLICY IF EXISTS weekly_reports_own ON public."WeeklyNutritionReports";
CREATE POLICY weekly_reports_own ON public."WeeklyNutritionReports"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS weekly_reports_dietitian_read ON public."WeeklyNutritionReports";
CREATE POLICY weekly_reports_dietitian_read ON public."WeeklyNutritionReports"
    FOR SELECT TO authenticated
    USING (public.is_assigned_dietitian("UserID"));

-- Owners and admins can read usage for reporting. They cannot insert, change,
-- or delete it. A signed-in user must not be able to erase a future limit.
-- The trusted server connection has no JWT and is the only writer.
DROP POLICY IF EXISTS feature_usage_own ON public."FeatureUsageEvents";
DROP POLICY IF EXISTS feature_usage_read ON public."FeatureUsageEvents";
CREATE POLICY feature_usage_read ON public."FeatureUsageEvents"
    FOR SELECT TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS subscriptions_read ON public."Subscriptions";
CREATE POLICY subscriptions_read ON public."Subscriptions"
    FOR SELECT TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS subscriptions_admin ON public."Subscriptions";
CREATE POLICY subscriptions_admin ON public."Subscriptions"
    FOR ALL TO authenticated
    USING (public.is_admin())
    WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS notifications_own ON public."Notifications";
CREATE POLICY notifications_own ON public."Notifications"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS notification_preferences_own ON public."NotificationPreferences";
CREATE POLICY notification_preferences_own ON public."NotificationPreferences"
    FOR ALL TO authenticated
    USING ("UserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("UserID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS client_assignments_read ON public."ClientAssignments";
CREATE POLICY client_assignments_read ON public."ClientAssignments"
    FOR SELECT TO authenticated
    USING (
        "UserID" = auth.uid()
        OR "DietitianID" = auth.uid()
        OR public.is_admin()
    );

-- Consent is a client-created appointment that reached Booked or Completed.
-- A dietitian cannot insert an assignment for an arbitrary user.
DROP POLICY IF EXISTS client_assignments_write ON public."ClientAssignments";
CREATE POLICY client_assignments_write ON public."ClientAssignments"
    FOR INSERT TO authenticated
    WITH CHECK (
        "DietitianID" = auth.uid()
        AND "Status" = 'Active'
        AND public.assignment_has_booked_appointment("DietitianID", "UserID")
    );

DROP POLICY IF EXISTS client_assignments_update ON public."ClientAssignments";
CREATE POLICY client_assignments_update ON public."ClientAssignments"
    FOR UPDATE TO authenticated
    USING ("DietitianID" = auth.uid())
    WITH CHECK (
        "DietitianID" = auth.uid()
        AND (
            "Status" = 'Ended'
            OR public.assignment_has_booked_appointment("DietitianID", "UserID")
        )
    );

-- Public directories. Writes are limited to admins, the dietitian, or a clinic manager.

DROP POLICY IF EXISTS allergens_read ON public."Allergens";
CREATE POLICY allergens_read ON public."Allergens"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS allergens_admin ON public."Allergens";
CREATE POLICY allergens_admin ON public."Allergens"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS preferences_read ON public."DietaryPreferences";
CREATE POLICY preferences_read ON public."DietaryPreferences"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS preferences_admin ON public."DietaryPreferences";
CREATE POLICY preferences_admin ON public."DietaryPreferences"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS cuisines_read ON public."Cuisines";
CREATE POLICY cuisines_read ON public."Cuisines"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS cuisines_admin ON public."Cuisines";
CREATE POLICY cuisines_admin ON public."Cuisines"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS foods_read ON public."Foods";
CREATE POLICY foods_read ON public."Foods"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS foods_admin ON public."Foods";
CREATE POLICY foods_admin ON public."Foods"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS food_prices_read ON public."FoodPrices";
CREATE POLICY food_prices_read ON public."FoodPrices"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS food_prices_admin ON public."FoodPrices";
CREATE POLICY food_prices_admin ON public."FoodPrices"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS food_allergens_read ON public."FoodAllergens";
CREATE POLICY food_allergens_read ON public."FoodAllergens"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS food_allergens_admin ON public."FoodAllergens";
CREATE POLICY food_allergens_admin ON public."FoodAllergens"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS meals_read ON public."Meals";
CREATE POLICY meals_read ON public."Meals"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS meals_admin ON public."Meals";
CREATE POLICY meals_admin ON public."Meals"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS meal_ingredients_read ON public."MealIngredients";
CREATE POLICY meal_ingredients_read ON public."MealIngredients"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS meal_ingredients_admin ON public."MealIngredients";
CREATE POLICY meal_ingredients_admin ON public."MealIngredients"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

-- Public meal-catalog links: authenticated read, admin-only write (same as Meals).
DROP POLICY IF EXISTS meal_cuisines_read ON public."MealCuisines";
CREATE POLICY meal_cuisines_read ON public."MealCuisines"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS meal_cuisines_admin ON public."MealCuisines";
CREATE POLICY meal_cuisines_admin ON public."MealCuisines"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS meal_dietary_preferences_read ON public."MealDietaryPreferences";
CREATE POLICY meal_dietary_preferences_read ON public."MealDietaryPreferences"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS meal_dietary_preferences_admin ON public."MealDietaryPreferences";
CREATE POLICY meal_dietary_preferences_admin ON public."MealDietaryPreferences"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS restaurants_read ON public."Restaurants";
CREATE POLICY restaurants_read ON public."Restaurants"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS restaurants_admin ON public."Restaurants";
CREATE POLICY restaurants_admin ON public."Restaurants"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS dishes_read ON public."RestaurantDishes";
CREATE POLICY dishes_read ON public."RestaurantDishes"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS dishes_admin ON public."RestaurantDishes";
CREATE POLICY dishes_admin ON public."RestaurantDishes"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS dish_allergens_read ON public."DishAllergens";
CREATE POLICY dish_allergens_read ON public."DishAllergens"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS dish_allergens_admin ON public."DishAllergens";
CREATE POLICY dish_allergens_admin ON public."DishAllergens"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS plans_read ON public."SubscriptionPlans";
CREATE POLICY plans_read ON public."SubscriptionPlans"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS plans_admin ON public."SubscriptionPlans";
CREATE POLICY plans_admin ON public."SubscriptionPlans"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS entitlements_read ON public."PlanEntitlements";
CREATE POLICY entitlements_read ON public."PlanEntitlements"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS entitlements_admin ON public."PlanEntitlements";
CREATE POLICY entitlements_admin ON public."PlanEntitlements"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

DROP POLICY IF EXISTS settings_admin ON public."PlatformSettings";
CREATE POLICY settings_admin ON public."PlatformSettings"
    FOR ALL TO authenticated
    USING (public.is_admin()) WITH CHECK (public.is_admin());

-- FR-078: the system administrator manages clinics. FR-072 lets a clinic
-- administrator manage an existing clinic. Insert checks only WITH CHECK, so
-- a FOR ALL policy would let any signed-in user create a clinic.
DROP POLICY IF EXISTS clinics_read ON public."Clinics";
CREATE POLICY clinics_read ON public."Clinics"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS clinics_manage ON public."Clinics";
DROP POLICY IF EXISTS clinics_insert ON public."Clinics";
CREATE POLICY clinics_insert ON public."Clinics"
    FOR INSERT TO authenticated
    WITH CHECK (public.is_admin());
DROP POLICY IF EXISTS clinics_update ON public."Clinics";
CREATE POLICY clinics_update ON public."Clinics"
    FOR UPDATE TO authenticated
    USING ("ManagerUserID" = auth.uid() OR public.is_admin())
    WITH CHECK ("ManagerUserID" = auth.uid() OR public.is_admin());
DROP POLICY IF EXISTS clinics_delete ON public."Clinics";
CREATE POLICY clinics_delete ON public."Clinics"
    FOR DELETE TO authenticated
    USING (public.is_admin());

DROP POLICY IF EXISTS dietitians_read ON public."Dietitians";
CREATE POLICY dietitians_read ON public."Dietitians"
    FOR SELECT TO authenticated USING (true);
-- Profile edits stay on this policy. VerificationStatus changes are rejected
-- for every JWT by dietitians_protect_verification, including clinic managers.
-- FR-073: Scripts/ApplyAppointmentClinicOwnership.sql adds dietitians_protect_clinic, which rejects a
-- ClinicID change from every JWT on this policy too; only the trusted backend acting for an authorised
-- clinic administrator may change it, and each change is recorded in DietitianClinicChanges.
DROP POLICY IF EXISTS dietitians_manage ON public."Dietitians";
CREATE POLICY dietitians_manage ON public."Dietitians"
    FOR ALL TO authenticated
    USING (
        "DietitianID" = auth.uid()
        OR public.is_admin()
        OR EXISTS (
            SELECT 1
            FROM public."Clinics" AS clinic
            WHERE clinic."ClinicID" = public."Dietitians"."ClinicID"
              AND clinic."ManagerUserID" = auth.uid()
        )
    )
    WITH CHECK (
        "DietitianID" = auth.uid()
        OR public.is_admin()
        OR EXISTS (
            SELECT 1
            FROM public."Clinics" AS clinic
            WHERE clinic."ClinicID" = public."Dietitians"."ClinicID"
              AND clinic."ManagerUserID" = auth.uid()
        )
    );

DROP POLICY IF EXISTS dietitian_languages_read ON public."DietitianLanguages";
CREATE POLICY dietitian_languages_read ON public."DietitianLanguages"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS dietitian_languages_manage ON public."DietitianLanguages";
CREATE POLICY dietitian_languages_manage ON public."DietitianLanguages"
    FOR ALL TO authenticated
    USING ("DietitianID" = auth.uid() OR public.is_admin())
    WITH CHECK ("DietitianID" = auth.uid() OR public.is_admin());

DROP POLICY IF EXISTS availability_read ON public."DietitianAvailability";
CREATE POLICY availability_read ON public."DietitianAvailability"
    FOR SELECT TO authenticated USING (true);
DROP POLICY IF EXISTS availability_manage ON public."DietitianAvailability";
CREATE POLICY availability_manage ON public."DietitianAvailability"
    FOR ALL TO authenticated
    USING ("DietitianID" = auth.uid() OR public.is_admin())
    WITH CHECK ("DietitianID" = auth.uid() OR public.is_admin());

-- FR-073: a clinic administrator manages availability for dietitians in that
-- clinic. (The API does this through the trusted backend; Scripts/ApplyAppointmentClinicOwnership.sql
-- adds the open-window exclusion constraint and the DietitianAvailabilityChanges audit trigger.) FR-063 still lets each dietitian manage their own rows. Appointment
-- rows stay readable by the clinic manager and are not writable here; the
-- appointment trigger only allows the client, the dietitian, or the trusted
-- login to change status.
DROP POLICY IF EXISTS availability_clinic_manage ON public."DietitianAvailability";
CREATE POLICY availability_clinic_manage ON public."DietitianAvailability"
    FOR ALL TO authenticated
    USING (
        EXISTS (
            SELECT 1
            FROM public."Dietitians" AS dietitian
            JOIN public."Clinics" AS clinic
                ON clinic."ClinicID" = dietitian."ClinicID"
            WHERE dietitian."DietitianID" = public."DietitianAvailability"."DietitianID"
              AND clinic."ManagerUserID" = auth.uid()
        )
    )
    WITH CHECK (
        EXISTS (
            SELECT 1
            FROM public."Dietitians" AS dietitian
            JOIN public."Clinics" AS clinic
                ON clinic."ClinicID" = dietitian."ClinicID"
            WHERE dietitian."DietitianID" = public."DietitianAvailability"."DietitianID"
              AND clinic."ManagerUserID" = auth.uid()
        )
    );

-- FR-073: Scripts/ApplyAppointmentClinicOwnership.sql replaces this policy so a clinic manager reads
-- only appointments whose stored "ClinicID" is their clinic (recorded at booking; never through the
-- dietitian's current clinic). Apply it after this script and after Scripts/ApplyAppointmentHoldTimestamp.sql.
-- This copy is kept as the pre-FR-073 base so it still works on a database without that column.
DROP POLICY IF EXISTS appointments_read ON public."Appointments";
CREATE POLICY appointments_read ON public."Appointments"
    FOR SELECT TO authenticated
    USING (
        "UserID" = auth.uid()
        OR "DietitianID" = auth.uid()
        OR public.is_admin()
        OR EXISTS (
            SELECT 1
            FROM public."Dietitians" AS dietitian
            JOIN public."Clinics" AS clinic
                ON clinic."ClinicID" = dietitian."ClinicID"
            WHERE dietitian."DietitianID" = public."Appointments"."DietitianID"
              AND clinic."ManagerUserID" = auth.uid()
        )
    );

-- Clients may only request their own visit. The trigger forces PendingDeposit
-- and rejects a dietitian who is not Verified. Dietitian and admin JWTs cannot
-- insert a visit for someone else or set Booked.
DROP POLICY IF EXISTS appointments_insert ON public."Appointments";
CREATE POLICY appointments_insert ON public."Appointments"
    FOR INSERT TO authenticated
    WITH CHECK (
        "UserID" = auth.uid()
        AND "Status" = 'PendingDeposit'
        AND EXISTS (
            SELECT 1
            FROM public."Dietitians" AS dietitian
            WHERE dietitian."DietitianID" = public."Appointments"."DietitianID"
              AND dietitian."VerificationStatus" = 'Verified'
        )
    );

DROP POLICY IF EXISTS appointments_update ON public."Appointments";
CREATE POLICY appointments_update ON public."Appointments"
    FOR UPDATE TO authenticated
    USING (
        "UserID" = auth.uid()
        OR "DietitianID" = auth.uid()
    )
    WITH CHECK (
        "UserID" = auth.uid()
        OR "DietitianID" = auth.uid()
    );

-- FR-073: Scripts/ApplyAppointmentClinicOwnership.sql replaces this policy with the same branches plus
-- appointment deposits whose appointment's stored "ClinicID" is the manager's clinic. Payments."ClinicID"
-- stays for clinic-level records. This copy is the pre-FR-073 base.
DROP POLICY IF EXISTS payments_access ON public."Payments";
CREATE POLICY payments_access ON public."Payments"
    FOR SELECT TO authenticated
    USING (
        "UserID" = auth.uid()
        OR public.is_admin()
        OR EXISTS (
            SELECT 1
            FROM public."Clinics" AS clinic
            WHERE clinic."ClinicID" = public."Payments"."ClinicID"
              AND clinic."ManagerUserID" = auth.uid()
        )
    );

DROP POLICY IF EXISTS clinic_fees_access ON public."ClinicPlatformFees";
CREATE POLICY clinic_fees_access ON public."ClinicPlatformFees"
    FOR SELECT TO authenticated
    USING (
        public.is_admin()
        OR EXISTS (
            SELECT 1
            FROM public."Clinics" AS clinic
            WHERE clinic."ClinicID" = public."ClinicPlatformFees"."ClinicID"
              AND clinic."ManagerUserID" = auth.uid()
        )
    );

-- ---------------------------------------------------------------------------
-- Private photo bucket. Only id, name, and public were confirmed to exist
-- during the earlier read-only inspection. Mime limits are not set here.
-- Object names must start with the user's id: {auth.uid()}/file-name.jpg
-- Photo bytes are not stored in PostgreSQL.

INSERT INTO storage.buckets (id, name, public)
VALUES ('nutrition-photos', 'nutrition-photos', false)
ON CONFLICT (id) DO UPDATE SET public = false;

DROP POLICY IF EXISTS nutrition_photos_select ON storage.objects;
CREATE POLICY nutrition_photos_select ON storage.objects
    FOR SELECT TO authenticated
    USING (
        bucket_id = 'nutrition-photos'
        AND (
            (storage.foldername(name))[1] = auth.uid()::text
            OR public.is_assigned_dietitian(public.storage_folder_owner(name))
        )
    );

-- Dietitians can read an assigned client's object. They cannot upload,
-- rename, or delete it. The bucket remains private. The SRS does not grant
-- administrators access to private photo bytes, so no admin policy is added.

DROP POLICY IF EXISTS nutrition_photos_insert ON storage.objects;
CREATE POLICY nutrition_photos_insert ON storage.objects
    FOR INSERT TO authenticated
    WITH CHECK (
        bucket_id = 'nutrition-photos'
        AND (storage.foldername(name))[1] = auth.uid()::text
    );

DROP POLICY IF EXISTS nutrition_photos_update ON storage.objects;
CREATE POLICY nutrition_photos_update ON storage.objects
    FOR UPDATE TO authenticated
    USING (
        bucket_id = 'nutrition-photos'
        AND (storage.foldername(name))[1] = auth.uid()::text
    )
    WITH CHECK (
        bucket_id = 'nutrition-photos'
        AND (storage.foldername(name))[1] = auth.uid()::text
    );

DROP POLICY IF EXISTS nutrition_photos_delete ON storage.objects;
CREATE POLICY nutrition_photos_delete ON storage.objects
    FOR DELETE TO authenticated
    USING (
        bucket_id = 'nutrition-photos'
        AND (storage.foldername(name))[1] = auth.uid()::text
    );

-- ---------------------------------------------------------------------------
-- Triggers and extra constraints.
-- Trusted writes require session_user = smartnutrition_trusted and a null
-- auth.uid(). The table owner and the SQL editor are not trusted by themselves.
-- A signed-in Supabase JWT always has auth.uid() set, including Admin.
-- The functions below that decide trusted writes are SECURITY DEFINER.
-- They run as the role that executes this script, which must own the tables.
-- Execute is revoked from authenticated, so a client cannot call them directly.
-- session_user and auth.uid() still describe the caller inside those functions.
-- Requirement gap: the SRS requires a 50 percent deposit and does not define
-- a zero-price consultation. A price of zero cannot become Booked, because a
-- payment amount must be greater than zero. This script adds no waiver.
-- Requirement gap: the SRS does not define a deposit when a visit is
-- rescheduled. This script does not transfer or refund that deposit.
-- The new visit stays PendingDeposit until its own deposit is confirmed.
-- ---------------------------------------------------------------------------

-- Prefer JWT GUC settings over auth.uid() so smartnutrition_trusted does not
-- need USAGE on schema auth. TrustedConnection never sets request.jwt.*; a
-- signed-in JWT always has a non-empty sub claim and fails this check.
CREATE OR REPLACE FUNCTION public.is_trusted_backend()
RETURNS boolean
LANGUAGE sql
STABLE
SET search_path = pg_catalog, public, pg_temp
AS $$
    SELECT session_user = 'smartnutrition_trusted'
       AND NULLIF(current_setting('request.jwt.claim.sub', true), '') IS NULL
       AND COALESCE(
             NULLIF(current_setting('request.jwt.claims', true), '')::jsonb ->> 'sub',
             ''
           ) = '';
$$;

REVOKE ALL ON FUNCTION public.is_trusted_backend() FROM PUBLIC, anon, authenticated;

CREATE OR REPLACE FUNCTION public.protect_user_role()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF public.is_trusted_backend() THEN
        RETURN NEW;
    END IF;

    IF TG_OP = 'INSERT' THEN
        NEW."Role" := 'User';
        RETURN NEW;
    END IF;

    IF NEW."Role" IS DISTINCT FROM OLD."Role"
       OR NEW."UserID" IS DISTINCT FROM OLD."UserID" THEN
        RAISE EXCEPTION 'role_change_requires_trusted_backend';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS users_protect_role ON public."Users";
CREATE TRIGGER users_protect_role
    BEFORE INSERT OR UPDATE ON public."Users"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_user_role();

CREATE OR REPLACE FUNCTION public.protect_dietitian_verification()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF public.is_trusted_backend() THEN
        RETURN NEW;
    END IF;

    IF TG_OP = 'INSERT' THEN
        NEW."VerificationStatus" := 'Pending';
        IF NEW."DietitianID" IS DISTINCT FROM auth.uid() THEN
            RAISE EXCEPTION 'dietitian_profile_requires_own_id';
        END IF;
        RETURN NEW;
    END IF;

    IF NEW."VerificationStatus" IS DISTINCT FROM OLD."VerificationStatus" THEN
        RAISE EXCEPTION 'verification_requires_trusted_backend';
    END IF;

    IF NEW."DietitianID" IS DISTINCT FROM OLD."DietitianID" THEN
        RAISE EXCEPTION 'dietitian_id_is_immutable';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS dietitians_protect_verification ON public."Dietitians";
CREATE TRIGGER dietitians_protect_verification
    BEFORE INSERT OR UPDATE ON public."Dietitians"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_dietitian_verification();

-- Payment workflow this database can enforce. There is no card, Whish, or OMT
-- client in this project. The .NET API must verify a provider callback before
-- it writes Status = Succeeded. A client-supplied status is rejected because
-- auth.uid() is set on a Supabase JWT.
--
-- One transaction, in this order:
--   1. Insert or update the payment as Succeeded only after provider proof.
--   2. Amount must equal ROUND(ConsultationPriceSnapshot * 0.5, 2).
--   3. Then set the appointment to Booked.
-- A second Succeeded or Refunded deposit for the same appointment is rejected.
-- A Failed row does not count. A duplicate callback should be treated as
-- success only when ProviderReference matches the existing settled row.
-- To refund, set the appointment to Cancelled before setting the payment to
-- Refunded. A Booked appointment cannot keep a refunded deposit.
--
-- FR-069: Scripts/ApplyPaymentAttempts.sql adds payment-attempt columns, the RefundPending and Reversed
-- statuses and the PaymentCallbackEvents table, and replaces this function with these same rules plus
-- the payment-attempt rules. Apply it after this script and after Scripts/ApplyAppointmentHoldTimestamp.sql.
-- This copy is kept as the pre-FR-069 base so it still works on a database without those columns.
CREATE OR REPLACE FUNCTION public.protect_payment_write()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'payment_writes_require_trusted_backend';
    END IF;

    IF TG_OP = 'DELETE' THEN
        IF OLD."Purpose" = 'AppointmentDeposit'
           AND OLD."Status" = 'Succeeded'
           AND EXISTS (
               SELECT 1
               FROM public."Appointments" AS appointment
               WHERE appointment."AppointmentID" = OLD."AppointmentID"
                 AND appointment."Status" = 'Booked'
           ) THEN
            RAISE EXCEPTION 'cannot_delete_deposit_for_booked_appointment';
        END IF;
        RETURN OLD;
    END IF;

    IF TG_OP = 'UPDATE'
       AND OLD."Status" = 'Refunded'
       AND NEW."Status" = 'Succeeded' THEN
        RAISE EXCEPTION 'refunded_payment_cannot_succeed';
    END IF;

    IF NEW."Purpose" = 'AppointmentDeposit'
       AND NEW."Status" IN ('Succeeded', 'Refunded')
       AND EXISTS (
           SELECT 1
           FROM public."Payments" AS payment
           WHERE payment."AppointmentID" = NEW."AppointmentID"
             AND payment."Purpose" = 'AppointmentDeposit'
             AND payment."Status" IN ('Succeeded', 'Refunded')
             AND payment."PaymentID" IS DISTINCT FROM NEW."PaymentID"
       ) THEN
        RAISE EXCEPTION 'deposit_already_settled';
    END IF;

    -- FR-069 compares the deposit with half the consultation price only when the
    -- currency codes are the same. No conversion rate is applied.
    -- Budgets, dish prices, food prices, and plan costs are not compared here.
    IF NEW."Purpose" = 'AppointmentDeposit' AND NEW."Status" = 'Succeeded' THEN
        IF NOT EXISTS (
            SELECT 1
            FROM public."Appointments" AS appointment
            WHERE appointment."AppointmentID" = NEW."AppointmentID"
              AND NEW."Amount" = ROUND(appointment."ConsultationPriceSnapshot" * 0.5, 2)
              AND NEW."Currency" = appointment."ConsultationCurrency"
        ) THEN
            RAISE EXCEPTION 'deposit_amount_mismatch';
        END IF;
    END IF;

    IF TG_OP = 'UPDATE'
       AND OLD."Purpose" = 'AppointmentDeposit'
       AND OLD."Status" = 'Succeeded'
       AND NEW."Status" = 'Refunded'
       AND EXISTS (
           SELECT 1
           FROM public."Appointments" AS appointment
           WHERE appointment."AppointmentID" = NEW."AppointmentID"
             AND appointment."Status" = 'Booked'
       ) THEN
        RAISE EXCEPTION 'refund_requires_unbooked_appointment';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS payments_protect_write ON public."Payments";
CREATE TRIGGER payments_protect_write
    BEFORE INSERT OR UPDATE OR DELETE ON public."Payments"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_payment_write();

-- FR-068: Scripts/ApplyAppointmentHoldTimestamp.sql adds Appointments."CreatedAt" and replaces this
-- function with these same rules plus the 30-minute deposit-hold rules. Apply it after this script.
-- This copy is kept as the pre-FR-068 base so it still works on a database without that column.
CREATE OR REPLACE FUNCTION public.protect_appointment_status()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    deposit numeric(10, 2) := ROUND(NEW."ConsultationPriceSnapshot" * 0.5, 2);
BEGIN
    IF TG_OP = 'INSERT'
       OR (
           TG_OP = 'UPDATE'
           AND NEW."Status" = 'Booked'
           AND OLD."Status" IS DISTINCT FROM 'Booked'
       ) THEN
        IF NOT EXISTS (
            SELECT 1
            FROM public."Dietitians" AS dietitian
            WHERE dietitian."DietitianID" = NEW."DietitianID"
              AND dietitian."VerificationStatus" = 'Verified'
        ) THEN
            RAISE EXCEPTION 'booking_requires_verified_dietitian';
        END IF;
    END IF;

    IF TG_OP = 'UPDATE'
       AND (
           NEW."ConsultationPriceSnapshot" IS DISTINCT FROM OLD."ConsultationPriceSnapshot"
           OR NEW."ConsultationCurrency" IS DISTINCT FROM OLD."ConsultationCurrency"
       )
       AND EXISTS (
           SELECT 1
           FROM public."Payments" AS payment
           WHERE payment."AppointmentID" = NEW."AppointmentID"
             AND payment."Purpose" = 'AppointmentDeposit'
             AND payment."Status" = 'Succeeded'
       ) THEN
        RAISE EXCEPTION 'price_locked_after_deposit';
    END IF;

    IF public.is_trusted_backend() THEN
        IF NEW."Status" = 'Booked'
           AND (TG_OP = 'INSERT' OR OLD."Status" IS DISTINCT FROM 'Booked')
           AND NOT EXISTS (
               SELECT 1
               FROM public."Payments" AS payment
               WHERE payment."AppointmentID" = NEW."AppointmentID"
                 AND payment."Purpose" = 'AppointmentDeposit'
                 AND payment."Status" = 'Succeeded'
                 AND payment."Amount" = deposit
                 AND payment."Currency" = NEW."ConsultationCurrency"
           ) THEN
            RAISE EXCEPTION 'booked_requires_matching_deposit';
        END IF;
        RETURN NEW;
    END IF;

    IF TG_OP = 'INSERT' THEN
        IF NEW."UserID" IS DISTINCT FROM auth.uid()
           OR NEW."Status" IS DISTINCT FROM 'PendingDeposit' THEN
            RAISE EXCEPTION 'client_can_only_request_pending_appointment';
        END IF;
        RETURN NEW;
    END IF;

    IF NEW."UserID" IS DISTINCT FROM OLD."UserID"
       OR NEW."DietitianID" IS DISTINCT FROM OLD."DietitianID"
       OR NEW."ConsultationPriceSnapshot" IS DISTINCT FROM OLD."ConsultationPriceSnapshot"
       OR NEW."ConsultationCurrency" IS DISTINCT FROM OLD."ConsultationCurrency" THEN
        RAISE EXCEPTION 'appointment_identity_and_price_are_immutable';
    END IF;

    -- PendingDeposit may still change its requested time. Booked, cancelled,
    -- completed, and rescheduled rows keep the time and mode that were stored.
    -- FR-066 changes status. It does not rewrite a booked visit in place.
    IF OLD."Status" IS DISTINCT FROM 'PendingDeposit'
       AND (
           NEW."StartsAt" IS DISTINCT FROM OLD."StartsAt"
           OR NEW."EndsAt" IS DISTINCT FROM OLD."EndsAt"
           OR NEW."Mode" IS DISTINCT FROM OLD."Mode"
       ) THEN
        RAISE EXCEPTION 'appointment_schedule_is_immutable';
    END IF;

    IF NEW."Status" IS NOT DISTINCT FROM OLD."Status" THEN
        RETURN NEW;
    END IF;

    IF OLD."UserID" = auth.uid()
       AND (
           (OLD."Status" = 'PendingDeposit' AND NEW."Status" = 'Cancelled')
           OR (OLD."Status" = 'Booked' AND NEW."Status" IN ('Cancelled', 'Rescheduled'))
       ) THEN
        RETURN NEW;
    END IF;

    IF OLD."DietitianID" = auth.uid()
       AND OLD."Status" = 'Booked'
       AND NEW."Status" = 'Completed' THEN
        RETURN NEW;
    END IF;

    RAISE EXCEPTION 'appointment_status_transition_not_allowed';
END;
$$;

DROP TRIGGER IF EXISTS appointments_protect_status ON public."Appointments";
CREATE TRIGGER appointments_protect_status
    BEFORE INSERT OR UPDATE ON public."Appointments"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_appointment_status();

CREATE OR REPLACE FUNCTION public.protect_client_assignment()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF TG_OP = 'UPDATE' THEN
        IF NEW."UserID" IS DISTINCT FROM OLD."UserID"
           OR NEW."DietitianID" IS DISTINCT FROM OLD."DietitianID" THEN
            RAISE EXCEPTION 'assignment_parties_are_immutable';
        END IF;
        IF NEW."Status" = 'Ended' THEN
            RETURN NEW;
        END IF;
    END IF;

    IF NEW."Status" IS DISTINCT FROM 'Active'
       OR NOT public.assignment_has_booked_appointment(NEW."DietitianID", NEW."UserID") THEN
        RAISE EXCEPTION 'assignment_requires_booked_appointment';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS client_assignments_protect ON public."ClientAssignments";
CREATE TRIGGER client_assignments_protect
    BEFORE INSERT OR UPDATE ON public."ClientAssignments"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_client_assignment();

-- A home-meal change and a restaurant-dish change are both rows in MealChanges.
-- Both consume this same daily quota. There is no second quota table.
-- This trigger does not see MealSlots. Updating a slot without inserting a
-- MealChanges row does not consume the quota. The database does not enforce
-- atomicity between those writes. The application service must update the slot
-- and insert the MealChanges row in one transaction, as the plan owner.
-- The first selection has no previous meal or dish, so it is not a MealChanges row.
-- A database trigger on the slot would have to invent that distinction and
-- would also count a dietitian edit, which FR-016 does not define.
-- The user's profile timezone still chooses a new calendar day. The fallback
-- is UTC (same as MealPlanService.FindZone). A quota row stores the zone that
-- opened its day. While the current instant still falls on that date in that
-- saved zone, a profile timezone change reuses the row and cannot grant
-- another free swap.
-- The quota row is locked with SELECT FOR UPDATE. The matching Premium
-- subscription row is locked too, so a cancellation waits for the swap.
-- Deleting a MealChanges row does not return the quota.
CREATE OR REPLACE FUNCTION public.enforce_meal_swap()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    plan_owner uuid;
    zone text;
    swap_date date;
    free_used integer;
    premium_subscription uuid;
    quota_row record;
BEGIN
    IF TG_OP = 'UPDATE' THEN
        IF NEW."UserID" IS DISTINCT FROM OLD."UserID"
           OR NEW."SlotID" IS DISTINCT FROM OLD."SlotID" THEN
            RAISE EXCEPTION 'swap_identity_is_immutable';
        END IF;
        RETURN NEW;
    END IF;

    SELECT plan."UserID"
    INTO plan_owner
    FROM public."MealSlots" AS slot
    JOIN public."PlanDays" AS day ON day."PlanDayID" = slot."PlanDayID"
    JOIN public."MealPlans" AS plan ON plan."PlanID" = day."PlanID"
    WHERE slot."SlotID" = NEW."SlotID";

    IF plan_owner IS NULL OR plan_owner IS DISTINCT FROM NEW."UserID" THEN
        RAISE EXCEPTION 'swap_user_must_own_plan';
    END IF;

    NEW."ChangedAt" := clock_timestamp();

    SELECT profile."TimeZone"
    INTO zone
    FROM public."UserProfiles" AS profile
    WHERE profile."UserID" = NEW."UserID"
    FOR UPDATE;

    IF zone IS NULL
       OR NOT EXISTS (SELECT 1 FROM pg_timezone_names WHERE name = zone) THEN
        zone := 'UTC';
    END IF;

    free_used := NULL;
    FOR quota_row IN
        SELECT quota."SwapDate", quota."FreeSwapsUsed", quota."TimeZone"
        FROM public."DailyMealSwapQuotas" AS quota
        WHERE quota."UserID" = NEW."UserID"
          AND quota."SwapDate" BETWEEN ((NEW."ChangedAt" AT TIME ZONE 'UTC')::date - 1)
                                   AND ((NEW."ChangedAt" AT TIME ZONE 'UTC')::date + 1)
        ORDER BY quota."FreeSwapsUsed" DESC, quota."SwapDate" DESC
        FOR UPDATE
    LOOP
        BEGIN
            IF (NEW."ChangedAt" AT TIME ZONE quota_row."TimeZone")::date
               = quota_row."SwapDate" THEN
                swap_date := quota_row."SwapDate";
                free_used := quota_row."FreeSwapsUsed";
                EXIT;
            END IF;
        EXCEPTION
            WHEN invalid_parameter_value THEN
                NULL;
        END;
    END LOOP;

    IF free_used IS NULL THEN
        swap_date := (NEW."ChangedAt" AT TIME ZONE zone)::date;

        INSERT INTO public."DailyMealSwapQuotas" (
            "UserID", "SwapDate", "FreeSwapsUsed", "ExtraSwapsUsed", "TimeZone"
        )
        VALUES (NEW."UserID", swap_date, 0, 0, zone)
        ON CONFLICT ("UserID", "SwapDate") DO NOTHING;

        SELECT quota."FreeSwapsUsed"
        INTO free_used
        FROM public."DailyMealSwapQuotas" AS quota
        WHERE quota."UserID" = NEW."UserID"
          AND quota."SwapDate" = swap_date
        FOR UPDATE;
    END IF;

    IF free_used = 0 THEN
        UPDATE public."DailyMealSwapQuotas"
        SET "FreeSwapsUsed" = 1
        WHERE "UserID" = NEW."UserID"
          AND "SwapDate" = swap_date;
        RETURN NEW;
    END IF;

    SELECT subscription."SubscriptionID"
    INTO premium_subscription
    FROM public."Subscriptions" AS subscription
    WHERE subscription."UserID" = NEW."UserID"
      AND subscription."Status" = 'Active'
      AND swap_date BETWEEN subscription."StartDate" AND subscription."EndDate"
      AND EXISTS (
          SELECT 1
          FROM public."PlanEntitlements" AS entitlement
          WHERE entitlement."SubscriptionPlanID" = subscription."SubscriptionPlanID"
            AND entitlement."FeatureCode" = 'MultipleMealSwaps'
            AND entitlement."AccessMode" <> 'Unavailable'
      )
    ORDER BY subscription."SubscriptionID"
    LIMIT 1
    FOR UPDATE OF subscription;

    IF premium_subscription IS NOT NULL THEN
        UPDATE public."DailyMealSwapQuotas"
        SET "ExtraSwapsUsed" = "ExtraSwapsUsed" + 1
        WHERE "UserID" = NEW."UserID"
          AND "SwapDate" = swap_date;
        RETURN NEW;
    END IF;

    RAISE EXCEPTION 'free_swap_limit';
END;
$$;

DROP TRIGGER IF EXISTS meal_changes_enforce_swap ON public."MealChanges";
CREATE TRIGGER meal_changes_enforce_swap
    BEFORE INSERT OR UPDATE ON public."MealChanges"
    FOR EACH ROW
    EXECUTE FUNCTION public.enforce_meal_swap();

CREATE OR REPLACE FUNCTION public.enforce_plan_day_range()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM public."MealPlans" AS plan
        WHERE plan."PlanID" = NEW."PlanID"
          AND NEW."PlanDate" BETWEEN plan."StartDate" AND plan."EndDate"
    ) THEN
        RAISE EXCEPTION 'plan_day_outside_plan';
    END IF;
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS plan_days_enforce_range ON public."PlanDays";
CREATE TRIGGER plan_days_enforce_range
    BEFORE INSERT OR UPDATE ON public."PlanDays"
    FOR EACH ROW
    EXECUTE FUNCTION public.enforce_plan_day_range();

CREATE OR REPLACE FUNCTION public.enforce_plan_covers_days()
RETURNS trigger
LANGUAGE plpgsql
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF EXISTS (
        SELECT 1
        FROM public."PlanDays" AS day
        WHERE day."PlanID" = NEW."PlanID"
          AND (
              day."PlanDate" < NEW."StartDate"
              OR day."PlanDate" > NEW."EndDate"
          )
    ) THEN
        RAISE EXCEPTION 'plan_dates_exclude_existing_days';
    END IF;
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS meal_plans_cover_days ON public."MealPlans";
CREATE TRIGGER meal_plans_cover_days
    BEFORE UPDATE OF "StartDate", "EndDate" ON public."MealPlans"
    FOR EACH ROW
    EXECUTE FUNCTION public.enforce_plan_covers_days();

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'EX_ClinicPlatformFees_NoOverlap'
    ) THEN
        ALTER TABLE public."ClinicPlatformFees"
            ADD CONSTRAINT "EX_ClinicPlatformFees_NoOverlap"
            EXCLUDE USING gist (
                "ClinicID" WITH =,
                daterange("PeriodStart", "PeriodEnd", '[]') WITH &&
            );
    END IF;
END $$;

-- Usage rows are evidence for a future limit. Authenticated users, including
-- admins, cannot write them. Only the smartnutrition_trusted login can.
CREATE OR REPLACE FUNCTION public.protect_feature_usage()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF NOT public.is_trusted_backend() THEN
        RAISE EXCEPTION 'feature_usage_writes_require_trusted_backend';
    END IF;

    IF TG_OP = 'DELETE' THEN
        RETURN OLD;
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS feature_usage_protect_write ON public."FeatureUsageEvents";
CREATE TRIGGER feature_usage_protect_write
    BEFORE INSERT OR UPDATE OR DELETE ON public."FeatureUsageEvents"
    FOR EACH ROW
    EXECUTE FUNCTION public.protect_feature_usage();

-- A scheduled occasion and a water log are the same drink only when linked.
-- The link cannot invent milliliters, and the log must belong to the plan owner.
CREATE OR REPLACE FUNCTION public.enforce_scheduled_water_log()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF NEW."WaterLogID" IS NULL THEN
        RETURN NEW;
    END IF;

    IF NOT EXISTS (
        SELECT 1
        FROM public."WaterLogs" AS log
        JOIN public."PlanDays" AS day ON day."PlanDayID" = NEW."PlanDayID"
        JOIN public."MealPlans" AS plan ON plan."PlanID" = day."PlanID"
        WHERE log."WaterLogID" = NEW."WaterLogID"
          AND log."UserID" = plan."UserID"
    ) THEN
        RAISE EXCEPTION 'water_log_must_belong_to_plan_owner';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS scheduled_water_enforce_log ON public."ScheduledWaterIntakes";
CREATE TRIGGER scheduled_water_enforce_log
    BEFORE INSERT OR UPDATE OF "WaterLogID", "PlanDayID" ON public."ScheduledWaterIntakes"
    FOR EACH ROW
    EXECUTE FUNCTION public.enforce_scheduled_water_log();

-- A linked log is a quantity, not a second copy of the schedule count.
-- Changing its owner would attach those milliliters to a different person
-- while the occasion still points at the log. EF has no cross-table check for this.
-- Unlink the occasion before changing the owner. Completion does not insert a log.
CREATE OR REPLACE FUNCTION public.enforce_linked_water_log_owner()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF TG_OP = 'UPDATE'
       AND NEW."UserID" IS DISTINCT FROM OLD."UserID"
       AND EXISTS (
           SELECT 1
           FROM public."ScheduledWaterIntakes" AS intake
           WHERE intake."WaterLogID" = NEW."WaterLogID"
       ) THEN
        RAISE EXCEPTION 'linked_water_log_owner_is_fixed';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS water_logs_protect_linked_owner ON public."WaterLogs";
CREATE TRIGGER water_logs_protect_linked_owner
    BEFORE UPDATE OF "UserID" ON public."WaterLogs"
    FOR EACH ROW
    EXECUTE FUNCTION public.enforce_linked_water_log_owner();

-- FR-014 and FR-044. A food log may point at a scheduled slot.
-- EF stores the foreign key. It cannot require the slot's plan owner to be the log user.
-- The logged meal and dish may differ from the slot's current selection.
CREATE OR REPLACE FUNCTION public.enforce_food_log_schedule()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF NEW."MealSlotID" IS NULL THEN
        RETURN NEW;
    END IF;

    IF NOT EXISTS (
        SELECT 1
        FROM public."MealSlots" AS slot
        JOIN public."PlanDays" AS day ON day."PlanDayID" = slot."PlanDayID"
        JOIN public."MealPlans" AS plan ON plan."PlanID" = day."PlanID"
        WHERE slot."SlotID" = NEW."MealSlotID"
          AND plan."UserID" = NEW."UserID"
    ) THEN
        RAISE EXCEPTION 'food_log_slot_must_belong_to_log_owner';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS food_logs_enforce_schedule ON public."FoodLogs";
CREATE TRIGGER food_logs_enforce_schedule
    BEFORE INSERT OR UPDATE OF "MealSlotID", "UserID" ON public."FoodLogs"
    FOR EACH ROW
    EXECUTE FUNCTION public.enforce_food_log_schedule();

-- FR-041 through FR-043. These predicates match the EF checks.
-- CK_FoodPhotoAnalyses_Confirmed: a food log is referenced exactly when Status is Confirmed.
-- CK_FoodLogs_AiConfirmed: an AI log exists only after user confirmation.
-- An analysis may contain no items. A manual or plan log does not need ConfirmedByUser,
-- because the analysis status is the photo confirmation.
-- The item trigger below is not representable as an EF check.
CREATE OR REPLACE FUNCTION public.enforce_photo_analysis_confirmation()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
BEGIN
    IF NEW."Status" IS DISTINCT FROM 'Confirmed'
       AND EXISTS (
           SELECT 1
           FROM public."FoodPhotoAnalysisItems" AS item
           WHERE item."AnalysisID" = NEW."AnalysisID"
             AND item."FoodLogItemID" IS NOT NULL
       ) THEN
        RAISE EXCEPTION 'photo_food_requires_confirmation';
    END IF;

    IF NEW."Status" = 'Confirmed'
       AND NOT EXISTS (
           SELECT 1
           FROM public."FoodLogs" AS log
           WHERE log."FoodLogID" = NEW."FoodLogID"
             AND log."UserID" = NEW."UserID"
             AND (log."Source" <> 'AI' OR log."ConfirmedByUser" = TRUE)
       ) THEN
        RAISE EXCEPTION 'confirmed_analysis_requires_confirmed_food_log';
    END IF;

    RETURN NEW;
END;
$$;

-- EF cannot check another table. This is the same rule as the analysis trigger's item scan:
-- FoodLogItemID is allowed only when the parent analysis is Confirmed,
-- and the food-log item's FoodLogID equals that analysis FoodLogID.
CREATE OR REPLACE FUNCTION public.enforce_photo_item_confirmation()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog, public, pg_temp
AS $$
DECLARE
    analysis_status text;
    analysis_log uuid;
    analysis_user uuid;
    item_log uuid;
    item_user uuid;
BEGIN
    IF NEW."FoodLogItemID" IS NULL THEN
        RETURN NEW;
    END IF;

    SELECT analysis."Status", analysis."FoodLogID", analysis."UserID"
    INTO analysis_status, analysis_log, analysis_user
    FROM public."FoodPhotoAnalyses" AS analysis
    WHERE analysis."AnalysisID" = NEW."AnalysisID";

    IF analysis_status IS DISTINCT FROM 'Confirmed' OR analysis_log IS NULL THEN
        RAISE EXCEPTION 'photo_food_requires_confirmation';
    END IF;

    SELECT item."FoodLogID", log."UserID"
    INTO item_log, item_user
    FROM public."FoodLogItems" AS item
    JOIN public."FoodLogs" AS log ON log."FoodLogID" = item."FoodLogID"
    WHERE item."FoodLogItemID" = NEW."FoodLogItemID";

    IF item_log IS DISTINCT FROM analysis_log
       OR item_user IS DISTINCT FROM analysis_user THEN
        RAISE EXCEPTION 'photo_item_must_belong_to_confirmed_log';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS food_photo_analyses_enforce_confirmation ON public."FoodPhotoAnalyses";
CREATE TRIGGER food_photo_analyses_enforce_confirmation
    BEFORE INSERT OR UPDATE OF "Status", "FoodLogID" ON public."FoodPhotoAnalyses"
    FOR EACH ROW
    EXECUTE FUNCTION public.enforce_photo_analysis_confirmation();

DROP TRIGGER IF EXISTS food_photo_items_enforce_confirmation ON public."FoodPhotoAnalysisItems";
CREATE TRIGGER food_photo_items_enforce_confirmation
    BEFORE INSERT OR UPDATE OF "FoodLogItemID", "AnalysisID" ON public."FoodPhotoAnalysisItems"
    FOR EACH ROW
    EXECUTE FUNCTION public.enforce_photo_item_confirmation();

REVOKE ALL ON FUNCTION public.protect_user_role() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.protect_dietitian_verification() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.protect_payment_write() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.protect_appointment_status() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.protect_client_assignment() FROM PUBLIC, anon, authenticated;
-- enforce_meal_swap EXECUTE is set below (smartnutrition_api only; order-safe).
REVOKE ALL ON FUNCTION public.enforce_plan_day_range() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.enforce_plan_covers_days() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.protect_feature_usage() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.enforce_scheduled_water_log() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.enforce_linked_water_log_owner() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.enforce_food_log_schedule() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.enforce_photo_analysis_confirmation() FROM PUBLIC, anon, authenticated;
REVOKE ALL ON FUNCTION public.enforce_photo_item_confirmation() FROM PUBLIC, anon, authenticated;

-- The privileged login fires these triggers. Authenticated callers stay revoked.
-- enforce_meal_swap is excluded: MealPlanService uses UserConnection
-- (smartnutrition_api → SET LOCAL ROLE authenticated), not TrustedConnection.
GRANT EXECUTE ON FUNCTION public.is_trusted_backend() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.protect_user_role() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.protect_dietitian_verification() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.protect_payment_write() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.protect_appointment_status() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.protect_client_assignment() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.enforce_plan_day_range() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.enforce_plan_covers_days() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.protect_feature_usage() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.enforce_scheduled_water_log() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.enforce_linked_water_log_owner() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.enforce_food_log_schedule() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.enforce_photo_analysis_confirmation() TO smartnutrition_trusted;
GRANT EXECUTE ON FUNCTION public.enforce_photo_item_confirmation() TO smartnutrition_trusted;

-- Same ACL as Scripts/ApplyMealSwapQuotaTrigger.sql so either apply order ends
-- with EXECUTE only for smartnutrition_api (never smartnutrition_trusted).
DO $meal_swap_acl$
BEGIN
    REVOKE ALL ON FUNCTION public.enforce_meal_swap() FROM PUBLIC;
    REVOKE ALL ON FUNCTION public.enforce_meal_swap() FROM anon;
    REVOKE ALL ON FUNCTION public.enforce_meal_swap() FROM authenticated;

    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'smartnutrition_trusted') THEN
        REVOKE ALL ON FUNCTION public.enforce_meal_swap() FROM smartnutrition_trusted;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'smartnutrition_api') THEN
        RAISE EXCEPTION
            'smartnutrition_api must exist before granting execute on enforce_meal_swap (see Scripts/ProposedUserSessionLogin.sql)';
    END IF;

    GRANT EXECUTE ON FUNCTION public.enforce_meal_swap() TO smartnutrition_api;
END
$meal_swap_acl$;

COMMIT;
