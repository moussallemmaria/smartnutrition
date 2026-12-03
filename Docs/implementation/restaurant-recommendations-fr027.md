# FR-027 Restaurant Recommendations

Personalized restaurant recommendations for the authenticated JWT subject from catalog `Restaurants` / `RestaurantDishes` / `DishAllergens`, optional OpenStreetMap Development overlays, and optional Travel Eat / Apify menu overlays, combined with the caller’s nutrition assessment, allergens, food dislikes (`FoodDislikeResolver`), and budget fields. Free users receive **Limited** recommendations; Premium users receive **Advanced** ranked dishes via `PlanAccess` / `PlanEntitlements.RestaurantRecommendations`.

## SRS mapping

| Requirement | Behavior |
|---|---|
| FR-027 | Free → Limited restaurants; Premium → Advanced ranked dishes using nutritional requirements, restrictions, preferences, and budget when recorded |
| FR-037 | Dishes with catalog allergen links **or** AI-estimated allergens mapped to the user’s allergens are excluded (conservative) |
| BR-003 | Structured + note dislikes exclude matching **dish names and ingredient names** (olive vs olive oil preserved) |
| BR Free/Premium | Active Premium → Advanced; expired/cancelled/inactive → Free Limited |

No invented Free numeric usage caps. `UsageLimit` stays null until the SRS defines one.

## Completed in this implementation

- Limited / Advanced PlanAccess enforcement (backend, not UI-only)
- OSM Beirut discovery snapshot + visible © OpenStreetMap attribution + copyright link
- Travel Eat / Apify menu provider (`IRestaurantMenuProvider`) with dataset/run import and gated paid start
- Local menu overlays under `Data/RestaurantCatalog/menus/` (shared production DB never written)
- Name + location search, restaurant details, Google Maps open action
- AI estimate warnings; nutrition ranges preserved; allergen confidence preserved
- Free/Premium recommendation reasons and honest empty/menu-unavailable states
- Automated backend + frontend tests for provider, import, UI helpers

## Limited vs Advanced

**Limited (Free)**  
- Lists restaurants with compatible dishes after filters.  
- Lists restaurants with **no imported menu** separately (`menuStatus=unavailable`) — not labeled as “0 compatible dishes”.  
- No ranked dish list.

**Advanced (Premium)**  
- Ranked dishes with optional calorie-range midpoint scoring (labeled as estimates) and budget flags only when currencies match.  
- Ingredient/allergen/nutrition provenance called out as AI estimates when from Travel Eat.

## Endpoints

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/account/restaurant-recommendations/access` | Plan + Limited/Advanced |
| POST | `/api/account/restaurant-recommendations/recommend` | Recommend (`locationQuery`, `nameQuery`) |
| GET | `/api/account/restaurant-recommendations/restaurants/{id}` | Restaurant detail for JWT user |

## Travel Eat / Apify architecture

```
Apify dataset/run (existing) ──► ApifyTravelEatMenuProvider
        │
        ▼
TravelEatMenuNormalizer ──► RestaurantMenuImportService
        │
        ▼
Data/RestaurantCatalog/menus/*.json  (Development overlay)
        │
        ▼
CompositeRestaurantCatalogSource + RestaurantCatalogMerger
        │
        ▼
RestaurantRecommendationService ──► mobile /restaurants
```

- Actor id (config): `Apify:ActorId` = `traveleat/google-maps-menu-scraper-managed`
- Opening Restaurants **never** starts paid runs.
- Paid start requires `Apify:AllowStartActorRun=true` **and** CLI `--confirm-paid-run`.

### Secure configuration (local only)

```bash
dotnet user-secrets set "Apify:ApiToken" "<token>" --project SmartNutrition.csproj
dotnet user-secrets set "Apify:ActorId" "traveleat/google-maps-menu-scraper-managed" --project SmartNutrition.csproj
```

Do not put tokens in Expo / `EXPO_PUBLIC_*` / source control / logs / API responses.

### Import Barbar / Liza without re-paying

```bash
dotnet run --project SmartNutrition.csproj --no-launch-profile -- restaurant-menu-import-dataset --datasetId <ID> --match "Barbar" --language en
dotnet run --project SmartNutrition.csproj --no-launch-profile -- restaurant-menu-import-run --runId <ID> --match "Liza Restaurant" --language ar
dotnet run --project SmartNutrition.csproj --no-launch-profile -- restaurant-menu-import-file export.json --match "Barbar"
```

See `Data/RestaurantCatalog/menus/README.md`.

## Data provenance

| Kind | Handling |
|---|---|
| OSM name/location | Licensed ODbL; attributed in UI |
| Travel Eat dish/price text | Provider-extracted from menu photos |
| Ingredients / allergens / nutrition | AI estimates; confidence kept; never “confirmed safe” from missing flags |
| Missing fields | Remain unknown |

## Database

Shared Supabase `punnhqbwgvprdjrvtwpf` is **not** modified by menu import. Development uses file overlays. A future isolated-DB migration for rich dish columns is optional and must not be applied to the shared project without explicit approval (`DatabaseMigrationRunner.TargetMigration` remains unchanged).

## Tests

```bash
dotnet test SmartNutrition.Tests/SmartNutrition.Tests.csproj
npm test
dotnet build SmartNutrition.csproj -c Release
```

## Manual iPhone verification still required

1. Import Barbar/Liza overlays with your Apify dataset/run IDs.  
2. Restart API (5227) + proxy (5228) + reload Expo Go.
3. Search name/area, open Google Maps, confirm OSM attribution, Free vs Premium, AI warning, Arabic RTL where present.
4. For Premium Advanced on a dedicated test account without writing Supabase: use the Development-only PlanAccess allowlist (`DevelopmentPremium` user secrets). See `plan-access-fr018-fr022.md`.

## Not claimed without your credentials

- Live import of the two paid test datasets (IDs live in your Apify account).  
- Physical-device pass/fail until you run the steps above.
