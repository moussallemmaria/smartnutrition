namespace SmartNutrition.Restaurants;

/// <summary>
/// FR-035. Ranks restaurant dishes for one meal of the plan by closeness to that meal's
/// calorie and macronutrient share, with a bonus for the user's cuisine preferences.
/// Pure: no I/O. Filtering (allergens, dislikes, diet, budget) happens before this.
/// </summary>
public static class RestaurantMealScorer
{
    public sealed record MealTargets(decimal? Calories, decimal? ProteinG, decimal? CarbsG, decimal? FatG);

    public sealed record ScoredDish(
        RestaurantCatalogEntry Restaurant,
        RestaurantCatalogDishEntry Dish,
        decimal Score,
        IReadOnlyList<string> Reasons,
        IReadOnlyList<string> Missing,
        string? MatchedCuisine);

    // Calories lead; macros refine; cuisine only breaks near-ties between similar dishes.
    private const decimal CalorieWeight = 100m;
    private const decimal ProteinWeight = 40m;
    private const decimal CarbWeight = 15m;
    private const decimal FatWeight = 15m;
    private const decimal CuisineBonus = 20m;
    private const decimal NearShare = 0.25m;

    // User cuisine names (ProfileLookupSeed) → OpenStreetMap cuisine tag values.
    private static readonly Dictionary<string, string[]> CuisineTags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Lebanese"] = ["lebanese", "shami"],
        ["Middle Eastern"] = ["middle_eastern", "arab", "arabic", "kebab", "shawarma", "falafel", "lebanese", "syrian", "shami"],
        ["Mediterranean"] = ["mediterranean"],
        ["Armenian"] = ["armenian"],
        ["Turkish"] = ["turkish", "kebab"],
        ["Greek"] = ["greek"],
        ["Italian"] = ["italian", "pizza", "pasta"],
        ["French"] = ["french"],
        ["American"] = ["american", "burger", "diner"],
        ["Mexican"] = ["mexican", "tex-mex"],
        ["Indian"] = ["indian"],
        ["Chinese"] = ["chinese"],
        ["Japanese"] = ["japanese", "sushi", "ramen"],
        ["Thai"] = ["thai"],
        ["Korean"] = ["korean"],
    };

    public static IReadOnlyList<ScoredDish> Rank(
        IEnumerable<(RestaurantCatalogEntry Restaurant, RestaurantCatalogDishEntry Dish)> dishes,
        MealTargets targets,
        IReadOnlyList<string> cuisinePreferences)
    {
        return dishes
            .Select(item => Score(item.Restaurant, item.Dish, targets, cuisinePreferences))
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Dish.DisplayName ?? item.Dish.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The first preferred cuisine the restaurant's tags show, or null.</summary>
    public static string? MatchCuisine(string? restaurantCuisine, IReadOnlyList<string> cuisinePreferences)
    {
        if (string.IsNullOrWhiteSpace(restaurantCuisine) || cuisinePreferences.Count == 0)
        {
            return null;
        }

        var tags = restaurantCuisine
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(tag => tag.ToLowerInvariant().Replace(' ', '_'))
            .ToHashSet();
        foreach (var preference in cuisinePreferences)
        {
            var name = preference.Trim();
            var wanted = CuisineTags.TryGetValue(name, out var mapped)
                ? mapped
                : [name.ToLowerInvariant().Replace(' ', '_')];
            if (wanted.Any(tags.Contains))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>1 at the target, falling linearly to 0 at twice (or zero) the target.</summary>
    public static decimal Closeness(decimal value, decimal target) =>
        target <= 0 ? 0m : Math.Max(0m, 1m - Math.Abs(value - target) / target);

    private static ScoredDish Score(
        RestaurantCatalogEntry restaurant,
        RestaurantCatalogDishEntry dish,
        MealTargets targets,
        IReadOnlyList<string> cuisinePreferences)
    {
        var reasons = new List<string>();
        var missing = new List<string>();
        var score = 0m;

        if (dish.EstimatedCalories is decimal calories && targets.Calories is decimal calorieTarget && calorieTarget > 0)
        {
            score += Closeness(calories, calorieTarget) * CalorieWeight;
            reasons.Add(Math.Abs(calories - calorieTarget) <= calorieTarget * NearShare
                ? "Calories are close to this meal's share of your daily target."
                : "Calories are farther from this meal's share of your daily target than closer options.");
        }
        else if (dish.EstimatedCalories is null)
        {
            missing.Add("Dish calories are not recorded.");
        }

        if (dish.ProteinG is decimal protein && targets.ProteinG is decimal proteinTarget && proteinTarget > 0)
        {
            score += Closeness(protein, proteinTarget) * ProteinWeight;
            if (Math.Abs(protein - proteinTarget) <= proteinTarget * NearShare)
            {
                reasons.Add("Protein is close to this meal's share of your protein target.");
            }
        }

        if (dish.CarbsG is decimal carbs && targets.CarbsG is decimal carbTarget)
        {
            score += Closeness(carbs, carbTarget) * CarbWeight;
        }

        if (dish.FatG is decimal fat && targets.FatG is decimal fatTarget)
        {
            score += Closeness(fat, fatTarget) * FatWeight;
        }

        if (dish.ProteinG is null && dish.CarbsG is null && dish.FatG is null)
        {
            missing.Add("Macronutrients are not recorded for this dish.");
        }

        if (dish.CaloriesRange?.Raw is not null)
        {
            missing.Add("Calories and macros are midpoints of AI-estimated ranges, not laboratory measurements.");
        }

        var cuisine = MatchCuisine(restaurant.Cuisine, cuisinePreferences);
        if (cuisine is not null)
        {
            score += CuisineBonus;
            reasons.Add($"Matches your {cuisine} cuisine preference.");
        }

        return new ScoredDish(restaurant, dish, score, reasons, missing, cuisine);
    }
}
