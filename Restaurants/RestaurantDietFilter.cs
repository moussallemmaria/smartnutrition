namespace SmartNutrition.Restaurants;

/// <summary>
/// FR-034 / FR-039. Matches a menu dish's dietary type against the user's recorded
/// dietary preferences. Only preferences that a menu dietary type can prove are
/// applied (Vegetarian, Vegan, Pescatarian); other preferences are not filtered here.
/// Conservative: when a filterable preference is recorded, a dish with an unknown
/// or "Other" dietary type is excluded.
/// </summary>
public static class RestaurantDietFilter
{
    // Menu sources spell it "Pescetarian"; the profile lookup uses "Pescatarian".
    private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Vegan"] = ["Vegan"],
        ["Vegetarian"] = ["Vegetarian", "Vegan"],
        ["Pescatarian"] = ["Pescatarian", "Pescetarian", "Vegetarian", "Vegan"],
    };

    public static IReadOnlyList<string> FilterablePreferences(IEnumerable<string> preferenceNames) =>
        preferenceNames
            .Select(name => name?.Trim() ?? string.Empty)
            .Where(Allowed.ContainsKey)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static bool Allows(string? dishDietaryType, IReadOnlyList<string> filterablePreferences)
    {
        if (filterablePreferences.Count == 0)
        {
            return true;
        }

        var type = dishDietaryType?.Trim();
        if (string.IsNullOrEmpty(type))
        {
            return false;
        }

        // Every recorded preference must be satisfied (Vegan + Vegetarian → Vegan only).
        return filterablePreferences.All(preference =>
            Allowed[preference].Contains(type, StringComparer.OrdinalIgnoreCase));
    }
}
