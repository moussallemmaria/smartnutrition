namespace SmartNutrition.Planning;

/// <summary>
/// FR-033. Pure aggregation of meal ingredients into grocery lines.
/// Quantities come only from MealIngredients; nothing is invented.
/// </summary>
public static class GroceryListAggregator
{
    public sealed record IngredientRow(Guid MealId, Guid FoodId, string Name, decimal QuantityGrams);

    public sealed record AggregatedItem(
        Guid FoodId,
        string Name,
        decimal QuantityGrams,
        int MealCount);

    public static IReadOnlyList<AggregatedItem> Aggregate(IEnumerable<IngredientRow> rows, bool optimized)
    {
        var groups = rows
            .Where(row => row.QuantityGrams > 0 && !string.IsNullOrWhiteSpace(row.Name))
            .GroupBy(row => row.FoodId)
            .Select(group => new AggregatedItem(
                group.Key,
                group.Select(item => item.Name).First(name => !string.IsNullOrWhiteSpace(name)).Trim(),
                group.Sum(item => item.QuantityGrams),
                group.Select(item => item.MealId).Distinct().Count()))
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
}
