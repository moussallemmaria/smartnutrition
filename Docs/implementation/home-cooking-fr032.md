# FR-032 Home Cooking

**SRS requirement (current adopted wording):**

- **User-level:** The user shall be able to choose to prepare recommended meals at home.
- **System-level:** The system shall provide recipes containing ingredients, quantities, preparation steps, serving size, calories, and relevant macronutrient information for eligible home-cooked meals.
- **Primary user:** Regular User
- **Priority:** Must

**Acceptance criteria:** A user selecting home cooking can view a complete recipe and its nutritional information.

## Implementation status

Implemented end-to-end. Recipes are catalog `Meals` identified by the same `MealID` shown on the meal plan. Eligible plan options expose `hasRecipe`; the plan screen shows **View Recipe**, which opens `/recipe/[mealId]`.

Grocery (FR-033), restaurant ordering, and FR-017/026/028–031 behavior are unchanged.

## Why instructions were previously generic

`Meals.Instructions` is empty in the seeded catalog (and was left empty to avoid EF seed/`UpdateData` migration drift). The first Home Cooking implementation filled that gap with a runtime fallback that listed “Gather… / Measure X g / Prepare and combine / Serve…”. That produced ingredient-measuring placeholders, not cooking instructions.

## How preparation steps are provided now

Resolution order in `HomeCookingService.ResolveSteps`:

1. Use `Meals.Instructions` when present **and** they are real cooking steps (not the old measure/combine pattern).
2. Otherwise use the curated in-code catalog `HomeCookingRecipeCatalog`, keyed by the stable catalog `MealID` (`e3xxxxxx-…`).
3. If neither source yields usable steps, the meal is **not** recipe-eligible.

Generic measure/combine placeholders are detected and rejected (`LooksLikeGenericMeasureFallback`). They are never shown as a complete recipe.

Ingredient quantities remain on `MealIngredients` (shown in the Ingredients section). Steps describe preparation/cooking actions only. No invented cook times, temperatures, or nutrition. Foods already labeled cooked in the catalog (for example cooked rice/lentils) are treated as cooked in the steps.

## Recipe eligibility

A meal is eligible only when all of the following are true:

- At least one ingredient with quantity &gt; 0
- Non-empty serving size
- Nutritional information present on the meal
- Usable preparation instructions (stored or curated)
- Compatible with the user’s allergies / dislikes / diet prefs (`MealPlanGenerator.IsAllowed`)

## Coverage

All **69** seeded catalog meals (`MealCatalogSeed` numbers 1–69) have curated MealID-linked steps in `HomeCookingRecipeCatalog`.

Meals remain unavailable when:

- They are not in the catalog / unknown id
- Ingredients, serving size, or nutrition are missing
- No usable instructions exist for that MealID
- The meal conflicts with the user’s recorded restrictions

Custom/ad-hoc meals without curated or stored instructions are not eligible.

## Recipe data structure

| Field | Source |
|---|---|
| `mealId` / `recipeId` | `Meals.MealID` |
| Title, meal type, serving size, macros | `Meals` |
| Ingredients | `MealIngredients` + `Foods` |
| Steps | `Meals.Instructions` (if real) else `HomeCookingRecipeCatalog` by MealID |
| Prep/cook time | Omitted unless source data provides them |
| Nutrition basis | `one_serving` (catalog estimates, labeled as such) |

**Shared production Supabase was not migrated or written to.** No EF migration was added.

## Backend endpoints

| Method | Path | Behavior |
|---|---|---|
| GET | `/api/account/recipes/{mealId}` | Full recipe for an eligible meal |
| GET | `/api/account/recipes/{mealId}/eligibility` | `{ mealId, hasRecipe, reason? }` |

Plan options include `hasRecipe` via `HomeCookingService.LoadEligibleMealIdsAsync`.

## Frontend

- Screen: `src/app/recipe/[mealId].js`
- API: `src/api/homeCooking.js`
- Plan: **View Recipe** when `hasRecipe`
- Unavailable state explains missing usable preparation instructions when applicable
- Back navigation returns to the meal plan without clearing selections

## FR-033 reuse

Structured ingredient rows (`foodId`, `quantity`, `unit`) remain available for grocery consolidation. Do not implement grocery as part of FR-032.
