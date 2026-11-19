# Travel Eat menu overlays (FR-027)

Menus are **not** stored in the shared Supabase project. Development loads JSON overlays from this folder and merges them onto the OpenStreetMap restaurant snapshot.

OpenStreetMap supplies names/locations only. Travel Eat / Apify supplies dish rows after you import an **existing** dataset or run.

## Secure configuration (do not paste tokens into chat)

```bash
# Token must look like apify_api_... (from Apify Console → Settings → API & Integrations).
# Prefer a quoted argument. Avoid Read-Host -AsSecureString if paste truncates to garbage/control chars.
dotnet user-secrets set "Apify:ApiToken" "apify_api_..." --project SmartNutrition.csproj
dotnet user-secrets set "Apify:ActorId" "traveleat/google-maps-menu-scraper-managed" --project SmartNutrition.csproj
```

Verify without printing the secret: `dotnet user-secrets list --project SmartNutrition.csproj` should show `Apify:ApiToken = apify_api_...` with a long value (not 1–2 characters).

Optional:

```bash
dotnet user-secrets set "Apify:AllowStartActorRun" "false" --project SmartNutrition.csproj
```

## Import existing Barbar / Liza datasets without paying again

Use the dataset ID or run ID from your Apify Console (Storage → Datasets / Actor runs).

```bash
# Barbar Hamra (English test)
dotnet run --project SmartNutrition.csproj --no-launch-profile -- restaurant-menu-import-dataset --datasetId <BARBAR_DATASET_ID> --match "Barbar" --language en

# Liza Beirut (Arabic test)
dotnet run --project SmartNutrition.csproj --no-launch-profile -- restaurant-menu-import-run --runId <LIZA_RUN_ID> --match "Liza Restaurant" --language ar
```

Or import a downloaded JSON array of Actor items:

```bash
dotnet run --project SmartNutrition.csproj --no-launch-profile -- restaurant-menu-import-file path\to\export.json --match "Barbar" --language en
```

Overlays are written here as `barbar.json`, `liza-restaurant.json`, etc. Restart the API after import.

## Paid future sync (explicit only)

```bash
dotnet user-secrets set "Apify:AllowStartActorRun" "true" --project SmartNutrition.csproj
dotnet run --project SmartNutrition.csproj --no-launch-profile -- restaurant-menu-start-run --placeUrl "https://maps.app.goo.gl/..." --language en --confirm-paid-run
```

Then import the resulting run with `restaurant-menu-import-run`. Opening the mobile Restaurants screen never starts paid runs.

## Matching and Resolved URL = 0%

If Travel Eat leaves `resolvedPlaceUrl` empty, the overlay is still written but flagged `review-required`. Confirm the OSM restaurant match before trusting Google Maps identity.

## Production database

Shared project `punnhqbwgvprdjrvtwpf` is never written by these commands.
