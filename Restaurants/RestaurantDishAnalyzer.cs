using SmartNutrition.Models.Restaurants;

namespace SmartNutrition.Restaurants;

/// <summary>
/// FR-036. Nutrition analysis of one menu item against one meal's share of the
/// user's daily targets. Pure: no I/O. Available on Free and Premium; it is
/// information about a dish, not a ranking.
/// </summary>
public static class RestaurantDishAnalyzer
{
    public static class Fits
    {
        public const string Good = "GoodFit";
        public const string Light = "Light";
        public const string Heavy = "Heavy";
        public const string Unknown = "Unknown";
    }

    // Within ±25% of the meal's calorie share counts as a good fit.
    private const decimal Band = 0.25m;

    public static DishAnalysisDto Analyze(RestaurantCatalogDishEntry dish, RestaurantMealScorer.MealTargets targets)
    {
        var isEstimate = dish.CaloriesRange?.Raw is not null
            || string.Equals(dish.Provenance, "AiEstimated", StringComparison.OrdinalIgnoreCase)
            || string.Equals(dish.Origin, "traveleat-apify", StringComparison.OrdinalIgnoreCase);

        var missing = new List<string>();
        if (dish.ProteinG is null) missing.Add("protein");
        if (dish.CarbsG is null) missing.Add("carbohydrates");
        if (dish.FatG is null) missing.Add("fat");

        var fit = Fits.Unknown;
        string? caloriesNote = null;
        if (dish.EstimatedCalories is decimal calories && targets.Calories is decimal target && target > 0)
        {
            fit = calories < target * (1 - Band) ? Fits.Light
                : calories > target * (1 + Band) ? Fits.Heavy
                : Fits.Good;
            caloriesNote = $"{calories:0} kcal vs about {target:0} kcal for one meal";
        }
        else if (dish.EstimatedCalories is decimal onlyCalories)
        {
            caloriesNote = $"{onlyCalories:0} kcal; no meal target is available to compare";
        }

        string? proteinNote = null;
        if (dish.ProteinG is decimal protein && targets.ProteinG is decimal proteinTarget && proteinTarget > 0)
        {
            proteinNote = $"{protein:0} g protein vs about {proteinTarget:0} g for one meal";
        }

        return new DishAnalysisDto
        {
            Fit = fit,
            Summary = Summary(fit),
            MealCalorieTarget = targets.Calories,
            MealProteinTargetG = targets.ProteinG,
            CaloriesNote = caloriesNote,
            ProteinNote = proteinNote,
            IsEstimate = isEstimate,
            MissingMacros = missing,
        };
    }

    private static string Summary(string fit) => fit switch
    {
        Fits.Good => "Calories fit one meal of your plan.",
        Fits.Light => "Light for one meal; you may need a side or snack.",
        Fits.Heavy => "Heavy for one meal; consider sharing or a lighter rest of day.",
        _ => "Calories are not recorded, so fit can't be judged.",
    };
}
