# FR-029 Progress Analytics

**SRS mapping:** Free users receive **basic progress information**; Premium users receive **detailed progress analytics** using supported nutrition, activity, adherence, and goal-progress data. Entitlement: `PlanEntitlements.ProgressAnalytics` → Free `Basic` / Premium `Detailed` via `PlanAccess` (Development Premium allowlist unchanged).

## Acceptance criteria

| Criterion | Implementation |
|---|---|
| Free user can view basic progress information | `GET /api/account/progress-analytics` returns `basic` with weight snapshot, assessment targets when present, tracking counts, and window meal-adherence counts; `detailed` is null |
| Premium user can view additional supported detailed analytics | Same endpoint returns `detailed` with weight history, measurements, nutrition/water/activity aggregates, adherence by day, and goal-progress interpretation when data exists |

## Data sources (real rows only)

- `ProgressRecords` / `ProgressMeasurements`
- `NutritionAssessments` (targets, BMI)
- `FoodLogs` (calories / macros when recorded)
- `WaterLogs`
- `ActivityLogs`
- `MealSlots` + `PlanDays` status (`Completed` / `Skipped` / `Planned`) for adherence
- `UserProfiles.Goal`, `WeightKg`, `TimeZone`

Missing values are explained in notes. Nothing is invented.

## Formulas

- **Window:** last N local days ending today in the profile time zone (default N=7, max 90).
- **Weight change:** latest progress weight − earliest progress weight when at least two weighted progress rows exist.
- **Meal completion rate:** `100 * Completed / (Completed + Skipped + Planned)` for slots on plan days in the window with `PlanDate <= today`.
- **Nutrition / water averages:** totals of recorded values ÷ days-with-logs in the window (null when no recorded values).
- **Goal interpretation:** qualitative note from signed weight change vs profile goal (`LoseWeight`, `GainWeight`, `MaintainWeight`, `ImproveBodyComposition`). Requires two progress weights.

## Endpoints

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/account/progress-analytics/access` | Basic / Detailed access |
| GET | `/api/account/progress-analytics?days=7` | Analytics payload |

JWT subject only. Uses `apiCache` on the client; invalidated with other account data.

## Frontend

- Screen: `/progress`
- Entries: Home and Profile
- Free: snapshot + upgrade prompt
- Premium: history bars, nutrition/water/activity, adherence by day, goal insight
- Empty / loading / error / retry states; Arabic note RTL when present

## Database

No migration. Existing tracking/progress tables are sufficient.

## Limitations

- FR-044–FR-049 logging UIs are separate; this feature only analyzes recorded data.
- Body photos / AI assessment imagery are not rendered here (FR-081 remains separate).
- Charts are compact bar lists, not a charting library.
- Food/water day bucketing uses the profile time zone after a padded UTC query.
