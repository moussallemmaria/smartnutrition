# FR-034 Restaurant Mode

**SRS:** The user shall be able to choose restaurant/order-based meals instead of preparing meals at home. The system shall provide suitable restaurant dishes using available restaurant/menu information and the user's nutritional requirements and restrictions. **Acceptance:** the user can select ordering mode and receive suitable restaurant dish recommendations. Priority: Must.

## Design decision: mode in the database, dish choice on the device

`MealSlots.SelectedDishID` and `RestaurantSlotOptions.DishID` reference `RestaurantDishes`. The live database has no restaurants or dishes: menus are local overlays under `Data/RestaurantCatalog/menus/` and are deliberately not stored in the shared Supabase project. So FR-034 stores `MealSlots.PreparationMode` in the database and recommends dishes live. The dish the user chooses is kept **on the device only** (`src/restaurantPickStore.js`: one small value per meal in SecureStore on a phone, `localStorage` in the browser). It is not synced to other devices and the server never sees it. Saving the choice in the database would need the menus in the database or a schema change; neither is done here. **No migration.**

## Behavior

| Action | Rule |
|---|---|
| Switch a meal to Restaurant | `PreparationMode = 'Restaurant'`, home choice cleared (`CK_MealSlots_PreparationMode`), `SelectedDishID` stays null; any FR-014 Plan `FoodLog` for that slot is removed |
| Switch back to Home | Same home options as before; the user confirms one again (FR-014, free) |
| Swap quota | Switching is **not** a meal change: no `MealChanges` row. Home options are untouched, so switching cannot produce new options |
| Past days | Read-only, same as other plan edits |
| Confirm a home option on a Restaurant meal | Refused: switch to Home first |
| New home options on a Restaurant meal | Refused, so no free daily change is used for a meal being ordered |
| Grocery list (FR-033) | Already uses Home slots only, so ordered meals drop out of the list (it shows as outdated until regenerated) |

## Dish recommendations for a meal

Up to **three** dishes (`RestaurantRecommendationService.DishesPerMeal`, matching FR-035):

1. Catalog = database dishes merged with the snapshot/menu overlays (same source as FR-027).
2. Excluded: recorded allergens (FR-037), food dislikes (BR-003), and dietary types that conflict with Vegetarian / Vegan / Pescatarian preferences (`RestaurantDietFilter`; a dish with no dietary type is excluded when such a preference is recorded). Other preferences are not filterable from menu data and are not applied.
3. Ranked by closeness to that meal's calorie share: the plan assessment's calorie target divided by that day's meal count.
4. Budget compatibility is flagged only for Premium (Advanced), as in FR-027. Free (Limited) gets the same nutrition ranking without budget flags.

Dish nutrition and allergens from Travel Eat menus are AI estimates; the response says so, and says the choice is kept on this device only.

## Choosing a dish

- Same flow as home meals (FR-014): tap a dish to select it ("Ordering · selected"), then **Confirm <meal>** saves it on the device ("Ordering · confirmed"). **Clear <meal> choice** removes it. Free, no swap quota.
- The chosen dish counts as that meal's choice in the day summary, with its calories and macros (exact values when the menu has them, otherwise the midpoint of the AI estimate range).
- A previously chosen dish stays visible as "Your choice" even if it drops out of the top three.
- Switching the meal back to Home clears the device choice. Picks for meals that are no longer set to ordering are ignored.
- Server-side features (grocery list, progress, weekly report) do not see the dish choice.

## Endpoints

| Method | Path | Purpose |
|---|---|---|
| PUT | `/api/account/meal-plans/slots/{slotId}/preparation-mode` | Body `{ "mode": "Home" \| "Restaurant" }`; returns the updated slot and swap status |
| GET | `/api/account/restaurant-recommendations/slots/{slotId}` | Dishes for a meal that is set to Restaurant |

Both use the JWT subject only; another user's slot is 404. Meal slot responses now include `preparationMode`.

## Mobile

On `/plan`, each meal (not on past days) has a **Cook at home / Order out** switch. Ordering hides the home options, confirm button, and "Show new options", and shows up to three dish cards (restaurant, calories, price, top reason, allergen warnings) plus what was left out. The day summary counts ordered meals separately.

## Tests

`SmartNutrition.Tests/RestaurantModeTests.cs` (switching, quota, refusals, past days, ownership, ranking, allergen and diet exclusion, diet filter cases) and JS tests in `mealPlanUi.test.js`, `mealSelectionUi.test.js`, `restaurantUi.test.js`.
