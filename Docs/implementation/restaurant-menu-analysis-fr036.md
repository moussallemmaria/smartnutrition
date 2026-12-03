# FR-036 Analysis

**SRS:** The user shall be able to receive nutrition-based analysis of available menu items. The system shall analyze available menu information and identify dishes that fit the user's recorded requirements. **Acceptance:** menu items are analyzed and unsuitable dishes are filtered according to recorded restrictions. Priority: Must.

Applies to the FR-027 restaurants list (`POST /api/account/restaurant-recommendations/recommend`), the restaurant detail (`GET .../restaurants/{id}`), and the per-meal dishes of FR-034/035. No migration.

## Filtering by recorded restrictions

Every menu path now applies the same three filters before a dish is listed:

| Restriction | Rule |
|---|---|
| Allergies | Excluded, including AI estimates and ingredient-only allergens (FR-035/FR-037) |
| Dislikes | Excluded when a dislike matches the dish or an ingredient |
| Dietary preferences | **New on the restaurants list and detail:** Vegetarian / Vegan / Pescatarian must be proven by the menu's dietary type (`RestaurantDietFilter`) |

The response reports `excludedAllergenDishCount`, `excludedDislikeDishCount`, and the new `excludedDietDishCount`; restaurant compatible-dish counts reflect all three. Budget is not a filter on the FR-027 list (FR-028 handles budget).

## Nutrition analysis of each dish

`RestaurantDishAnalyzer` adds an `analysis` block to every listed dish, for **Free and Premium**. Free lists stay unranked (alphabetical) and Premium ranking is unchanged; the analysis is information, not ordering.

| Field | Meaning |
|---|---|
| `fit` | `GoodFit` within ±25% of one meal's calorie share, `Light` below, `Heavy` above, `Unknown` when the menu has no calories or there is no assessment |
| `summary` | One sentence for the fit |
| `caloriesNote` / `proteinNote` | e.g. "620 kcal vs about 550 kcal for one meal" |
| `isEstimate` | AI-estimated or range-based values |
| `missingMacros` | Which of protein, carbohydrates, fat the menu does not record |

One meal's share on the restaurants screen = latest assessment ÷ preferred meals per day (default 3), as FR-027 already used for calories. On a plan meal (FR-034) it is the plan assessment ÷ that day's meal count.

## Mobile

`/restaurants` shows a "Left out: …" line (allergens, dislikes, diet) above the dish list, and on each dish card a pastel fit chip (✓ Good fit / Light / Heavy) with the comparison line. The restaurant detail menu shows the same chip.

## Tests

`SmartNutrition.Tests/RestaurantMenuAnalysisFr036Tests.cs`: vegetarian filtering on list and detail, Free analysis without ranking, Premium analysis, fit band boundaries, no-target case. JS: `restaurantUi.test.js`.
