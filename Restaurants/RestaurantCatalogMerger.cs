using SmartNutrition.Data;

namespace SmartNutrition.Restaurants;

/// <summary>
/// Merges database catalog rows with OSM/file snapshots and Travel Eat menu overlays.
/// Database rows win on identity conflicts. Null/empty overlay fields never wipe richer data.
/// FR-077 Part 9F: <paramref name="exclusions"/> (retired database records) are never offered, whichever source also
/// lists them. A database dish is identified by its id or its restaurant and exact (trimmed) name, as the catalog
/// import matches it, so a snapshot or overlay copy of a database dish is not added again.
/// </summary>
public static class RestaurantCatalogMerger
{
    public static RestaurantCatalogLoadResult Merge(
        IReadOnlyList<Restaurant> databaseRestaurants,
        IReadOnlyList<RestaurantDish> databaseDishes,
        IReadOnlyDictionary<Guid, HashSet<Guid>> allergensByDish,
        RestaurantCatalogSnapshotDocument? snapshot,
        IReadOnlyList<RestaurantMenuOverlayDocument>? menuOverlays = null,
        IReadOnlyDictionary<string, Guid>? allergenNameToId = null,
        RestaurantCatalogExclusions? exclusions = null)
    {
        exclusions ??= RestaurantCatalogExclusions.None;
        var restaurants = new Dictionary<Guid, RestaurantCatalogEntry>();
        var byExternal = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var attribution = new List<string>();
        var providerNotes = new List<string>();

        foreach (var restaurant in databaseRestaurants)
        {
            restaurants[restaurant.RestaurantID] = new RestaurantCatalogEntry
            {
                RestaurantId = restaurant.RestaurantID,
                Name = restaurant.Name,
                Location = restaurant.Location,
                ExternalReference = restaurant.ExternalReference,
                HasMenu = false,
                MenuStatus = "unknown",
                Origin = "database",
            };
            IndexRestaurant(restaurant.RestaurantID, restaurant.ExternalReference, restaurant.Name, byExternal, byName);
        }

        if (snapshot is not null)
        {
            if (!string.IsNullOrWhiteSpace(snapshot.Attribution))
            {
                attribution.Add(
                    string.IsNullOrWhiteSpace(snapshot.AttributionUrl)
                        ? $"Location catalog: {snapshot.Attribution} ({snapshot.License})."
                        : $"Location catalog: {snapshot.Attribution} ({snapshot.License}) — {snapshot.AttributionUrl}");
            }

            providerNotes.AddRange(snapshot.Notes.Where(note => !string.IsNullOrWhiteSpace(note)));

            foreach (var restaurant in snapshot.Restaurants)
            {
                // A retired database restaurant stays retired even when the file snapshot still lists it.
                if (exclusions.ExcludesRestaurant(restaurant.RestaurantId, restaurant.ExternalReference))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(restaurant.ExternalReference)
                    && byExternal.TryGetValue(restaurant.ExternalReference.Trim(), out var existingId))
                {
                    _ = existingId;
                    continue;
                }

                if (restaurants.ContainsKey(restaurant.RestaurantId))
                {
                    continue;
                }

                restaurants[restaurant.RestaurantId] = new RestaurantCatalogEntry
                {
                    RestaurantId = restaurant.RestaurantId,
                    Name = restaurant.Name.Trim(),
                    Location = restaurant.Location,
                    ExternalReference = restaurant.ExternalReference,
                    SourceUrl = restaurant.SourceUrl,
                    GoogleMapsUrl = restaurant.GoogleMapsUrl,
                    Latitude = restaurant.Latitude,
                    Longitude = restaurant.Longitude,
                    Cuisine = string.IsNullOrWhiteSpace(restaurant.Cuisine) ? null : restaurant.Cuisine.Trim(),
                    HasMenu = restaurant.Dishes.Count > 0,
                    MenuStatus = restaurant.Dishes.Count > 0 ? "available" : "unavailable",
                    Origin = snapshot.Provider,
                };
                IndexRestaurant(
                    restaurant.RestaurantId,
                    restaurant.ExternalReference,
                    restaurant.Name,
                    byExternal,
                    byName);
            }
        }

        var dishes = new List<RestaurantCatalogDishEntry>();
        foreach (var dish in databaseDishes)
        {
            allergensByDish.TryGetValue(dish.DishID, out var allergens);
            dishes.Add(new RestaurantCatalogDishEntry
            {
                DishId = dish.DishID,
                RestaurantId = dish.RestaurantID,
                Name = dish.Name,
                EstimatedCalories = dish.EstimatedCalories,
                ProteinG = dish.ProteinG,
                CarbsG = dish.CarbsG,
                FatG = dish.FatG,
                Price = dish.Price,
                Currency = dish.Currency,
                AllergenIds = allergens?.ToList() ?? [],
                Provenance = "database",
                Origin = "database",
            });
        }

