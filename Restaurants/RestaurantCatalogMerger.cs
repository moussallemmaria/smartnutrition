using SmartNutrition.Data;

namespace SmartNutrition.Restaurants;

/// <summary>
/// Merges database catalog rows with an optional provider/file snapshot.
/// Database rows win on conflicts. Missing/null snapshot dish fields never overwrite
/// richer verified values (file overlays are additive for Development).
/// </summary>
public static class RestaurantCatalogMerger
{
    public static RestaurantCatalogLoadResult Merge(
        IReadOnlyList<Restaurant> databaseRestaurants,
        IReadOnlyList<RestaurantDish> databaseDishes,
        IReadOnlyDictionary<Guid, HashSet<Guid>> allergensByDish,
        RestaurantCatalogSnapshotDocument? snapshot)
    {
        var restaurants = new Dictionary<Guid, RestaurantCatalogEntry>();
        var byExternal = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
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
                Origin = "database",
            };
            if (!string.IsNullOrWhiteSpace(restaurant.ExternalReference))
            {
                byExternal[restaurant.ExternalReference.Trim()] = restaurant.RestaurantID;
            }
        }

        if (snapshot is not null)
        {
            if (!string.IsNullOrWhiteSpace(snapshot.Attribution))
            {
                attribution.Add(
                    string.IsNullOrWhiteSpace(snapshot.AttributionUrl)
                        ? $"Catalog overlay: {snapshot.Attribution} ({snapshot.License})."
                        : $"Catalog overlay: {snapshot.Attribution} ({snapshot.License}) — {snapshot.AttributionUrl}");
            }

            providerNotes.AddRange(snapshot.Notes.Where(note => !string.IsNullOrWhiteSpace(note)));

            foreach (var restaurant in snapshot.Restaurants)
            {
                if (!string.IsNullOrWhiteSpace(restaurant.ExternalReference)
                    && byExternal.TryGetValue(restaurant.ExternalReference.Trim(), out var existingId))
                {
                    // Keep database row; do not replace verified identity/location from lower-detail overlay.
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
                    Origin = snapshot.Provider,
                };
                if (!string.IsNullOrWhiteSpace(restaurant.ExternalReference))
                {
                    byExternal[restaurant.ExternalReference.Trim()] = restaurant.RestaurantId;
                }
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
                Origin = "database",
            });
        }

        var dishIds = dishes.Select(item => item.DishId).ToHashSet();
        if (snapshot is not null)
        {
            foreach (var restaurant in snapshot.Restaurants)
            {
                if (!restaurants.ContainsKey(restaurant.RestaurantId)
                    && (string.IsNullOrWhiteSpace(restaurant.ExternalReference)
                        || !byExternal.ContainsKey(restaurant.ExternalReference.Trim())))
                {
                    continue;
                }

                var restaurantId = restaurant.RestaurantId;
                if (!string.IsNullOrWhiteSpace(restaurant.ExternalReference)
                    && byExternal.TryGetValue(restaurant.ExternalReference.Trim(), out var mapped))
                {
                    restaurantId = mapped;
                }

                foreach (var dish in restaurant.Dishes)
                {
                    if (dishIds.Contains(dish.DishId))
                    {
                        // Prefer existing verified dish; never overwrite with snapshot duplicate id.
                        continue;
                    }

                    dishes.Add(new RestaurantCatalogDishEntry
                    {
                        DishId = dish.DishId,
                        RestaurantId = restaurantId,
                        Name = dish.Name.Trim(),
                        EstimatedCalories = dish.EstimatedCalories,
                        ProteinG = dish.ProteinG,
                        CarbsG = dish.CarbsG,
                        FatG = dish.FatG,
                        Price = dish.Price,
                        Currency = dish.Currency,
                        AllergenIds = [],
                        Origin = snapshot.Provider,
                    });
                    dishIds.Add(dish.DishId);
                }
            }
        }

        return new RestaurantCatalogLoadResult
        {
            Restaurants = restaurants.Values.ToList(),
            Dishes = dishes,
            AttributionNotes = attribution,
            ProviderNotes = providerNotes,
        };
    }
}
