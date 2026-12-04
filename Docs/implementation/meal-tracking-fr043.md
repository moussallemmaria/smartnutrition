# FR-043 — Tracking (meal completion)

**SRS (detailed table):** The user shall be able to mark scheduled meals as completed. The system shall provide a completion control for each scheduled meal and shall record completion status and associated nutritional information.  
**Acceptance criteria:** A completed meal is marked as completed and contributes to the user's nutrition tracking.  
**Status:** Complete and verified.  
**Related:** FR-014 selection/confirm writes a Plan `FoodLog` but is **not** completion. FR-044 water tracking is separate.

## User flow

1. Open the meal plan daily schedule.
2. Select and **Confirm** a home meal option (FR-014) — stores the choice and Plan FoodLog; slot stays `Planned`.
3. After eating, tap **Mark as completed** (FR-043).
4. Slot shows **Completed**; day summary “Completed … kcal counted in tracking” updates.
5. Progress analytics / weekly nutrition include that meal’s macros once.
6. **Undo completion** returns the slot to `Planned` (Plan FoodLog may remain; it no longer counts as consumed).

## Selection vs completion

| Action | API | Slot status | Nutrition tracking |
|---|---|---|---|
| Confirm choice | `PUT …/selection` | stays / resets to `Planned` | Plan FoodLog stored but **not** counted until Completed |
| Mark completed | `PUT …/status` `{ status: "Completed" }` | `Completed` | Same Plan FoodLog now counted |
| Undo | `PUT …/status` `{ status: "Planned" }` | `Planned` | Plan FoodLog excluded again |
| Skip | `PUT …/status` `{ status: "Skipped" }` | `Skipped` | Plan FoodLog removed |

## API

| Method | Path | Body |
|---|---|---|
| PUT | `/api/account/meal-plans/slots/{slotId}/status` | `{ "status": "Completed" \| "Planned" \| "Skipped" }` |

- JWT ownership of the plan/slot only.
- Completing requires Home mode + `SelectedMealID` + catalog serving quantity &gt; 0.
- Restaurant completion is refused (no stored dish nutrition).
- Idempotent when status is already the requested value.
- Response: `{ slot, swapStatus }` (same shape as selection).

## Persistence

- Reuses `MealSlots.Status` (`Planned` / `Completed` / `Skipped`) — **no migration**.
- Reuses the FR-014 Plan `FoodLog` (`Source=Plan`, `UX_FoodLogs_PlanMealSlot`). Completing never inserts a second log.
- Changing selection, new options, or preparation mode resets status to `Planned` (and clears the Plan log when selection is cleared).

## Nutrition source when completed

Catalog meal macros (`Meals.Calories` / protein / carbs / fat) and ingredient sum grams — the same values upserted by FR-014. No invented nutrition.

`ConsumedFoodLogFilter` (used by Progress Analytics and Weekly Nutrition Report):

- `Manual` / `AI` FoodLogs → always count.
- `Plan` FoodLogs → count only when linked `MealSlot.Status == Completed`.

Plan “Chosen so far” remains selection-based preview; “Completed … counted in tracking” is completion-based.

## Duplicate / double-count prevention

- One Plan FoodLog per slot (unique index + upsert).
- Per-user `SelectGates` semaphore serializes status writes with selection.
- Unique-index race on Plan log reuses the existing row.
- Analytics never sum MealSlot option macros *and* FoodLogs for the same meal.

## Ownership / validation / concurrency

- Slot must belong to the caller’s plan.
- Invalid status / missing selection / restaurant / missing quantity → 400.
- Foreign / missing slot → 404.
- Concurrent Completes stay single-log + `Completed`.

## Tests

- `MealPlanServiceTests` completion, undo, skip, selection clears completion, concurrency, consumed filter.
- `ProgressAnalyticsServiceTests` Plan log excluded until Completed.
- `mealTrackingUi.test.js` controls + day totals + wiring.

## Limitations

- Restaurant-mode slots cannot be marked completed until dish nutrition is persisted (out of scope).
- Skip is supported on the API for adherence; the plan UI exposes Complete + Undo only.
- No schema migration; `TargetMigration` unchanged.
- Production SQL: **not required**.
