namespace SmartNutrition.Planning;

/// <summary>
/// FR-033. Pure aggregation of meal ingredients into grocery lines.
/// Quantities come only from MealIngredients; nothing is invented.
/// Callers pass one row per planned serving (confirmed home slot × ingredient),
/// so a meal chosen on three days contributes its ingredients three times.
/// </summary>
public static class GroceryListAggregator
{
    public sealed record IngredientRow(
        Guid MealId,
        Guid FoodId,
        string Name,
        decimal QuantityGrams,
        string MealName = "");

    /// <summary>One selected recipe that needs this ingredient, and how many servings of it are planned.</summary>
    public sealed record UsedInMeal(Guid MealId, string MealName, int Servings);

    public sealed record AggregatedItem(
        Guid FoodId,
        string Name,
        decimal QuantityGrams,
        int MealCount,
        IReadOnlyList<UsedInMeal>? UsedIn = null);

    /// <summary>How a saved list differs from what the current confirmed choices produce.</summary>
    public sealed record Freshness(int Added, int Removed, int Changed)
    {
        public bool IsOutdated => Added + Removed + Changed > 0;
    }

    public static IReadOnlyList<AggregatedItem> Aggregate(IEnumerable<IngredientRow> rows, bool optimized)
    {
        var groups = rows
            .Where(row => row.QuantityGrams > 0 && !string.IsNullOrWhiteSpace(row.Name))
            .GroupBy(row => row.FoodId)
            .Select(group => new AggregatedItem(
                group.Key,
                group.Select(item => item.Name).First(name => !string.IsNullOrWhiteSpace(name)).Trim(),
                group.Sum(item => item.QuantityGrams),
                group.Select(item => item.MealId).Distinct().Count(),
                group
                    .GroupBy(item => item.MealId)
                    .Select(meal => new UsedInMeal(
                        meal.Key,
                        meal.Select(item => item.MealName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))?.Trim() ?? string.Empty,
                        meal.Count()))
                    .OrderByDescending(meal => meal.Servings)
                    .ThenBy(meal => meal.MealName, StringComparer.OrdinalIgnoreCase)
                    .ToList()))
            .Where(item => item.QuantityGrams > 0)
            .ToList();

        if (optimized)
        {
            // Premium Optimized: shop by how often an ingredient is used, then by amount.
            return groups
                .OrderByDescending(item => item.MealCount)
                .ThenByDescending(item => item.QuantityGrams)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return groups
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Quantity as stored on GroceryListItems (numeric(…,2)).</summary>
    public static decimal StoredQuantity(decimal grams) =>
        decimal.Round(grams, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// FR-033. Compares saved lines with the current aggregate. Lines without a
    /// FoodID are not catalog-derived and are ignored.
    /// </summary>
    public static Freshness Compare(
        IEnumerable<(Guid? FoodId, decimal QuantityGrams)> saved,
        IEnumerable<AggregatedItem> current)
    {
        var savedByFood = saved
            .Where(item => item.FoodId is not null)
            .GroupBy(item => item.FoodId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.QuantityGrams));
        var currentByFood = current.ToDictionary(item => item.FoodId, item => StoredQuantity(item.QuantityGrams));

        var added = currentByFood.Keys.Count(food => !savedByFood.ContainsKey(food));
        var removed = savedByFood.Keys.Count(food => !currentByFood.ContainsKey(food));
        var changed = currentByFood.Count(pair =>
            savedByFood.TryGetValue(pair.Key, out var grams) && grams != pair.Value);
        return new Freshness(added, removed, changed);
    }
}
