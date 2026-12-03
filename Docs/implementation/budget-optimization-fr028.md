# FR-028 Budget-Based Restaurant Meal Recommendations (revised)

**Project scope revision:** FR-028 no longer estimates home-cooking costs from `FoodPrices`. It recommends **restaurant dishes** from available menus (including Travel Eat overlays such as Barbar and Liza) that fit the user’s **daily budget** and plan restrictions. Ingredient-level Budget Planning was removed from the detailed SRS tables (it is **not** current FR-037) because costing needs extensive external price data that varies by location, supplier, and date. Supervisor approval is not claimed in this document.

## SRS mapping

| Requirement | Behavior |
|---|---|
| FR-028 (revised) | Free Basic / Premium Advanced restaurant one-meal and multiple-meal recommendations within daily budget using actual menu prices |
| Historical Budget Planning | **Out of scope** (removed from detailed SRS; not current FR-037) for this prototype (scope revision note recorded in the SRS) |

## Modes

**One Meal** — dishes with recorded price ≤ full `DailyBudget`, matching `BudgetCurrency`, after allergen/dislike filters.

**Multiple Meals** — bounded combinations of distinct dishes (one per meal-plan category slot from preferred meals-per-day layout, excluding Drink). Combined price ≤ daily budget; remaining budget reported. Budget is **not** auto-split equally. Menu items often lack breakfast/lunch/dinner labels; slots follow the plan layout and dishes are assigned by ranking, without inventing menu categories.

## Free / Premium

| Tier | Behavior |
|---|---|
| Free Basic | Budget-valid one-meal lists and combinations (price-ordered) |
| Premium Advanced | Same validity constraints; nutritional ranking / explanations for value |

Entitlement: `PlanEntitlements.BudgetOptimization` via `PlanAccess` (Development Premium allowlist unchanged).

## Currency and prices

- Exact ISO-3 match only (USD↔USD, LBP↔LBP).
- No FX conversion.
- Missing prices never count as zero and never appear in confirmed budget results.
- Prefer `PriceRaw` for display; numeric `Price` for comparisons (merger re-parses thousands separators).

## Endpoints

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/account/budget-optimization/access` | Basic / Advanced access |
| POST | `/api/account/budget-optimization/recommend` | Body `{ mode: "OneMeal" \| "MultipleMeals" }` |

JWT subject only. Does not start Apify runs. Does not rewrite the meal plan (FR-017 swaps unchanged).

## Combination algorithm

1. Filter catalog dishes: allergen, dislike, priced, currency match, price ≤ budget.
2. Take top 40 candidates (Advanced by nutrition score, Basic by price).
3. DFS assign one distinct dish per category slot; prune when partial sum exceeds budget; skip near-duplicate names.
4. Cap 15 combinations; Advanced ranks by score then total; Basic by total then score.

## Data sources

`CompositeRestaurantCatalogSource` + `RestaurantCatalogMerger` (OSM locations + Travel Eat overlays). Profile `DailyBudget` / `BudgetCurrency`. Plan layout categories from `MealPlanRules`.

## UI notes (iPhone follow-up)

- One Meal / Multiple Meals each own their loading spinner (`loadingMode`); duplicate taps are ignored while a request is in flight.
- **Edit profile budget** opens `/profile/edit?step=planning&returnTo=budget` (questionnaire step 9/11).
- FR-028 recommendation cards do **not** render menu photos (FR-027 restaurant screens still may).
- Dish cards show name, restaurant, meal category when known (otherwise “Unspecified meal”), price, nutrition, dietary/allergy notes, reasons, and Maps.

## Not in this slice

- Ingredient `FoodPrices` costing (FR-026 grocery Optimized still uses FoodPrices separately).
- Auto meal-plan rewrite / FR-017 bypass.
- Invented restaurants, prices, nutrition, or exchange rates.
- Shared Supabase production changes.
