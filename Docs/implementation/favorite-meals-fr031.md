# FR-031 Favorite Meals

**SRS requirement (current adopted wording):**

- **User-level:** The user shall be able to save meals as favorites.
- **System-level:** The system shall allow users to save, view, and remove favorite meals and shall consider saved preferences when generating future plans.
- **Primary user:** Regular User
- **Priority:** Must

**Acceptance criteria:** A user can save a meal and later view it in their favorites; future planning can use favorite meals as a preference.

## Implementation status

Implemented end-to-end for catalog meals (`Meals.MealID`). Free and Premium share the same behavior. No favorite quotas and no Premium-only gate.

## Data model and persistence

Reuses the existing `UserFavoriteMeals` table (composite PK `UserID` + `MealID`, `SavedAt`, FKs to `Users` and `Meals`).

- No new EF migration was required.
- Unique ownership is enforced by the primary key (duplicate favorites per user+meal are impossible).
- Favorites reference stable catalog `MealID` values only — never display names.
- Listing left-joins catalog meals; missing meals return `IsAvailable = false` with a safe placeholder name so the Favorites screen does not crash.

**Shared production Supabase project `punnhqbwgvprdjrvtwpf` was not migrated or written to.**

## API endpoints

Route prefix: `GET|POST|DELETE /api/account/favorites` (`FavoriteMealController`).

| Method | Path | Behavior |
|---|---|---|
| GET | `/api/account/favorites` | List the caller’s favorites (newest first) |
| GET | `/api/account/favorites/{mealId}/status` | `{ mealId, isFavorite }` |
| POST | `/api/account/favorites` | Body `{ mealId }` — add (idempotent) |
| DELETE | `/api/account/favorites/{mealId}` | Remove (idempotent) |

Authorization:

- JWT subject is the only user identity (`ApplicationRoleResolver.TryGetUserId`).
- User-scoped DB session via `IUserDatabase`.
- Regular `User` role required; cross-account isolation by ownership filters.

## Frontend

- Screen: `src/app/favorites/index.js` (Expo Router `/favorites`).
- API client: `src/api/favorites.js`.
- Helpers/tests: `src/lib/favoritesUi.js`, `src/lib/favoritesUi.test.js`.
- Navigation entries on Home and Profile (no bottom-nav overcrowding).
- Plan meal options show a heart (`♡` / `♥`) that toggles favorites without selecting the meal.
- Empty state explains saving meals and links to `/plan`.
- Unavailable catalog items are shown muted with a remove action.

## Future meal-plan integration

`PlannerProfile` includes `FavoriteMealIds`. `MealPlanService.BuildPlannerProfileAsync` loads them for initial and adaptive generation and for swap suggestions.

In `MealPlanGenerator.Score` (lower is better), a mild `FavoriteBonus` (0.18) prefers favorites **after** hard `IsAllowed` filtering and calorie/protein scoring.

Business rules:

- Favorites never override calorie/macro closeness.
- Favorites never override allergies, dislikes, dietary preferences, or medical-condition planning blocks.
- Incompatible favorites are simply excluded; generation continues normally.
- Adding/removing a favorite does not rewrite an already active plan.
- FR-017 swap limits are unchanged.

## Cache behavior

- `listFavorites` / status GETs use `apiCache` dedupe + TTL keyed by token.
- Add/remove invalidate `favorites`, `favorite-status`, and the caller’s current `meal-plan` cache only.
- `invalidateUserData` / sign-out clear favorites keys so account switches never show another user’s hearts.

## Database changes

None required for FR-031. Schema already present since `20261016123442_AddSmartNutritionSchema`.

## Testing

- Backend: `SmartNutrition.Tests/FavoriteMealServiceTests.cs` plus generator preference/exclusion cases in `MealPlanGeneratorTests.cs`.
- Frontend: `src/lib/favoritesUi.test.js` and `isFavorite` coverage in `mealPlanUi.test.js`.

## Remaining limitations

- Catalog meals have no image URLs in the schema; Favorites uses meal-type icons instead of fabricated images.
- There is no separate recipe-detail route; Favorites links back to the plan for browsing.
- Physical device (iPhone) verification remains a manual step after automated tests.
- Restaurant dishes are out of scope for FR-031 favorites (catalog `Meals` only).
