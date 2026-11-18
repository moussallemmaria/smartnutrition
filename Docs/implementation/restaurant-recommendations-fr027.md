# FR-027 Restaurant Recommendations

Personalized restaurant recommendations for the authenticated JWT subject from the catalog tables `Restaurants`, `RestaurantDishes`, and `DishAllergens`, combined with the caller’s nutrition assessment, allergens, food dislikes (including planning-note extraction via `FoodDislikeResolver`), and optional `UserProfiles.DailyBudget` / `BudgetCurrency`. Free users receive **Limited** recommendations; Premium users receive **Advanced** recommendations. Entitlement is `PlanEntitlements.RestaurantRecommendations` via `PlanAccess` (`Limited` / `Advanced`).

## SRS mapping

| Requirement | Behavior |
|---|---|
| FR-027 | Free → limited restaurant recommendations; Premium → advanced recommendations using nutritional requirements, restrictions, preferences, and budget information when recorded |
| FR-038 (allergen exclusion) | Dishes linked in `DishAllergens` to a caller allergen are excluded |
| BR-003 (dislikes) | Explicit structured dislikes and note-listed foods exclude matching **dish names**; unrelated vegetables stay available |
| BR Free/Premium | Active Premium → Advanced; expired/cancelled/inactive → Free Limited |

No invented restaurants, ratings, opening hours, prices, or numeric Free usage caps. `PlanEntitlements.UsageLimit` for this feature remains null until the SRS defines a number (same approach as AI assistant / food photo).

## Limited vs Advanced

**Limited (Free)**  
- Lists **restaurants** that still have at least one compatible dish after allergen and dislike filters.  
- Also lists catalog restaurants whose **menu is unknown**, with honest `missingDataNotes` (allergen/dislike/budget filters cannot apply until dish rows exist).  
- Sample dish names and transparent missing-data notes.  
- Upgrade prompt describes Advanced capabilities.  
- Does not return the ranked dish list.

**Advanced (Premium)**  
- Returns **ranked dishes** scored with recorded calories vs per-meal target (assessment calorie target ÷ preferred meals per day) and budget compatibility when dish `Price`/`Currency` match the user’s daily budget currency.  
- Reasons only cite verified catalog/profile facts; missing calories/prices are listed under `missingDataNotes`, never fabricated.  
- Also returns the compatible restaurant grouping.

## Location

Optional `locationQuery` on `POST .../recommend` filters `Restaurants.Location` with a case-insensitive contains match (manual search area). Device GPS is not required. Denied location permission is irrelevant because the user can type an area name.

## Endpoints

All require JWT. Identity is the token subject.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/account/restaurant-recommendations/access` | Plan code + Limited/Advanced access |
| POST | `/api/account/restaurant-recommendations/recommend` | Run recommendations (`locationQuery` optional) |

Cross-user data is never loaded; queries are scoped to the JWT user id for profile/allergies/dislikes/budget/assessment.

## Data sources

- **Primary:** existing EF catalog `Restaurants` / `RestaurantDishes` / `DishAllergens` (admin-managed; RLS already allows authenticated read).  
- **Development overlay:** `RestaurantCatalog:UseFileSnapshot` merges `Data/RestaurantCatalog/beirut-osm-snapshot.json` in memory. Source is OpenStreetMap via Nominatim (ODbL; © OpenStreetMap contributors). Names and locations only — menus, allergens, and prices remain unknown unless a verified dish source is added later.  
- **Import CLI:** `restaurant-catalog-refresh` rewrites the JSON snapshot; `restaurant-catalog-import` upserts into the database only when `AllowDatabaseImport=true` and the connection is a **local** database. Shared project `punnhqbwgvprdjrvtwpf` is always refused.  
- No fake seed restaurants are shipped in production migrations.

## Mobile

- `/restaurants` — search area field, Limited restaurant list, Advanced ranked dishes, notes, upgrade prompt  
- Home and Profile entry points  
- Profile Premium extras advertise Advanced restaurant rankings once shipped

## Database

**No new EF migration.** Tables and Free Limited / Premium Advanced entitlements were already seeded.

## Not in this slice

- FR-034 restaurant meal-slot selection / FR-035 “three dishes” meal-plan mode (separate meal-plan restaurant mode)  
- Paid Google Places / commercial menu APIs (menus, allergens, prices) — OSM Nominatim covers name/location only  
- Invented Free daily recommendation caps  
- GPS capture or storage of precise coordinates  
- In-app Premium purchase  
- Writing restaurant rows into shared production Supabase `punnhqbwgvprdjrvtwpf` 
