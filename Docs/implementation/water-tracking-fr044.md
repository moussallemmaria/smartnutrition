# FR-044 — Water Tracking

**SRS (detailed table):** The user shall be able to track their daily water consumption. The system shall provide a daily water target and allow the user to mark scheduled water intake as completed.  
**Acceptance criteria:** Water completion is recorded and the user's daily water progress is updated.  
**Status:** Complete and verified.  
**Related:** FR-045 calculates and syncs the personalized target onto plan days; FR-044 reads that target for glasses and progress. FR-046 reminders are **not** implemented here.

## User flow

1. Open the meal plan for a day.
2. See the water target and glass list (“Water today”).
3. Tap **Mark glass completed** on a Planned glass.
4. Consumed ml / remaining / % update; a `WaterLog` is stored.
5. Leave and reopen — status and progress persist.
6. **Undo glass** returns the intake to Planned and removes that WaterLog.

## Product assumptions (SRS-silent)

- Glass size basis: **250 ml**.
- Occasion count: `clamp(ceil(targetMl / 250), 1, 12)`.
- Portion ml: even split of the day target (remainder on earliest glasses). After partial completion / FR-045 recalc, Planned glasses split only the remaining ml.
- Target source: `PlanDay.WaterTargetMl`, else assessment `WaterTargetMl`, else fallback **2000 ml**.
- Completing **does** create a linked `WaterLog` so analytics progress (which sum WaterLogs) updates. Entity comments were updated to match this FR-044 AC.

## Scheduled intake creation

- Seeded when a plan is generated (basic + adaptive).
- Lazy backfill on `GET …/meal-plans/current` for older plans with zero intakes.
- Uniqueness: `(PlanDayID, SortOrder)` — refresh/retry does not duplicate.

## Completion / undo

| Action | Status | WaterLog |
|---|---|---|
| Complete | `Completed` + `CompletedAt` | Insert (or refresh) linked row; `AmountMl` = glass portion |
| Undo | `Planned` + clear `CompletedAt` | Delete linked log; clear `WaterLogID` |
| Repeat complete/undo | Idempotent | No double insert / no second delete |

## Daily progress (ml)

- `TargetMl` — resolved as above (FR-045 value when present).
- `ConsumedMl` — sum of Completed glass amounts (from linked logs).
- `RemainingMl` — `max(0, Target − Consumed)` (over-target → 0 remaining, % capped at 100 in UI).
- Uncompleted glasses do not contribute.

## API

| Method | Path | Body |
|---|---|---|
| GET | `/api/account/meal-plans/current` | Days include `water: { targetMl, consumedMl, remainingMl, completedCount, totalCount, intakes[] }` |
| PUT | `/api/account/meal-plans/days/{planDayId}/water/{scheduledWaterId}/status` | `{ "status": "Completed" \| "Planned" }` |

Ownership: JWT subject must own the plan day. Foreign / missing → 404. Invalid status → 400.

## Concurrency / transactions

- Per-user semaphore (shared with meal selection/status).
- Complete + WaterLog write in one user DB transaction.
- Unique filtered index `UX_ScheduledWaterIntakes_WaterLog`.

## Integration for later FRs

- **FR-045:** Recalculation updates today/future `PlanDay.WaterTargetMl` and reconciles Planned glass counts without deleting Completed intakes or WaterLogs. See `water-target-fr045.md`.
- **FR-046:** Local water reminders are separate; they never create WaterLogs. See `water-reminders-fr046.md`.

## Tests

- `WaterOccasionScheduleTests`
- `MealPlanServiceTests` seed / complete / undo / concurrency / ownership
- `waterTrackingUi.test.js` + wiring

## Limitations

- No free-form “log arbitrary ml” outside scheduled glasses.
- No per-glass custom amount editing in UI.
- No migration; `TargetMigration` unchanged.
- Production SQL: **not required**.
