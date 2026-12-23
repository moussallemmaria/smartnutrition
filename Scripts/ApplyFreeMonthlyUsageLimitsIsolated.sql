-- FR-023 / FR-024: Free monthly caps on the isolated project, the same change as EF migration
-- 20261201170000_SetFreeMonthlyAiAndFoodPhotoLimits (Up) and Scripts/ApplyFreeMonthlyUsageLimits.sql,
-- with a transaction and pre/postcondition checks. Free AiAssistant = 5 per month; Free FoodPhotoAnalysis = 3 per month.
--
-- STATUS: PREPARED, NOT EXECUTED. Run only after separate owner approval.
--
-- Deployment: isolated project oyfkgluxjnflnppkijyb only, never the shared or production project. Run once as the
-- database owner with psql -X -v ON_ERROR_STOP=1 through the guarded runner. One transaction: everything or nothing.
-- Re-running after success changes nothing and passes its checks again. Like the FR-082 path, the EF history stays at
-- the pinned 20261114105432_AddMealCatalogSeed: no __EFMigrationsHistory row is written.
-- Changes exactly two rows of public."PlanEntitlements"; every other entitlement, table, policy and grant is untouched.

BEGIN;
SET LOCAL lock_timeout = '10s';

LOCK TABLE public."PlanEntitlements" IN SHARE ROW EXCLUSIVE MODE;

CREATE TEMP TABLE fr023_entitlements_before ON COMMIT DROP AS
SELECT "EntitlementID", "SubscriptionPlanID", "FeatureCode", "AccessMode", "UsageLimit"
FROM public."PlanEntitlements";

DO $pre$
BEGIN
    IF (SELECT count(*) FROM public."PlanEntitlements"
        WHERE "SubscriptionPlanID" = 'f0000001-0000-4000-8000-000000000000'
          AND "AccessMode" = 'Limited'
          AND (("EntitlementID" = 'f0000001-0000-4000-8000-000000000006' AND "FeatureCode" = 'AiAssistant'
                AND ("UsageLimit" IS NULL OR "UsageLimit" = 5))
            OR ("EntitlementID" = 'f0000001-0000-4000-8000-000000000007' AND "FeatureCode" = 'FoodPhotoAnalysis'
                AND ("UsageLimit" IS NULL OR "UsageLimit" = 3)))) <> 2 THEN
        RAISE EXCEPTION 'fr023 limits apply: the two Free Limited seed rows are not in the expected state; nothing changed';
    END IF;
END
$pre$;

UPDATE public."PlanEntitlements" SET "UsageLimit" = 5
WHERE "EntitlementID" = 'f0000001-0000-4000-8000-000000000006'
  AND "SubscriptionPlanID" = 'f0000001-0000-4000-8000-000000000000'
  AND "FeatureCode" = 'AiAssistant';

UPDATE public."PlanEntitlements" SET "UsageLimit" = 3
WHERE "EntitlementID" = 'f0000001-0000-4000-8000-000000000007'
  AND "SubscriptionPlanID" = 'f0000001-0000-4000-8000-000000000000'
  AND "FeatureCode" = 'FoodPhotoAnalysis';

DO $post$
DECLARE
    other_changes bigint;
BEGIN
    IF (SELECT "UsageLimit" FROM public."PlanEntitlements" WHERE "EntitlementID" = 'f0000001-0000-4000-8000-000000000006') IS DISTINCT FROM 5
       OR (SELECT "UsageLimit" FROM public."PlanEntitlements" WHERE "EntitlementID" = 'f0000001-0000-4000-8000-000000000007') IS DISTINCT FROM 3 THEN
        RAISE EXCEPTION 'fr023 limits apply: Free limits not 5 and 3 after update';
    END IF;

    SELECT count(*) INTO other_changes
    FROM fr023_entitlements_before b
    FULL JOIN public."PlanEntitlements" a ON a."EntitlementID" = b."EntitlementID"
    WHERE (a."EntitlementID" IS NULL OR b."EntitlementID" IS NULL
           OR a."SubscriptionPlanID" IS DISTINCT FROM b."SubscriptionPlanID"
           OR a."FeatureCode" IS DISTINCT FROM b."FeatureCode"
           OR a."AccessMode" IS DISTINCT FROM b."AccessMode"
           OR a."UsageLimit" IS DISTINCT FROM b."UsageLimit")
      AND COALESCE(a."EntitlementID", b."EntitlementID") NOT IN
          ('f0000001-0000-4000-8000-000000000006', 'f0000001-0000-4000-8000-000000000007');
    IF other_changes <> 0 THEN
        RAISE EXCEPTION 'fr023 limits apply: % other entitlement rows changed', other_changes;
    END IF;

    IF EXISTS (SELECT 1 FROM public."PlanEntitlements"
               WHERE "SubscriptionPlanID" = 'f0000002-0000-4000-8000-000000000000'
                 AND "FeatureCode" IN ('AiAssistant', 'FoodPhotoAnalysis')
                 AND ("AccessMode" <> 'Included' OR "UsageLimit" IS NOT NULL)) THEN
        RAISE EXCEPTION 'fr023 limits apply: a Premium AiAssistant / FoodPhotoAnalysis row is not Included and unlimited';
    END IF;
END
$post$;

COMMIT;