        var dishKeys = dishes.Select(item => item.DishId).ToHashSet();
        var databaseDishNames = dishes
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => DishNameKey(item.RestaurantId, item.Name))
            .ToHashSet(StringComparer.Ordinal);
        bool TryAddDish(RestaurantCatalogDishDocument dish, Guid restaurantId)
        {
            if (dishKeys.Contains(dish.DishId) || exclusions.ExcludesDish(dish.DishId, restaurantId, dish.Name))
            {
                return false;
            }

            // The same dish already in the database catalog (by restaurant and name): the database row wins. Two
            // same-named dishes within one file or overlay stay as they were (they keep distinct ids).
            if (!string.IsNullOrWhiteSpace(dish.Name) && databaseDishNames.Contains(DishNameKey(restaurantId, dish.Name)))
            {
                return false;
            }

            dishKeys.Add(dish.DishId);
            return true;
        }

        if (snapshot is not null)
        {
            foreach (var restaurant in snapshot.Restaurants)
            {
                var restaurantId = ResolveRestaurantId(restaurant.RestaurantId, restaurant.ExternalReference, byExternal)
                    ?? restaurant.RestaurantId;
                if (!restaurants.ContainsKey(restaurantId))
                {
                    continue;
                }

                foreach (var dish in restaurant.Dishes)
                {
                    if (TryAddDish(dish, restaurantId))
                    {
                        dishes.Add(ToDishEntry(dish, restaurantId, snapshot.Provider, allergenNameToId));
                    }
                }
            }
        }

        foreach (var overlay in menuOverlays ?? [])
        {
            providerNotes.AddRange(overlay.Notes.Where(note => !string.IsNullOrWhiteSpace(note)));
            providerNotes.AddRange(overlay.ReviewFlags.Where(note => !string.IsNullOrWhiteSpace(note)));

            // An overlay matched to a retired database restaurant is not linked to anything (and not named in notes).
            if ((overlay.MatchedRestaurantId is Guid matchedId && exclusions.RestaurantIds.Contains(matchedId))
                || (!string.IsNullOrWhiteSpace(overlay.MatchedExternalReference)
                    && exclusions.ExternalReferences.Contains(overlay.MatchedExternalReference.Trim())))
            {
                continue;
            }

            Guid? restaurantId = overlay.MatchedRestaurantId;
            if (restaurantId is null
                && !string.IsNullOrWhiteSpace(overlay.MatchedExternalReference)
                && byExternal.TryGetValue(overlay.MatchedExternalReference.Trim(), out var byRef))
            {
                restaurantId = byRef;
            }

            if (restaurantId is null
                && !string.IsNullOrWhiteSpace(overlay.MatchedRestaurantName)
                && byName.TryGetValue(overlay.MatchedRestaurantName.Trim(), out var byNm))
            {
                restaurantId = byNm;
            }

            if (restaurantId is null || !restaurants.TryGetValue(restaurantId.Value, out var restaurant))
            {
                providerNotes.Add(
                    $"Menu overlay for '{overlay.MatchedRestaurantName}' was not linked (matchStatus={overlay.MatchStatus}).");
                continue;
            }

            restaurants[restaurantId.Value] = restaurant with
            {
                HasMenu = overlay.Dishes.Count > 0,
                MenuStatus = overlay.Dishes.Count > 0 ? "available" : "unavailable",
                GoogleMapsUrl = Prefer(restaurant.GoogleMapsUrl, overlay.ResolvedPlaceUrl ?? overlay.GoogleMapsUrl),
                Latitude = restaurant.Latitude ?? overlay.Latitude,
                Longitude = restaurant.Longitude ?? overlay.Longitude,
                Location = PreferRicher(restaurant.Location, overlay.Location),
            };

            foreach (var dish in overlay.Dishes)
            {
                if (TryAddDish(dish, restaurantId.Value))
                {
                    dishes.Add(ToDishEntry(dish, restaurantId.Value, overlay.Provider, allergenNameToId));
                }
            }
        }

        // Refresh HasMenu from final dish set.
        var dishRestaurantIds = dishes.Select(item => item.RestaurantId).ToHashSet();
        foreach (var id in restaurants.Keys.ToList())
        {
            var current = restaurants[id];
            var hasMenu = dishRestaurantIds.Contains(id);
            restaurants[id] = current with
            {
                HasMenu = hasMenu,
                MenuStatus = hasMenu ? "available" : "unavailable",
            };
        }

        return new RestaurantCatalogLoadResult
        {
            Restaurants = restaurants.Values.ToList(),
            Dishes = dishes,
            AttributionNotes = attribution,
            ProviderNotes = providerNotes.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        };
    }

    /// <summary>One dish per restaurant and exact name (trimmed, case-sensitive), as the catalog import matches it.</summary>
    public static string DishNameKey(Guid restaurantId, string name) => $"{restaurantId:N}|{name.Trim()}";

    private static RestaurantCatalogDishEntry ToDishEntry(
        RestaurantCatalogDishDocument dish,
        Guid restaurantId,
        string origin,
        IReadOnlyDictionary<string, Guid>? allergenNameToId)
    {
        var estimates = dish.AllergenEstimates.ToList();
        // FR-035 / FR-037. Allergens recorded only on an ingredient still exclude the dish.
        estimates.AddRange(dish.Ingredients.SelectMany(ingredient => ingredient.Allergens));
        foreach (var name in dish.AllergenNames)
        {
            estimates.Add(new RestaurantCatalogAllergenDocument
            {
                Name = name,
                MappedCatalogAllergenName = TravelEatMenuNormalizer.MapAllergenName(name) ?? name,
                Confidence = "high",
                Provenance = "Unknown",
            });
        }

        // Dish-level + ingredient-rolled estimates can repeat the same allergen; keep one
        // label with the strongest confidence. Ingredient.Allergens on each ingredient stay intact.
        estimates = TravelEatMenuNormalizer.MergeAllergenDocuments(estimates);

        var allergenIds = new List<Guid>();
        if (allergenNameToId is not null)
        {
            foreach (var estimate in estimates)
            {
                var key = estimate.MappedCatalogAllergenName ?? estimate.Name;
                if (!string.IsNullOrWhiteSpace(key) && allergenNameToId.TryGetValue(key, out var id))
                {
                    allergenIds.Add(id);
                }
            }
        }

        var (price, currency) = ResolvePrice(dish);

        return new RestaurantCatalogDishEntry
        {
            DishId = dish.DishId,
            RestaurantId = restaurantId,
            Name = dish.Name,
            DisplayName = dish.DisplayName,
            Description = dish.Description,
            EstimatedCalories = dish.EstimatedCalories ?? Midpoint(dish.CaloriesRange),
            ProteinG = dish.ProteinG ?? Midpoint(dish.ProteinRange),
            CarbsG = dish.CarbsG ?? Midpoint(dish.CarbsRange),
            FatG = dish.FatG ?? Midpoint(dish.FatRange),
            CaloriesRange = dish.CaloriesRange,
            ProteinRange = dish.ProteinRange,
            FatRange = dish.FatRange,
            CarbsRange = dish.CarbsRange,
            ServingSizeRange = dish.ServingSizeGrams,
            Price = price,
            Currency = currency,
            PriceRaw = string.IsNullOrWhiteSpace(dish.PriceRaw) ? null : dish.PriceRaw.Trim(),
            DietaryType = dish.DietaryType,
            Ingredients = dish.Ingredients,
            AllergenEstimates = estimates,
            AllergenIds = allergenIds.Distinct().ToList(),
            MenuPhotoUrls = dish.MenuPhotoUrls,
            Language = dish.Language,
            Provenance = dish.Provenance ?? origin,
            Origin = origin,
        };
    }

    /// <summary>
    /// Prefer re-parsing <see cref="RestaurantCatalogDishDocument.PriceRaw"/> so older overlays
    /// with mis-parsed thousands separators recover without rewriting menu JSON files.
    /// </summary>
    private static (decimal? Price, string? Currency) ResolvePrice(RestaurantCatalogDishDocument dish)
    {
        if (!string.IsNullOrWhiteSpace(dish.PriceRaw))
        {
            var (amount, currency) = TravelEatMenuNormalizer.ParsePrice(dish.PriceRaw);
            if (amount is not null && currency is not null)
            {
                return (amount, currency);
            }
        }

        return (dish.Price, dish.Currency);
    }

    private static decimal? Midpoint(RestaurantCatalogNutritionRangeDocument? range)
    {
        if (range?.Min is decimal min && range.Max is decimal max)
        {
            return (min + max) / 2m;
        }

        return range?.Min ?? range?.Max;
    }

    private static void IndexRestaurant(
        Guid id,
        string? externalReference,
        string name,
        Dictionary<string, Guid> byExternal,
        Dictionary<string, Guid> byName)
    {
        if (!string.IsNullOrWhiteSpace(externalReference))
        {
            byExternal[externalReference.Trim()] = id;
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            byName[name.Trim()] = id;
        }
    }

    private static Guid? ResolveRestaurantId(
        Guid restaurantId,
        string? externalReference,
        Dictionary<string, Guid> byExternal)
    {
        if (!string.IsNullOrWhiteSpace(externalReference)
            && byExternal.TryGetValue(externalReference.Trim(), out var mapped))
        {
            return mapped;
        }

        return restaurantId;
    }

    private static string? Prefer(string? existing, string? incoming) =>
        string.IsNullOrWhiteSpace(existing) ? incoming : existing;

    private static string? PreferRicher(string? existing, string? incoming)
    {
        if (string.IsNullOrWhiteSpace(existing))
        {
            return incoming;
        }

        if (string.IsNullOrWhiteSpace(incoming))
        {
            return existing;
        }

        return incoming.Length >= existing.Length ? incoming : existing;
    }
}
