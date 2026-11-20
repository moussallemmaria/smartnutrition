# FR-026 Smart Grocery Lists (with FR-033)

Grocery lists for the authenticated user's **current Active meal plan**, built only from **confirmed** home-cooking meal selections (`MealSlots.SelectedMealID`) and catalog `MealIngredients` / `Foods`. Free users receive a **Basic** list; Premium users receive an **Optimized** list. Entitlement comes from `PlanEntitlements.GroceryList` (`Basic` / `Optimized`) via `PlanAccess` for the JWT subject only.

## SRS mapping

| Requirement | Behavior |
|---|---|
| FR-026 | Free → basic grocery list; Premium → smart/optimized grocery list from the selected meal plan and applicable ingredients/quantities |
| FR-033 | Consolidated ingredients and quantities for the selected home-cooking plan |
| BR-024 Free/Premium access | List type follows active subscription; expired/cancelled → Free Basic |

No invented ingredient quantities, recipes, or food prices. When ingredient rows are missing for a selected meal, the response notes that transparently. When `FoodPrices` rows are missing, Optimized lists still generate without inventing a budget total.

## Aggregation

1. Load the caller's Active `MealPlan`.
2. Collect Home slots with a non-null `SelectedMealID` (confirmed choices only; pending UI picks are never sent).
3. Load `MealIngredients` × `Foods` for those meal ids.
4. Group by `FoodID`, sum `QuantityGrams`, count distinct meals.
5. Persist one `GroceryLists` row (`ListType` Basic or Optimized) and `GroceryListItems`.
6. Regenerating deletes prior lists for the same user+plan in the same transaction, then writes the new list (no duplicate active lists).

**Basic (Free):** alphabetical by food name.

**Optimized (Premium):** order by meal usage count, then quantity, then name. Attach `EstimatedCost` / total only when a `FoodPrices` row exists for that food (latest `EffectiveOn`); otherwise leave cost null and explain in notes.

## Endpoints

All require JWT. Identity is the token subject.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/account/grocery-lists/access` | Plan code + Basic/Optimized access |
| GET | `/api/account/grocery-lists/current` | Latest list for the Active plan |
| POST | `/api/account/grocery-lists/generate` | Generate or regenerate (201) |
| PUT | `/api/account/grocery-lists/items/{itemId}/checked` | Toggle purchased/checked for an owned item |

Cross-user access returns 404. Ownership is always the JWT user id.

## Mobile

- `/grocery` — generate, view quantities, check off items, regenerate
- Home and Profile entry points
- Plan screen link to the grocery list
- Profile Premium extras advertise optimized grocery lists once shipped

## Data

Uses existing `GroceryLists`, `GroceryListItems`, `MealIngredients`, `Foods`, and optional `FoodPrices`. **No new EF migration.** Tables and Free Basic / Premium Optimized entitlements were already seeded.

## Not in this slice

- Store aisle categories (Food has no category column)
- Restaurant budget recommendations (FR-028 revised; separate from grocery `FoodPrices` costing — see [budget-optimization-fr028.md](budget-optimization-fr028.md))
- AI-generated grocery content
- Sharing / export
- In-app Premium purchase
