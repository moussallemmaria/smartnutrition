# FR-010 Personal Plan (with FR-011 to FR-017)

Generates a personal meal plan from the user's nutrition assessment and profile. Estimates for general wellness planning, not medical advice.

## Scope

| Requirement | What is implemented |
|---|---|
| FR-010 Personal Plan | `POST /api/account/meal-plans` builds and saves a plan |
| FR-011 Plan Period | 3, 7, or 14 days (default 7). The SRS does not list the supported periods; this is a project assumption |
| FR-012 Daily Schedule | Each day has breakfast, lunch, dinner, snacks (by `PreferredMealsPerDay`), one drink, the water target, and calories/macros per option. **CV, phone-verified 2026-12-23**: all five meal types (Snack at 4 meals a day), water target, calories and macros. A meals-per-day change expires the active plan and the replacement follows the new setting. Tests: `src/lib/dailyScheduleFr012.test.js`, `MealPlanServiceTests.DailySchedule.cs`, `MealPlanServiceTests.ProfileChangeExpiry.cs`. Limitation (optional): expired plans and their history are preserved but there is no Previous Plans screen to open them |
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

## Budget ranking (FR-010, 2026-12-22) — implemented; real-price verification outstanding (accepted exception)

**Status: CV**, with the owner-accepted real-price verification exception of 2026-12-23 (below). The SRS acceptance criterion (a plan consistent with the user's recorded nutritional requirements and restrictions) is met and tested. Budget, one of the system-level inputs, is used. Real-price ranking remains an accepted outstanding limitation: it can't be verified with real data until real food prices exist.

**2026-12-23: IT → CV** with an owner-accepted verification exception. **Accepted verification exception — real-price budget ranking (owner-accepted, 2026-12-23):** the budget-aware ranking is implemented in first-plan generation, adaptive plan generation and meal swaps, and covered by automated tests, but it has **not** been verified against real prices: the isolated `FoodPrices` table has **0** records (read-only aggregate check 2026-12-23: 0 rows; 0 of the 66 foods used by active meals priced; the 2 saved profile budgets are USD). The automated budget tests use in-memory test prices. Budget ranking is a **soft preference, not a hard spending cap**: the application does **not** guarantee that a full day's meals cost less than or equal to the user's daily budget. Real-price budget ranking is not claimed as verified. The project owner accepts this outstanding limitation and approves CV on the core SRS acceptance criterion and the completed implementation and testing.

- **Budget source:** only the saved FR-002 profile budget, `UserProfiles.DailyBudget` + `BudgetCurrency`. There is no second budget field.
- **Where:** every Home plan generation: the first plan (`MealPlanService.GenerateAsync`) and later Home plans (`AdaptiveMealPlanService`) call `MealPlanService.LoadBudgetRankingAsync` and pass a `BudgetRanking` to `MealPlanGenerator.Generate`. Meal swaps (FR-015 / FR-021) use the same ranking: `MealPlanService.ReplaceOptionsAsync` calls `LoadBudgetRankingAsync` for the slot's plan date and passes the budget to `MealPlanGenerator.SuggestReplacements`.
- **Meal cost:** for each ingredient, `QuantityGrams / 100 × PricePer100g`, using that food's latest `FoodPrices` row **in the budget's currency** with `EffectiveOn` on or before the plan's start date.
  - No currency conversion.
  - A meal with any unpriced ingredient, or with no ingredients, has an **unknown** cost. It is left out; it is never treated as zero.
- **Ranking:**
  - **Hard rules first.** Allergies, dietary preferences, dislikes and the medical and FR-009 gates are applied by `IsAllowed` beforehand and are never bypassed.
  - **Slot budget:** each slot gets the daily budget × the slot's calorie share; drinks have a 0 share and are never budget-ranked.
  - **Over budget:** a meal costing more ranks behind meals within it: +0.5, plus up to +0.5 more in proportion to the overspend. Within budget: no change.
  - **Soft:** if every eligible meal is over budget, the plan is still generated.
  - **All or nothing per slot type:** the budget is used for a slot type only when **every** eligible meal of that type has a real cost. Otherwise that slot type is ranked exactly as without a budget, so unknown costs are never ranked as cheap. `MealPlanGeneration.BudgetAppliedSlotTypes` reports where it applied.
  - **No budget saved, or 0:** ranking is unchanged.
- **Tests:** `SmartNutrition.Tests/MealPlanServiceTests.BudgetRanking.cs`, 7 tests, all passing. They cover:
  - meals within vs above budget;
  - soft behaviour, and an allergen meal still excluded even when cheapest;
  - missing prices leave ranking unchanged;
  - no or zero budget, and drinks not ranked;
  - budget currency, latest effective price, a future or other-currency price ignored, and missing prices making the cost unknown;
  - the Home flow (`GenerateAsync`) using the saved budget, with the egg allergy still respected;
  - no prices still generating normally.
  
  The price rows are in-memory test fixtures only.
- **Results (2026-12-22):**
  - meal-plan tests 120/120;
  - planning, adaptive, grocery, budget optimization, favorites, nutrition assessment, profile and analytics 283/283 (Postgres and User Secrets tests excluded);
  - frontend `npm test` 838/838;
  - backend build 0 errors, 0 warnings.
- **Blocker (data):** `FoodPrices` has no real data.
  - No seed, migration data or import script writes it; `MealCatalogSeed.cs` has no prices.
  - It was previously found empty on the isolated project. It was not re-queried, and no SQL was run.
  - So today no meal has a real cost, and Home plans are ranked without the budget, which is the correct behaviour.
  - **To close:** real, sourced per-100 g prices (`Source = Recorded`) in the user's budget currency for every catalog food, imported with owner approval; then one live plan check showing options within the budget. No prices were invented.

### Real-price source check (2026-12-22): nothing imported

**Schema** (`Data/Model/CatalogModel.cs`):
- `FoodPrices(FoodPriceID, FoodID, PricePer100g numeric(10,2) > 0, Currency char(3), Source 'Recorded' | 'Estimate', EffectiveOn date)`.
- Unique on `(FoodID, Currency, EffectiveOn)`.
- **No column for a source name, URL or original unit**, so attribution would have to live outside the table.
- **Two decimal places per 100 g**: a USD price such as $1.15/kg (0.115 per 100 g) can't be stored exactly.

**Catalog:**
- 65 foods (`MealCatalogSeed.FoodDefs`), with ingredient quantities in grams.
- **Most foods are cooked or prepared forms:** "Brown rice, cooked", "Lentils, cooked", "Chicken breast, grilled", "Salmon, baked", "Hummus".
- **Retail prices are for raw or dry packs.** Pricing a cooked gram from a dry-pack price needs a cooking-yield factor, which is an estimate and isn't allowed here.

**Source 1: WFP, "Lebanon - Food Prices"** (HDX, CC BY-IGO; [dataset](https://data.humdata.org/dataset/wfp-food-prices-for-lebanon); CSV `wfp_food_prices_lbn.csv`, downloaded 2026-12-22, SHA-256 `ff673008…b359`, 25,763 rows). Genuine and traceable, but unusable:
- **Stale:** the latest price is 2022-03-15, from the middle of the LBP collapse. Using it as the price "effective" for a 2026 plan would misrepresent current costs.
- **LBP only:** all rows are LBP and there are no USD records. The `usdprice` column is WFP's own conversion, not a recorded USD price, so it wasn't used.
- **Coverage:** 27 commodities, almost all dry, canned or raw packs (rice, bulgur, lentils, chickpeas, pasta, flour, sugar, oil, canned tuna and sardines, whole frozen chicken, eggs per 30 pieces, cucumbers and cabbage per kg).
  - At most a handful match a catalog food **in the same form**. Cucumber per kg is the only clean one.
  - Others need cooking yields (rice, lentils, pasta, chickpeas, bulgur) or a piece weight (eggs); oil needs a density (priced per litre); or they're a different product (white pita vs whole-wheat pita; tomato paste vs fresh tomato).

**Source 2: Lebanon Ministry of Economy and Trade (MoET)**, Technical Center for Pricing Policies, weekly supermarket price reports. These are Arabic PDFs, average LBP per kg.
- The two most recent reports search found (January and February 2026) now return **HTTP 404** on economy.gov.lb.
- No machine-readable current series was found, so the search stopped there as instructed.

**Result:**
- **No legitimate source gives current, form-matched, per-100 g prices for the catalog**, in USD or LBP.
- **Nothing was imported.** No SQL was run, and `FoodPrices` on the isolated project is unchanged.
- **Ranking needs every eligible meal priced.** Partial real coverage (1–2 of 65 foods) couldn't enable budget ranking anyway, because a slot type is only budget-ranked when every eligible meal is priced. Importing it would only add data that misleads the FR-026 grocery-cost estimate (`GroceryListService.LatestPricesAsync`).

**To unblock** (owner decision):
1. **A current price list:** a dated, source-attributed list for the catalog foods in the forms the catalog uses, or raw forms plus an approved yield table, in USD and/or LBP. For example, a dated supermarket receipt or price capture per food, with `Source = Recorded`.
2. **Attribution in the schema:** an owner-approved schema addition (`SourceName`, `SourceUrl`, original unit and price) if attribution must sit in the table, and optionally 4 decimals for USD per 100 g.
3. **Import:** through the guarded runner on the isolated project, in one transaction, verifying USD and LBP separately.
4. **Live test:** the phone test below.

**Live phone test (once prices exist; about 5 minutes):**
- **Setup:** a Free test account with a saved daily budget in the priced currency (FR-002) and at least one allergy.
- **Steps:**
  1. With no active plan, open Plan and generate a 3-day plan.
  2. Check that each meal's options are within its share of the budget, where enough priced meals exist.
  3. Check that no option contains the allergen.
  4. Leave the screen and reopen it: the same plan and options should appear.
- **No restart is needed for prices:** costs are read per generation.

**Additional test (2026-12-22):** `AdaptiveMealPlanServiceTests.Adaptive_next_home_plan_ranks_with_the_saved_budget`. The adaptive next Home plan avoids over-budget dinners using the saved budget. Meal-plan, adaptive and grocery tests: 138/138.

Plan rows use the existing `MealPlans`, `PlanDays`, `MealSlots`, `MealOptions`, and (FR-044) `ScheduledWaterIntakes` tables through the user-scoped session. Water occasions are seeded per plan day; completion writes linked `WaterLogs` — see `water-tracking-fr044.md`. Target ml remains FR-045.

## Applying to Supabase (manual, after review)

1. `dotnet run -- migrate-database` applies pending migrations through `AddMealCatalogSeed`.
2. Run `Scripts/ApplyMealCatalogLinksRls.sql`: read for every signed-in user, write for admins only, same as `Meals`.

## Mobile

- `/plan`: choose the period and create the plan; day chips, a "chosen so far" summary against the calorie target, the water target, and three options per meal.
- Tapping any option picks it locally; **Confirm** calls the selection API (FR-014), persists `SelectedMealID`, and writes/updates the Plan `FoodLog`. Tapping another option before Confirm does not hit the API.
- Each meal has a "Show new options" button. It asks for confirmation ("This uses your one free meal change for today"). When the free change is used and there is no Premium plan, the dialog explains the subscription requirement and nothing is sent. A line under the summary shows today's allowance.
- Home: "You're ready for your personal plan" opens `/plan`. Once a plan exists, Home shows today's meals instead.
