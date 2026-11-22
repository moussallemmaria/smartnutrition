# FR-030 Weekly Nutrition Report

**SRS mapping:** The Premium user shall be able to receive a weekly nutrition report. The system generates a weekly nutrition report for Premium users containing supported information about nutrition intake, meal adherence, water intake, activity, and progress during the reporting period.

**Acceptance criterion:** A Premium user can access a weekly nutrition report containing the supported information for the completed week.

**Entitlement:** `PlanEntitlements.WeeklyNutritionReport` → Free `Unavailable` / Premium `Included` via `PlanAccess` (Development Premium allowlist unchanged).

**Business rule:** BR-028 Weekly Nutrition Report (Premium feature under tiered planning and insights).

## Acceptance criteria

| Criterion | Implementation |
|---|---|
| Premium user can access a weekly nutrition report for the completed week | `GET /api/account/weekly-nutrition-reports/latest` returns nutrition, meal adherence, water, activity, progress, and daily breakdown for the completed Mon–Sun week |
| Free users cannot access the report | Same endpoint returns HTTP 402; access mode `Unavailable`; UI shows Premium upgrade prompt |
| Report uses supported recorded data only | Aggregates real `FoodLogs`, `WaterLogs`, `ActivityLogs`, `MealSlots`, `ProgressRecords`, and latest `NutritionAssessment` targets; never invents values |

## Week and timezone rules

- Profile `TimeZone` determines local “today”.
- Week is **Monday–Sunday** (ISO).
- **Completed week** = the most recent Mon–Sun whose Sunday is **strictly before** local today.
- Optional `weekStart` query must be a Monday whose week ended before today.
- Food/water timestamps are converted to the profile zone after a padded UTC query; activity and plan dates use `DateOnly` columns already in local calendar terms.

## Formulas

- **Nutrition totals:** sum of recorded calorie/macro fields only (null fields excluded; null total when none present).
- **Nutrition averages:** total of recorded values ÷ **days with food logs** (missing days are not zero-filled).
- **Water average:** total ml ÷ days with water logs.
- **Meal completion rate:** `100 * Completed / (Completed + Skipped + Planned)` for slots whose plan date falls in the week.
- **Weight change:** last progress weight in the week − first progress weight in the week when ≥2 weighted progress rows exist in that week.
- **Estimated nutrition:** food log calories/macros are estimated when present; notes state they are not laboratory measurements.

## Persistence

Uses existing `WeeklyNutritionReports` (`ReportID`, `UserID`, `WeekStartDate`, `WeekEndDate`, `Summary`, `CreatedAt`) with unique `(UserID, WeekStartDate)`. Generating the latest report **upserts** one summary row; repeated requests do not create duplicates. No new migration.

## Endpoints

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/account/weekly-nutrition-reports/access` | Unavailable / Included |
| GET | `/api/account/weekly-nutrition-reports/latest?weekStart=` | Generate/return completed-week report |
| GET | `/api/account/weekly-nutrition-reports` | History of persisted summaries (Premium) |

JWT subject only. Client `apiCache` keys are token-scoped and invalidated with other account data (`weekly-report-*`).

## Frontend

- Screen: `/weekly-report`
- Entries: Home and Profile
- Premium: completed-week sections + daily breakdown + notes
- Free: Premium-only prompt → Profile plan
- Loading / empty / error / retry; Arabic note RTL when present

## Integration

- Reuses the same tracking sources as FR-029 Progress Analytics.
- FR-044–FR-049 logging UIs remain separate; when those writes exist, `invalidateUserData()` already drops weekly-report cache keys.

## Database

No migration. Existing `WeeklyNutritionReports` table is sufficient.

## Limitations

- Logging screens FR-044–FR-049 may still be incomplete; empty weeks are valid when no rows exist.
- Physical-device (iPhone) verification is still required after this implementation.
- Shared Supabase production was not modified.
