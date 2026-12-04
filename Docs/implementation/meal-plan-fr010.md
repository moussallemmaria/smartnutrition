# FR-010 Personal Plan (with FR-011 to FR-017)

Generates a personal meal plan from the user's nutrition assessment and profile. Estimates for general wellness planning, not medical advice.

## Scope

| Requirement | What is implemented |
|---|---|
| FR-010 Personal Plan | `POST /api/account/meal-plans` builds and saves a plan |
| FR-011 Plan Period | 3, 7, or 14 days (default 7). The SRS does not list the supported periods; this is a project assumption |
| FR-012 Daily Schedule | Each day has breakfast, lunch, dinner, snacks (by `PreferredMealsPerDay`), one drink, the water target, and calories/macros per option |
| FR-013 Meal Options | Three options per meal (BR-007). Requesting a different number (BR-008) is not built yet |
| FR-014 Meal Selection | `PUT /api/account/meal-plans/slots/{slotId}/selection` records which of the meal's current options the user picked (Home mode only). Picking, or switching between the options shown, is free and unlimited and is not a meal change. Confirm also upserts one `FoodLogs` row (`Source=Plan`, `MealSlotID`, `MealID`, catalog calories/macros, quantity = sum of `MealIngredients`) so nutrition is linked to the schedule. **Consumed nutrition tracking counts that Plan log only after FR-043 marks the slot Completed** (`ConsumedFoodLogFilter`). Re-confirm updates the same row (no duplicates). Changing selection clears Completed/Skipped back to Planned. Past plan days are refused with the same message as other plan edits. Clearing the selection (new options, restaurant mode, restriction correction) removes that Plan log and resets status to Planned. Restaurant-mode slots refuse this endpoint and never write MealID Plan logs here. Durable uniqueness: filtered unique index `UX_FoodLogs_PlanMealSlot` (`UNIQUE ("MealSlotID") WHERE "Source" = 'Plan' AND "MealSlotID" IS NOT NULL`) via migration `20261202191500_AddPlanFoodLogMealSlotUniqueIndex` / `Scripts/ApplyPlanFoodLogMealSlotUnique.sql` (**do not apply to shared Supabase without approval**; cleanup of duplicate Plan rows runs before the index). `TargetMigration` stays pinned earlier so `migrate-database` does not auto-apply it. Meal completion: see `meal-tracking-fr043.md` |
| FR-015 Meal Swapping | `POST /api/account/meal-plans/slots/{slotId}/new-options` replaces all of that meal's options with new ones chosen under the user's current allergies, preferences, and dislikes, excluding the meals already suggested that day. Any earlier pick is cleared because it is no longer among the options. Fewer than three come back when the catalog has fewer suitable meals; none means 422 and nothing changes |
| FR-016 / BR-009 Free Modification | One "new options" request per calendar day (in the user's time zone) is free, for today's meals. Other days are Premium (FR-022, see `plan-access-fr018-fr022.md`) |
| FR-017 / BR-010 / BR-011 Paid Modification | A further request that day, or a change on another plan day, answers 402 with the subscription requirement unless the plan includes `MultipleMealSwaps` / `MultiDayPlanEditing` (Premium). No in-app purchase flow yet; Premium subscriptions are created by an admin. Each request still changes one meal; multi-day coverage is "any upcoming day," not a bulk multi-day API |

## Endpoints

All routes require JWT. The user id comes from the token only.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/account/meal-plans/settings` | Supported periods, default period, options per meal |
| GET | `/api/account/meal-plans/current` | The active plan covering today, or 404 |
| POST | `/api/account/meal-plans` | Body `{ "days": 7 }`. 201 with the plan, 409 if a plan already covers those dates, 422 with `planBlockers` or `unfilledSlotTypes` |
| PUT | `/api/account/meal-plans/slots/{slotId}/selection` | Body `{ "mealId": "..." }`. Must be one of that slot's current options. Returns `{ slot, swapStatus }` |
| PUT | `/api/account/meal-plans/slots/{slotId}/status` | FR-043. Body `{ "status": "Completed" \| "Planned" \| "Skipped" }`. Returns `{ slot, swapStatus }` |
| POST | `/api/account/meal-plans/slots/{slotId}/new-options` | New options for one meal. Returns `{ slot, swapStatus }`; 402 when a subscription is required; 422 when no other meal fits |

The plan response also carries `swapStatus`: `freeSwapAvailable`, `swapsToday`, `hasUnlimitedSwaps`.

## Change enforcement

A "new options" request deletes the meal's `MealOptions`, inserts the new ones, clears `MealSlots.SelectedMealID`, and inserts one `MealChanges` row, all in one transaction. The row's `PreviousMealID` is the user's pick (or the old first option when nothing was picked) and `NewMealID` is the new first option, which satisfies `CK_MealChanges_Targets`.

- The service counts today's `MealChanges` rows and checks for a current subscription with `MultipleMealSwaps` before writing, so the user gets a clear answer. A per-user lock serializes concurrent free swaps in one process.
- The database trigger `meal_changes_enforce_swap` (in `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`, also extractable as `Scripts/ApplyMealSwapQuotaTrigger.sql`) enforces the same daily free limit on insert through `DailyMealSwapQuotas` with row locks. Its `free_swap_limit` error is mapped to the same 402 answer and the write transaction is rolled back. **Do not apply these scripts to shared Supabase without approval.** Until applied, only the service check + in-process lock apply.

## Rules

Gate (before anything is generated): the FR-009 readiness check must report `canGeneratePlan`. That includes BR-004: no automatic planning while a dietitian review is pending.

Hard filters in `Planning/MealPlanGenerator.cs` (a meal that fails one is never offered):

- BR-002: no ingredient linked to a recorded allergen. Meals without ingredient data are excluded because they cannot be shown to be allergen-free.
- BR-003: the meal is listed in `MealDietaryPreferences` for every recorded preference, and neither its name nor an ingredient matches a recorded dislike (whole words, simple plurals, and known aliases such as tomato/tomatoes or olive/olives). Dislikes come from `UserFoodDislikes` **and** from explicit dislike lists in `UserProfiles.PlanningPreferences` (profile notes), expanded onto matching catalog `Foods` names via `FoodDislikeResolver`. Unrelated vegetables are not excluded.

Ranking (soft): closeness to the slot's share of the daily calorie target, protein, preferred cuisines (`MealCuisines`), and variety (penalties for meals offered on the previous two days). Ties are broken by a stable per-user seed, so a plan is reproducible.

If any meal type has no suitable meal, nothing is saved and the response names those meal types.

Start date is today in the profile's time zone. One plan at a time: a new plan cannot overlap a plan that is not `Completed`. The next plan after a period ends belongs to FR-052 to FR-054.

## Data

Migration `20261114105432_AddMealCatalogSeed` only adds:

- tables `MealDietaryPreferences` and `MealCuisines`
- a starter catalog in `Data/Model/MealCatalogSeed.cs`: 65 foods with allergen links, 69 meals with ingredients, dietary-preference and cuisine links

Meal macros are computed from ingredient values per 100 g. Dietary-preference links are derived from ingredient flags; the rules are listed at the top of `MealCatalogSeed.cs`. Halal and kosher links assume certified meat and poultry. Low-sodium excludes cheeses, olives, and deli meat because the catalog has no sodium values.

Budget (`DailyBudget`) is not applied yet: `FoodPrices` is empty and no prices are seeded.

Plan rows use the existing `MealPlans`, `PlanDays`, `MealSlots`, `MealOptions`, and (FR-044) `ScheduledWaterIntakes` tables through the user-scoped session. Water occasions are seeded per plan day; completion writes linked `WaterLogs` — see `water-tracking-fr044.md`. Target ml remains FR-045.

## Applying to Supabase (manual, after review)

1. `dotnet run -- migrate-database` applies pending migrations through `AddMealCatalogSeed`.
2. Run `Scripts/ApplyMealCatalogLinksRls.sql`: read for every signed-in user, write for admins only, same as `Meals`.

## Mobile

- `/plan`: choose the period and create the plan; day chips, a "chosen so far" summary against the calorie target, the water target, and three options per meal.
- Tapping any option picks it locally; **Confirm** calls the selection API (FR-014), persists `SelectedMealID`, and writes/updates the Plan `FoodLog`. Tapping another option before Confirm does not hit the API.
- Each meal has a "Show new options" button. It asks for confirmation ("This uses your one free meal change for today"). When the free change is used and there is no Premium plan, the dialog explains the subscription requirement and nothing is sent. A line under the summary shows today's allowance.
- Home: "You're ready for your personal plan" opens `/plan`. Once a plan exists, Home shows today's meals instead.
