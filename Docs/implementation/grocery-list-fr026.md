# FR-026 Smart Grocery Lists (with FR-033)

Grocery lists for the authenticated user's **current Active meal plan**, built only from **confirmed** home-cooking meal selections (`MealSlots.SelectedMealID`) and catalog `MealIngredients` / `Foods`. Free users receive a **Basic** list; Premium users receive an **Optimized** list. Entitlement comes from `PlanEntitlements.GroceryList` (`Basic` / `Optimized`) via `PlanAccess` for the JWT subject only.

## SRS mapping

| Requirement | Behavior |
|---|---|
| FR-026 | Free → basic grocery list; Premium → smart/optimized grocery list from the selected meal plan and applicable ingredients/quantities |
| FR-033 | Consolidated ingredients and quantities for the selected home-cooking plan |
| BR-030 Free/Premium access | List type follows active subscription; expired/cancelled → Free Basic |

No invented ingredient quantities, recipes, or food prices. When ingredient rows are missing for a selected meal, the response notes that transparently. When `FoodPrices` rows are missing, Optimized lists still generate without inventing a budget total.

**Phone verification (owner-confirmed, isolated project, 2026-12-23):** the Free user received the basic grocery list and the Premium user received the optimized grocery list.

**Owner-accepted limitation (2026-12-23):** Premium Optimized grocery lists cannot display item costs or a total until real `FoodPrices` data exists (the isolated project has 0 `FoodPrices` rows; costs stay null with an explanation, and the optimized ordering still applies). This is accepted under the existing FR-010 / FR-021 real-price exception (2026-12-23). No prices are invented or imported; the SRS wording is unchanged.

## Aggregation

1. Load the caller's Active `MealPlan`.
2. Collect Home slots with a non-null `SelectedMealID` (confirmed choices only; pending UI picks are never sent).
3. Load `MealIngredients` × `Foods` × `Meals` for those meal ids, then expand to **one row per confirmed slot** (planned serving). A meal confirmed on three days contributes its ingredients three times.
4. Group by `FoodID`, sum `QuantityGrams`, count distinct meals, and record which recipes use the item and how many servings of each.
5. Persist one `GroceryLists` row (`ListType` Basic or Optimized) and `GroceryListItems`.
6. Regenerating deletes prior lists for the same user+plan in the same transaction, then writes the new list (no duplicate active lists).

**Basic (Free):** alphabetical by food name.

**Optimized (Premium):** order by meal usage count, then quantity, then name. Attach `EstimatedCost` / total only when a `FoodPrices` row exists for that food (latest `EffectiveOn`); otherwise leave cost null and explain in notes.

## FR-033 review

FR-033 asks for the ingredients and relevant quantities required by the selected home-cooking recipes. Three gaps were fixed (no migration):

| Gap | Fix |
|---|---|
| A meal confirmed on several slots was counted once (ingredients loaded per distinct meal) | `GroceryListService.LoadSelectionAsync` expands ingredient rows per confirmed slot before aggregating |
| A saved list did not notice later meal swaps or confirmations | `GET /current` recalculates from the current confirmed choices and compares (`GroceryListAggregator.Compare`). It never writes; Regenerate does |
| Items did not say which recipes need them | Each item returns `servings` and `usedIn[]` (`mealId`, `mealName`, `servings`) from catalog meal names |

New response fields:

| Payload | Field | Meaning |
|---|---|---|
| Item | `servings` | Planned servings across the selected recipes that need it |
| | `usedIn[]` | Selected recipes that need it, most servings first |
| List | `isOutdated` | Current confirmed choices produce a different list |
| | `addedItemCount` / `removedItemCount` / `changedItemCount` | What differs (catalog lines only; items without `FoodID` are ignored) |

Regenerating keeps an item checked when the same food is still needed in the same or a smaller amount; a larger amount is unchecked because more must be bought. Lists generated before this fix show as outdated once, because their quantities were counted per distinct meal.

`MealCount` stays the number of distinct recipes using an item (used for Optimized ordering). The per-item meal count previously ran one plan query per item; it now comes from the same in-memory aggregate.

Mobile `/grocery` shows a "Your meal choices changed" banner with **Regenerate now**, and a "Used in: Porridge × 3, Oat cookies" line under each item.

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
