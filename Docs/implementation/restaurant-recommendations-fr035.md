# FR-035 Recommendations

**SRS:** The user shall receive three restaurant dishes suitable for their nutritional needs. The system shall recommend three dishes based on the user's calorie/macronutrient targets, allergies, dislikes, dietary preferences, cuisine preferences, and budget where information is available. **Acceptance:** three suitable dishes are presented and dishes containing recorded allergens are excluded. Priority: Must.

Delivered through the per-meal restaurant dishes of FR-034 (`GET /api/account/restaurant-recommendations/slots/{slotId}`), for Free and Premium. See [restaurant-mode-fr034.md](restaurant-mode-fr034.md). No migration, no database writes.

## How the three dishes are chosen

| Input | Rule | Code |
|---|---|---|
| Allergies | **Excluded.** Catalog allergen links, dish-level AI estimates, and allergens recorded only on an ingredient all count, whatever the confidence | `RestaurantCatalogMerger.ToDishEntry`, `ConflictsWithUserAllergens` |
| Dislikes | Excluded when a dislike matches the dish or an ingredient name | `ConflictsWithDislikes` |
| Dietary preferences | Vegetarian / Vegan / Pescatarian must be proven by the menu's dietary type | `RestaurantDietFilter` |
| Budget | **Excluded** when the recorded price is above the daily budget in the **same** currency (FR-028). Other currencies and missing prices stay in with a note; nothing is converted | `ExceedsBudget` |
| Calories | Closeness to the meal's share (plan assessment target ÷ that day's meals), weight 100 | `RestaurantMealScorer` |
| Protein / carbs / fat | Closeness to the meal's share, weights 40 / 15 / 15 | `RestaurantMealScorer` |
| Cuisine preferences | +20 when the restaurant's OpenStreetMap cuisine tags match a saved cuisine (e.g. Lebanese ← `lebanese`, `shami`; Italian ← `italian`, `pizza`). A ranking preference, not a filter | `RestaurantMealScorer.MatchCuisine` |

Top three by score are returned. When fewer than three remain after the exclusions, the response says how many fit. Each dish carries its reasons ("Protein is close to…", "Matches your Lebanese cuisine preference") and what data was missing.

Premium (Advanced) also gets `budgetCompatible = true` on dishes whose price was compared. Free sees the same three dishes without the flag. The FR-027 restaurants screen is unchanged.

## Verified on the imported menus

All 207 ingredient-level allergen tags in `Data/RestaurantCatalog/menus/` also appear at dish level, and the Arabic allergen names on the Liza menu map to catalog allergens. Ingredient allergens are now merged anyway, so a future import cannot bypass the exclusion.

## Response additions

`excludedBudgetDishCount`, `mealProteinTargetG`, `cuisinePreferences`. Mobile adds "N dishes over your daily budget" to the "Left out" line.

## Tests

`SmartNutrition.Tests/RestaurantRecommendationsFr035Tests.cs`: AI-estimate and ingredient-only allergens excluded, budget exclusion without conversion, Premium budget flag, protein ranking, cuisine ranking, fewer-than-three note, cuisine tag mapping, closeness. JS: `restaurantUi.test.js`.
