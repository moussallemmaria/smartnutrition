-- FR-017 / FR-021 fix: enforce_meal_swap() record-field references (isolated project only).
--
-- Defect: inside the existing-quota-row loop the function read the loop record as
-- (quota_row)."TimeZone" / (quota_row)."SwapDate" / (quota_row)."FreeSwapsUsed".
-- The parentheses turn the record into an anonymous composite value, so PostgreSQL
-- fails with 42703 "could not identify column ... in record data type". The branch runs
-- only when the user already has a swap-quota row (the second swap of a day), so every
-- Premium second swap returned HTTP 500.
--
-- Change: those four references become quota_row."..." (standard PL/pgSQL record access).
-- Nothing else in the function changes; the body is otherwise identical to
-- Scripts/ApplyMealSwapQuotaTrigger.sql.
--
-- Scope: replaces the body of the existing enforce_meal_swap() function only. It keeps the function's
-- OID, owner and EXECUTE privileges, so the existing trigger meal_changes_enforce_swap and the
-- smartnutrition_api grant stay as they are. No table, row, policy, trigger, grant or other
-- function is created, changed or dropped. One transaction: any failed check rolls back.
--
-- Target: isolated project oyfkgluxjnflnppkijyb only, through the guarded runner, after
-- explicit owner approval. Never the shared/production project.
--
-- Rollback: re-run the function block of the previous Scripts/ApplyMealSwapQuotaTrigger.sql
-- (that restores the defect), or simply leave this corrected version in place.

BEGIN;

-- Precondition: replace an existing function that the existing trigger uses; never create one.
DO $fix_pre$
BEGIN
    IF to_regprocedure('public.enforce_meal_swap()') IS NULL THEN
        RAISE EXCEPTION 'enforce_meal_swap() does not exist; apply Scripts/ApplyMealSwapQuotaTrigger.sql instead';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'meal_changes_enforce_swap'
          AND tgrelid = 'public."MealChanges"'::regclass
          AND tgfoid = 'public.enforce_meal_swap()'::regprocedure
          AND NOT tgisinternal) THEN
        RAISE EXCEPTION 'trigger meal_changes_enforce_swap is missing or does not use enforce_meal_swap()';
    END IF;
END
$fix_pre$;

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

-- Postcondition: the stored body is the corrected one and the trigger still uses it.
DO $fix_post$
DECLARE
    body text;
BEGIN
    SELECT prosrc INTO body FROM pg_proc WHERE oid = 'public.enforce_meal_swap()'::regprocedure;
    IF position('(quota_row).' IN body) > 0 THEN
        RAISE EXCEPTION 'enforce_meal_swap() still contains (quota_row). references';
    END IF;
    IF position('quota_row."TimeZone"' IN body) = 0
       OR position('quota_row."SwapDate"' IN body) = 0
       OR position('quota_row."FreeSwapsUsed"' IN body) = 0 THEN
        RAISE EXCEPTION 'enforce_meal_swap() is missing the corrected record-field references';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM pg_trigger
        WHERE tgname = 'meal_changes_enforce_swap'
          AND tgfoid = 'public.enforce_meal_swap()'::regprocedure
          AND NOT tgisinternal) THEN
        RAISE EXCEPTION 'trigger meal_changes_enforce_swap no longer uses enforce_meal_swap()';
    END IF;
END
$fix_post$;

COMMIT;
