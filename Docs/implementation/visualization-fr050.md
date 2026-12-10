# FR-050 — Visualization

**SRS mapping (project numbering used by `fr-status-fr001-fr082.md`):**  
**Requirement ID:** FR-050  
**Title:** Visualization  
**Primary user:** Regular User  
**Priority:** Should  

**User-level:** The user shall be able to view their progress over time.  
**System-level:** The system shall provide visual progress representations such as charts or historical views for supported progress measurements.  
**Acceptance criteria:** The user can view historical progress for available tracked measurements.

> Note: The Word SRS copy in `Docs/requirements/` currently numbers Visualization as **FR-051**. This project matrix uses **FR-050 = Visualization** (after FR-049 Progress Tracking). Docs follow the project matrix.

**Status:** **Complete and verified (CV).** Automated tests pass; device chart pass completed 2026-12-10.
**Related:** Builds on FR-049 Progress Tracking / FR-029 Progress Analytics. Does not replace FR-049 list sections.

## Chart approach and Expo Go compatibility

- **No new chart package** (no `react-native-chart-kit`, Victory, Gifted Charts, or Skia).
- Visualizations are **React Native `View` / `Pressable` charts** in `src/components/ProgressCharts.js`.
- Works in **Expo Go** on the current Expo SDK without a custom development build.
- Presentation transforms live in `src/lib/progressVisualization.js` (pure helpers; unit-tested).
- Responsive label density is applied per chart point count (all points kept; labels thinned for 30/90-day windows).

## Visualizations implemented

| Chart | Data source | Notes |
|---|---|---|
| Weight trend | `tracking.weightHistory` filtered to window | Progress records only — never profile weight as a fabricated series |
| Body measurements | `tracking.measurements` | One chart per measurement name / own scale |
| Daily steps | `tracking.activity.recentSteps` | Phone steps only |
| Workouts by day | `tracking.activity.recentWorkouts` | Counts per day; multi same-day preserved |
| Meal adherence | `tracking.mealAdherenceByDay` | Stacked completed / skipped / planned |
| Daily calories | `tracking.nutritionByDay` | Countable FoodLogs only |
| Daily protein / carbs / fat | `tracking.nutritionByDay` | Separate charts; null macros omitted |
| Water intake | `tracking.waterByDay` | Completed ml + that day’s target tick |

Empty and single-record states are honest (no invented trend).

## Chronological date axis

Every dated chart (weight, measurements, steps, workouts, meal adherence, calories, protein, carbohydrates, fat, water) is drawn on one shared axis with **one slot per calendar day** of the selected window.

- `buildDateAxis(windowStart, windowEnd, recordedDates)` lists every day from `windowStart` to `windowEnd` (the server's window in the profile time zone, e.g. Asia/Beirut). Day arithmetic is done in UTC on `yyyy-mm-dd` strings, so the device time zone cannot shift a day. A record dated outside the window widens the axis instead of being dropped.
- `alignToDateAxis(points, axis)` places each recorded point in its own date's slot. Days without a record keep their slot with `point: null`; no zero record is created.
- `withDateAxis(state, …)` adds `slots`, `axisStart` and `axisEnd` to every non-empty chart state. `points` (recorded values only) and the empty/single/series rules are unchanged.
- Bars (`DaySlots` in `ProgressCharts.js`) render one equal-width column per slot. Empty days are blank, non-pressable columns. Multi-part bars (adherence completed/skipped/planned, water intake + target tick) share the same slot.
- Weight points use `linePositions(points, { axis })`: X is the center of the point's day slot (`slotCenterPercent`), the same center as bars and tick labels.
- Tapping a bar or point shows that slot's recorded date and value.

Before this change each chart kept only recorded dates and placed them by array index, so records on Dec 4 and Dec 10 were drawn side by side.

## Responsiveness and layout guards

- Chart cards use clipped bounds so bars/labels/legends stay inside parent cards.
- Day columns share the width equally; column padding and bar corner radius shrink for 30- and 90-day windows.
- Date labels are reduced by deterministic frequency (`7-day`: daily, `30-day`: every 5 days, `90-day`: every 15 days, first/last always shown, pinned to the left/right edges; a label less than one step before the last is hidden so they do not overlap).
- Data points are **not aggregated or removed** when labels are thinned.
- Selected-day detail text wraps safely inside cards.

## Backend

- Existing `GET /api/account/progress-analytics?days=` reused.
- Added `tracking.nutritionByDay` (`ProgressNutritionDay`) for daily calorie/macro charts.
- Grouping uses profile local timezone (same FR-049 rules).
- No migration. `TargetMigration` unchanged.

## Entitlement

- No separate Visualization feature flag.
- Charts use the same Progress Analytics entitlement as FR-049 `tracking` (available to Free Basic and Premium).
- Premium `detailed` / goal interpretation unchanged.

## Date / timezone

- Charts respect selected **7 / 30 / 90** window (`windowStart` / `windowEnd`).
- Weight/measurement chart points filtered to the window on the client.
- Water targets are per historical day (not today’s target applied retroactively).

## Automated tests

- Frontend: `src/lib/progressVisualization.test.js` (+ progress screen wiring assertions), including the date axis: every day of the window, month/leap-day/DST boundaries, independence from the device time zone, records separated by missing days (Dec 4 / Dec 10), 7/30/90-day windows, multi-series charts on one axis, and tap selection.
- Backend: `ProgressAnalyticsServiceTests` includes `FR050_nutrition_by_day_…`
- Full suites run at implementation time (see status matrix)

## Known limitations

- Charts are lightweight View-based visuals, not a third-party charting library.
- Body assessment photos are not charted (privacy; FR-049 metadata/lists remain).
- On a 90-day window each day column is only a few pixels wide on a phone; values are exact, but individual bars are narrow.
- If several weights or measurements share one date, all are kept on the weight line; a measurement bar shows the last record of that day.

## Device verification

Completed 2026-12-10 on a phone with Expo Go (Development stack, shared Auth) using the checklist below. The chronological date axis was added afterwards the same day; repeat items 5–11 to re-check spacing on the device.

## Manual iPhone / Expo Go checklist

1. Open Progress Analytics.
2. Confirm the **Visualizations** section appears under Snapshot.
3. Weight: empty / single / multi-point behavior matches recorded progress weights only.
4. Body measurements: empty or per-name charts.
5. Steps chart shows phone steps only.
6. Workouts chart is separate from steps.
7. Meal adherence stacked days look correct.
8. Calorie and macro charts match countable intake.
9. Water bars vs daily target ticks (including historical targets).
10. Switch 7 → 30 → 90; charts refresh with the window.
11. Tap bars/points to inspect values.
12. Navigate away and return.
13. Refresh.
14. Empty categories show honest empty copy (no invented zeros).
15. Confirm readable layout on iPhone without horizontal clipping.
16. Records separated by days without data sit at their own dates; the days between stay blank.
