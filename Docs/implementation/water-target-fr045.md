# FR-045 — Personalized Water Target

**SRS (detailed table):** The user shall receive a water target based on their personal information and activity. The system shall calculate a recommended water target using relevant user profile and activity information and shall incorporate it into the user's schedule.  
**Acceptance criteria:** A personalized water target is displayed and included in the daily schedule.  
**Priority:** Must  
**Status:** Complete and verified.  
**Related:** FR-044 consumes this target for scheduled glasses and progress. FR-046 Reminders are **not** in scope.

## Authoritative interpretation

FR-045 owns **calculation, persistence, display, and schedule incorporation** of the daily water target. It does not add reminders, medical questionnaires, or free-form logging outside FR-044 glasses.

## Inputs used

| Input | Source | Required |
|---|---|---|
| Body weight (kg) | `UserProfiles.WeightKg` | Yes (validated adult range) |
| Activity level | `UserProfiles.ActivityLevel` | Yes (supported enum) |

Supporting validation (same as FR-005): adult age, gender, height, goal must be present for `NutritionCalculator.Calculate` to succeed. Age/gender/height/goal do **not** change the water millilitre formula; they gate whether a personalized estimate may be produced.

Not used (unavailable or unsuitable for automatic hydration volume): climate, illness, pregnancy, workout type, free-form medical restrictions beyond existing plan blockers.

## Exact formula

1. Reject invalid / incomplete profile via existing FR-005 validation (no invented defaults presented as personalized).
2. `baselineMl = round(weightKg × 35)` (`MidpointRounding.AwayFromZero`).
3. `extraMl = WaterActivityExtraMl[activityLevel]`:
   - Sedentary `0`
   - LightlyActive `250`
   - ModeratelyActive `500`
   - VeryActive `750`
   - ExtraActive `1000`
4. `WaterTargetMl = clamp(baselineMl + extraMl, 1500, 5000)`.

Units: millilitres per day. Disclaimer: estimates for general wellness planning, **not medical advice**.

Centralized in `NutritionCalculator.EstimateWaterMl` / `Calculate` → `NutritionCalculationResult.WaterTargetMl`.

## Persistence

1. Each successful assessment write stores `NutritionAssessments.WaterTargetMl` (immutable history row).
2. FR-045 sync (`WaterTargetScheduleSync.ApplyToActiveScheduleAsync`) sets `PlanDays.WaterTargetMl` for **today and future** days on Active plans ending on/after today.
   - **FR-082 (2026-12-22):** unchanged when there was no goal change. If a goal change is newer than the plan's assessment, the same recalculation first expires that plan (`Expired`), so the sync skips it; the replacement plan gets the new target when it is generated.
3. **Past** plan days keep their previous snapshot so historical progress denominators stay stable.

## Recalculation triggers

- `POST /api/account/nutrition-assessments` (`CalculateAndPersistAsync`) after profile is complete.
- Home readiness marks assessment outdated when profile inputs drift; the user recalculates (existing FR-005 UX). Unrelated profile fields alone do not rewrite water until a recalculation runs; recalculation with unchanged weight/activity yields the same target and does not wipe completed glasses.

## Schedule incorporation (FR-044)

- Day progress `TargetMl` = `ResolveTargetMl(PlanDay.WaterTargetMl, assessment.WaterTargetMl)` (fallback 2000 only when both missing).
- Occasion count: `clamp(ceil(target / 250), 1, 12)`.
- Portion amounts: even split of the day target (`base + 1` on the earliest glasses for the remainder) so **sum == target** (including non-divisible targets such as 2775).
- After some glasses are Completed, Planned glasses split only `target − consumed` so finishing the day can still reach the target.
- On recalculation, `ReconcileDayOccasionsAsync` adds/removes **Planned** glasses only (and drops Planned when logged volume already meets the target); **Completed** intakes and linked `WaterLogs` are never deleted or amount-rewritten.
- Schedule “today” uses the **profile timezone** via `UserLocalCalendar` (aligned with meal-plan days), not UTC.

## API contract

No new endpoints. Source of truth remains:

| Surface | Water target |
|---|---|
| Assessment create/latest | `waterTargetMl` |
| Meal plan current | `targets.waterTargetMl`, each day `waterTargetMl`, `water.targetMl` |
| Sync bootstrap | nutrition `waterTargetMl` |

Ownership: JWT subject only; user-scoped DB session.

## Frontend

Plan “Water today” shows `Personalized daily target · {n} ml` from API-resolved `resolveDayWaterTargetMl` (progress → day snapshot → plan targets). Progress % and glasses use the same target. No frontend-only formula.

## Tests

- `NutritionCalculatorTests` — weight, activity, clamps, determinism
- `WaterOccasionScheduleTests` — non-divisible sum
- `WaterTargetScheduleSyncTests` — reconcile / historical day protection
- `MealPlanServiceTests` — recalc updates schedule, preserves logs, no duplicates; FR-044 complete/undo still covered
- `waterTrackingUi.test.js` — personalized label + resolution

## Known limitations

- Not a clinical hydration prescription; medical conditions are not individually volume-adjusted.
- Plan-level `targets.waterTargetMl` still reflects the assessment linked at plan generation; day `water.targetMl` / `waterTargetMl` reflect the synced personalized snapshot after recalculation.
- No schema migration; `TargetMigration` unchanged. Production DB changes: **not required / not applied**.
