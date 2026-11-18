namespace SmartNutrition.Restaurants;

public static class RestaurantCatalogValidator
{
    public static RestaurantCatalogValidationResult Validate(RestaurantCatalogSnapshotDocument? document)
    {
        var errors = new List<string>();
        if (document is null)
        {
            return new RestaurantCatalogValidationResult { IsValid = false, Errors = ["Snapshot document is null."] };
        }

        if (document.SchemaVersion < 1)
        {
            errors.Add("schemaVersion must be >= 1.");
        }

        if (string.IsNullOrWhiteSpace(document.Provider))
        {
            errors.Add("provider is required.");
        }

        if (string.IsNullOrWhiteSpace(document.License))
        {
            errors.Add("license is required.");
        }

        if (string.IsNullOrWhiteSpace(document.Attribution))
        {
            errors.Add("attribution is required.");
        }

        var restaurantIds = new HashSet<Guid>();
        var externalRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dishIds = new HashSet<Guid>();

        foreach (var restaurant in document.Restaurants)
        {
            if (restaurant.RestaurantId == Guid.Empty)
            {
                errors.Add("restaurantId must be a non-empty GUID.");
            }
            else if (!restaurantIds.Add(restaurant.RestaurantId))
            {
                errors.Add($"Duplicate restaurantId {restaurant.RestaurantId}.");
            }

            if (string.IsNullOrWhiteSpace(restaurant.Name))
            {
                errors.Add($"Restaurant {restaurant.RestaurantId} is missing name.");
            }

            if (string.IsNullOrWhiteSpace(restaurant.ExternalReference))
            {
                errors.Add($"Restaurant {restaurant.RestaurantId} is missing externalReference.");
            }
            else if (!externalRefs.Add(restaurant.ExternalReference.Trim()))
            {
                errors.Add($"Duplicate externalReference '{restaurant.ExternalReference}'.");
            }

            foreach (var dish in restaurant.Dishes)
            {
                if (dish.DishId == Guid.Empty)
                {
                    errors.Add($"Dish under {restaurant.Name} is missing dishId.");
                }
                else if (!dishIds.Add(dish.DishId))
                {
                    errors.Add($"Duplicate dishId {dish.DishId}.");
                }

                if (string.IsNullOrWhiteSpace(dish.Name))
                {
                    errors.Add($"Dish {dish.DishId} is missing name.");
                }

                if (dish.Price is not null && string.IsNullOrWhiteSpace(dish.Currency))
                {
                    errors.Add($"Dish {dish.DishId} has price without currency.");
                }

                if (dish.Currency is not null && dish.Price is null)
                {
                    errors.Add($"Dish {dish.DishId} has currency without price.");
                }

                if (dish.EstimatedCalories is < 0
                    || dish.ProteinG is < 0
                    || dish.CarbsG is < 0
                    || dish.FatG is < 0
                    || dish.Price is < 0)
                {
                    errors.Add($"Dish {dish.DishId} has a negative numeric value.");
                }
            }
        }

        return new RestaurantCatalogValidationResult
        {
            IsValid = errors.Count == 0,
            Errors = errors,
        };
    }
}
