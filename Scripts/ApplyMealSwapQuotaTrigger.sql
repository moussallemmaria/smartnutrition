-- FR-016 / FR-017 / FR-020 / FR-021 companion.
-- Durable daily free-swap enforcement for public."MealChanges".
--
-- REVIEW / APPLY ONLY AFTER explicit approval. Do not run against the shared
-- Supabase project until approved. This script does not create tables or seed
-- data; it only (re)creates the enforce_meal_swap function and trigger that
-- already appear in Scripts/ProposedSupabaseAuthRlsAndStorage.sql, then hardens
-- EXECUTE privileges for the live API login.
--
-- Verified API database role (from ConnectionStrings / ProposedUserSessionLogin):
--   UserConnection login: smartnutrition_api
--     (pooler form smartnutrition_api.<project-ref>; DB role is smartnutrition_api)
--   Per-request session: SET LOCAL ROLE authenticated (Data/UserScopedDatabase.cs)
--   DefaultConnection: postgres (owner / migrations only — not the meal-plan API path)
--   smartnutrition_trusted: proposed future TrustedConnection; not the live API role
--
-- EXECUTE ACL (identical DO $meal_swap_acl$ in both this file and the proposed
-- RLS script): REVOKE PUBLIC/anon/authenticated/(smartnutrition_trusted if
-- present); GRANT only smartnutrition_api. Clients cannot call this SECURITY
-- DEFINER function directly; BEFORE triggers still fire on permitted writes.
--
-- What it protects (across every API instance sharing the database):
--   BR-009 / FR-016 / FR-020  first MealChanges insert of the user's local day
--                             consumes FreeSwapsUsed = 1
--   BR-010 / FR-017 / FR-021  further inserts require an Active subscription
--                             covering that day with MultipleMealSwaps
--                             AccessMode <> Unavailable; otherwise RAISE
--                             'free_swap_limit' (mapped to HTTP 402 by the API)
--
-- What it does NOT enforce (left to MealPlanService):
--   FR-022 / BR-011  editing meals on plan days other than today
--                    (MultiDayPlanEditing). The trigger has no notion of
--                    "today vs other plan day"; the service refuses those
--                    requests before writing.
--   Past-day edits   refused by the service (400).
--
-- UPDATE path: identity (UserID, SlotID) is immutable here. Quota runs on INSERT
-- only. Proposed RLS (when applied) further limits meal_changes_update to
-- UserID = auth.uid() AND can_modify_slot(SlotID). Updating a history row cannot
-- create a new free swap or retarget another user's slot, so no extra UPDATE
-- ownership/quota logic is required in this function.
--
-- Null/invalid profile TimeZone falls back to UTC, matching
-- MealPlanService.FindZone (not Asia/Beirut).
--
-- Application layer still re-checks PlanAccess and uses a per-user lock so a
-- refused request never partially saves options. The trigger is the durable
-- backstop when two API processes race.
--
-- Prerequisites: tables MealChanges, DailyMealSwapQuotas, MealSlots, PlanDays,
-- MealPlans, UserProfiles, Subscriptions, PlanEntitlements already exist.
-- Role smartnutrition_api must already exist (Scripts/ProposedUserSessionLogin.sql).

BEGIN;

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

    -- Match MealPlanService.FindZone: invalid/missing zone → UTC.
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
            IF (NEW."ChangedAt" AT TIME ZONE (quota_row)."TimeZone")::date
               = (quota_row)."SwapDate" THEN
                swap_date := (quota_row)."SwapDate";
                free_used := (quota_row)."FreeSwapsUsed";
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

-- Same ACL as Scripts/ProposedSupabaseAuthRlsAndStorage.sql so either apply
-- order ends with EXECUTE only for smartnutrition_api (never
-- smartnutrition_trusted). Revoke obsolete roles only when they exist so this
-- companion can run before the trusted role is created.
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

-- Post-apply checks (run separately, read-only):
-- SELECT tgname FROM pg_trigger WHERE tgname = 'meal_changes_enforce_swap';
-- SELECT proname FROM pg_proc WHERE proname = 'enforce_meal_swap';
-- SELECT rolname, rolcanlogin, rolinherit, rolbypassrls
--   FROM pg_roles WHERE rolname = 'smartnutrition_api';
-- SELECT has_function_privilege('smartnutrition_api', 'public.enforce_meal_swap()', 'EXECUTE');
-- SELECT has_function_privilege('authenticated', 'public.enforce_meal_swap()', 'EXECUTE');
-- SELECT has_function_privilege('smartnutrition_trusted', 'public.enforce_meal_swap()', 'EXECUTE');
