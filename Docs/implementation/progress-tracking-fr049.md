# FR-049 — Progress Tracking

**SRS mapping (project numbering used by `fr-status-fr001-fr082.md`):**  
**Requirement ID:** FR-049  
**Title:** Progress Tracking  
**Primary user:** Regular User  
**Priority:** Must  

**User-level:** The user shall be able to monitor progress toward their nutrition and fitness goals.  
**System-level:** The system shall track applicable information including weight, body measurements, body photographs, AI assessment information, steps, workouts, meal adherence, calorie/macronutrient intake, and water intake.  
**Acceptance criteria:** The user can view their recorded progress information over time.

> Note: The Word SRS copy checked into `Docs/requirements/` currently labels this content as **FR-050** and labels Workout Tracking as FR-049. This project’s status matrix and prior FR-047/048 work use **FR-048 = workouts** and **FR-049 = progress tracking**. Implementation and docs follow the project matrix numbering while quoting the Progress Tracking requirement text above.

**Status:** CV (client-verified on physical iPhone via Expo Go, 2026-12-04).  
**Acceptance criterion:** Met — the user can view recorded progress information over time across weight, assessments, activity, workouts, meal adherence, nutrition intake, and water, including empty states when no records exist.  
**Related:** Extends FR-029 Progress Analytics. Reuses FR-043–FR-048, FR-006/007/008 body assessments, nutrition assessments. FR-050 Visualization remains separate (no charting library).

## Existing implementation reused

| Source | Use |
|---|---|
| `ProgressAnalyticsService` / `GET /api/account/progress-analytics` | Central aggregation |
| `ProgressRecords` / `ProgressMeasurements` | Weight + body measurements (read-only; no second history store) |
| `NutritionAssessments` | Targets + assessment history |
| `BodyAssessments` + `MediaFiles` + retention helpers | Assessment history metadata (no public photo URLs) |
| `ActivityLogs` | FR-047 `Steps` vs FR-048 workouts |
| `MealSlots` / `PlanDays` | Meal adherence + water targets |
| `FoodLogs` + `ConsumedFoodLogFilter` | Countable nutrition intake |
| `WaterLogs` | Completed water only |
| `/progress` screen, Home/Profile entry points | UX shell |

## Backend architecture

- JWT subject scoped via existing controller.
- Window: last N local calendar days ending today in profile timezone (`Asia/Beirut` in tests; profile `TimeZone` or UTC fallback). Supported N: **7 / 30 / 90** (clamp 1–90).
- New response field **`tracking`** (`ProgressTrackingHistory`) for **Free Basic and Premium Detailed**.
- Premium still receives **`detailed`** (same aggregates + goal-progress interpretation). Free keeps `detailed = null` (FR-029 entitlement unchanged).
- Food/water day buckets use local timezone after padded UTC query (fixes prior UTC-only day counting).
- Step totals count only `ActivityType = Steps`. Workouts never inflate step totals.
- Water `IsEmpty` distinguishes “no logs” from recorded zeros; `WaterByDay` pairs consumed ml with `PlanDay.WaterTargetMl` when present.
- Body assessment points expose status, simulated flag, photo count — **not** signed storage URLs (open `/assessment` / `/comparison` for secured access).

## Frontend architecture

- Screen: `src/app/progress/index.js`
- Helpers: `src/lib/progressUi.js` (`PROGRESS_WINDOW_OPTIONS`, `pickTracking`, etc.)
- API: `src/api/progress.js` (`?days=` already supported)
- Sections: overview + range chips → snapshot → weight/measurements → body assessments → nutrition assessments → activity/workouts → meal adherence → nutrition intake → water → Premium goal insight
- Loading / error / empty / refresh; pastel cards; Expo Go compatible

## Aggregation rules

- Planned meals ≠ completed; restaurant/plan food logs follow `ConsumedFoodLogFilter` (plan logs only when slot `Completed`).
- Unconfirmed food-photo analyses are not FoodLogs until confirm — not counted.
- Missing macros → null totals / `HasIncompleteNutritionData`; never invent values.
- Unavailable categories → empty lists / notes / `water.isEmpty`, not fake zeros presented as success.

## Database

**No migration.** `TargetMigration` unchanged: `20261114105432_AddMealCatalogSeed`.  
No production SQL. Progress weight **write** UI remains out of scope; recorded `ProgressRecords` / profile weight are displayed when present.

## Automated tests

Separate from device verification. Previously run suites:

- Backend: `ProgressAnalyticsServiceTests` (FR-029 + FR-049 cases: Free tracking, steps≠workouts, water-by-day, user isolation, 30-day window) — full suite **693/693** at implementation time
- Frontend: `src/lib/progressUi.test.js` — full suite **280/280** at implementation time

Automated results do **not** by themselves mark FR-049 as CV.

## Manual verification — iPhone / Expo Go (2026-12-04)

Physical device: iPhone via Expo Go. Actual results:

1. Progress Analytics opened successfully.
2. Weight snapshot displayed the latest profile weight (**50 kg**).
3. No historical progress weights or body measurements were correctly shown as empty because none were recorded.
4. Body assessment history displayed existing November records, including status and metadata.
5. Assessment photos remained private and were not exposed in Progress.
6. Activity displayed **636** phone steps separately from **three** manually recorded workouts.
7. Meal adherence displayed completed, skipped and planned meals correctly.
8. Nutrition intake displayed **355 kcal** and the recorded macros.
9. Water intake displayed **500 ml** against the current **2000 ml** target.
10. Historical water targets of **1750 ml** remained associated with earlier days.
11. **7-day**, **30-day** and **90-day** ranges all worked.
12. Navigation away and back preserved the selected range and records.
13. Refresh completed successfully without errors or duplicate records.

## Known limitations

- No dedicated progress-weight entry screen (reuse existing profile / progress records only).
- Body photos not embedded on Progress (privacy); metadata + deep links only — confirmed on device.
- FR-050 charts are implemented separately (`visualization-fr050.md`).
- Android physical-device pass not recorded in this session.