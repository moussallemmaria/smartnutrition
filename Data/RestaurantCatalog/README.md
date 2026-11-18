# Restaurant catalog (FR-027)

## Why Development uses a file snapshot

`ConnectionStrings:DefaultConnection` currently targets the shared Supabase project `punnhqbwgvprdjrvtwpf`. That project must **not** receive restaurant catalog imports.

Development therefore loads `beirut-osm-snapshot.json` in-memory (`RestaurantCatalog:UseFileSnapshot=true`) and merges it with any database rows.

## Source

- **Provider:** OpenStreetMap via Nominatim (`openstreetmap-nominatim`)
- **License:** ODbL 1.0 — © OpenStreetMap contributors  
  https://www.openstreetmap.org/copyright
- **Fields available:** restaurant name, location text, OSM id / URL, optional cuisine tag, coordinates
- **Fields not available from this source:** menus, ingredients, allergens, macronutrients, prices

Do not invent dish rows to fill those gaps.

## Commands

```bash
# Refresh the JSON snapshot from Nominatim (does not write the database)
dotnet run --project SmartNutrition.csproj -- restaurant-catalog-refresh Beirut Data/RestaurantCatalog/beirut-osm-snapshot.json

# Import into the database — refused for shared production; requires a local/isolated DB + AllowDatabaseImport=true
dotnet run --project SmartNutrition.csproj -- restaurant-catalog-import
```

## Safe database import setup

1. Point `DefaultConnection` at local Postgres (`Host=localhost`) or a genuinely isolated non-production project.
2. Set `RestaurantCatalog:AllowDatabaseImport=true`.
3. Confirm the project ref is **not** `punnhqbwgvprdjrvtwpf`.
4. Run `restaurant-catalog-import`.
