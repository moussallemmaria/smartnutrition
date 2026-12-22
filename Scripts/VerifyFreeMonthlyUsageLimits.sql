-- FR-023 / FR-024 read-only check: Free and Premium AiAssistant / FoodPhotoAnalysis entitlements and the
-- administrator AI switches (FR-077 Part 10). Changes nothing: one READ ONLY transaction that is rolled back.
--
-- STATUS: PREPARED, NOT EXECUTED. Isolated project oyfkgluxjnflnppkijyb only, never the shared or production
-- project. Run with psql -X -v ON_ERROR_STOP=1, before and after Scripts/ApplyFreeMonthlyUsageLimitsIsolated.sql.
--
-- Expected before (pinned EF history 20261114105432): Free AiAssistant and FoodPhotoAnalysis Limited, UsageLimit NULL.
-- Expected after: Free AiAssistant 5, Free FoodPhotoAnalysis 3; Premium both Included, NULL (unlimited).
-- Switches: no row, or 'true', means on; 'false' means off.

BEGIN TRANSACTION READ ONLY;

SELECT e."EntitlementID", p."Code" AS "PlanCode", e."FeatureCode", e."AccessMode", e."UsageLimit"
FROM public."PlanEntitlements" e
JOIN public."SubscriptionPlans" p ON p."SubscriptionPlanID" = e."SubscriptionPlanID"
WHERE e."FeatureCode" IN ('AiAssistant', 'FoodPhotoAnalysis')
ORDER BY p."Code", e."FeatureCode";

SELECT k.key AS "SettingKey", COALESCE(s."SettingValue", '(no row: on)') AS "SettingValue"
FROM (VALUES ('ai.assistant.enabled'), ('ai.food_photo.enabled')) AS k(key)
LEFT JOIN public."PlatformSettings" s ON s."SettingKey" = k.key
ORDER BY 1;

SELECT count(*) AS "EfHistoryRows", max("MigrationId") AS "LatestMigration"
FROM public."__EFMigrationsHistory";

ROLLBACK;
