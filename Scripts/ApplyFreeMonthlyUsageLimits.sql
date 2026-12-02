-- FR-023 / FR-024. Free monthly usage caps on PlanEntitlements.
-- AiAssistant = 5 questions/calendar month; FoodPhotoAnalysis = 3 analyses/calendar month.
-- Premium rows stay Included with NULL UsageLimit (unlimited).
--
-- DO NOT run against the shared Supabase project without explicit approval.
-- Idempotent: safe to re-run; only updates the Free plan seed entitlement rows.

UPDATE public."PlanEntitlements"
SET "UsageLimit" = 5
WHERE "EntitlementID" = 'f0000001-0000-4000-8000-000000000006'
  AND "FeatureCode" = 'AiAssistant'
  AND "SubscriptionPlanID" = 'f0000001-0000-4000-8000-000000000000';

UPDATE public."PlanEntitlements"
SET "UsageLimit" = 3
WHERE "EntitlementID" = 'f0000001-0000-4000-8000-000000000007'
  AND "FeatureCode" = 'FoodPhotoAnalysis'
  AND "SubscriptionPlanID" = 'f0000001-0000-4000-8000-000000000000';
