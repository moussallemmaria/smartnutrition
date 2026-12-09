namespace SmartNutrition.Planning;

/// <summary>
/// FR-051 Future Planning. What the previous planning period recorded, and how it
/// shapes the next plan. Pure: no I/O. Nutrition targets still come from the
/// assessment (FR-009); this never invents calorie or water numbers.
/// </summary>
public static class NextPlanHistory
{
    public sealed record PeriodSummary(
        int CompletedMeals,
        int SkippedMeals,
        int CompletedDrinks,
        int SkippedDrinks,
        int WaterLoggedMl,
        int WaterTargetMl,
        int Workouts,
        int Steps,
        decimal? FirstWeightKg,
        decimal? LastWeightKg,
        decimal? ProfileWeightKg);

    public sealed record Outcome(IReadOnlyList<string> Reasons, IReadOnlyList<string> Suggestions, bool EmphasizeProtein);

    // Three or more workouts in a period is a clear training pattern.
    public const int ProteinEmphasisWorkouts = 3;

    // Below half of the period's water target is worth flagging.
    private const decimal LowWaterShare = 0.5m;

    // A logged weight this far from the profile weight should refresh the targets.
    private const decimal WeightChangeKg = 1m;

    public static Outcome Describe(PeriodSummary summary, bool isAdvanced)
    {
        var reasons = new List<string>();
        var suggestions = new List<string>();

        if (summary.CompletedMeals + summary.SkippedMeals > 0)
        {
            reasons.Add($"Using your meal history: {summary.CompletedMeals} completed, {summary.SkippedMeals} skipped. Meals you completed are favored and meals you skipped are offered less.");
        }

        if (summary.CompletedDrinks + summary.SkippedDrinks > 0)
        {
            reasons.Add($"Using your drink history: {summary.CompletedDrinks} completed, {summary.SkippedDrinks} skipped.");
        }

        if (summary.WaterTargetMl > 0)
        {
            var share = (decimal)summary.WaterLoggedMl / summary.WaterTargetMl;
            reasons.Add($"You logged {summary.WaterLoggedMl} ml of water against a {summary.WaterTargetMl} ml target last period.");
            if (share < LowWaterShare)
            {
                suggestions.Add("You logged less than half of your water target. Water reminders in Profile can help.");
            }
        }

        if (summary.Workouts > 0 || summary.Steps > 0)
        {
            reasons.Add($"Including your activity: {summary.Workouts} workout(s) and {summary.Steps} recorded steps.");
        }

        var emphasizeProtein = isAdvanced && summary.Workouts >= ProteinEmphasisWorkouts;
        if (emphasizeProtein)
        {
            reasons.Add("You trained regularly, so higher-protein options are favored.");
        }

        if (summary.Workouts >= ProteinEmphasisWorkouts)
        {
            suggestions.Add("If you are training more than your profile's activity level says, update it so your targets follow.");
        }

        if (summary.FirstWeightKg is decimal first && summary.LastWeightKg is decimal last && first != last)
        {
            reasons.Add($"Your recorded weight went from {first:0.#} kg to {last:0.#} kg last period.");
        }

        if (summary.LastWeightKg is decimal latest
            && summary.ProfileWeightKg is decimal profile
            && Math.Abs(latest - profile) >= WeightChangeKg)
        {
            suggestions.Add($"Your latest logged weight ({latest:0.#} kg) differs from your profile ({profile:0.#} kg). Update your profile so your targets follow.");
        }

        return new Outcome(reasons, suggestions, emphasizeProtein);
    }

    /// <summary>
    /// FR-053. Meals the user asked for, matched by whole words on the meal name and
    /// ingredients (the same matcher as dislikes). Entries are separated by commas,
    /// semicolons, or new lines.
    /// </summary>
    public static IReadOnlySet<Guid> MatchDesiredMeals(string? desiredText, IReadOnlyList<PlannerMeal> catalog)
    {
        var terms = (desiredText ?? string.Empty)
            .Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(term => term.Length >= 2)
            .ToList();
        if (terms.Count == 0)
        {
            return new HashSet<Guid>();
        }

        return catalog
            .Where(meal => terms.Any(term =>
                FoodDislikeResolver.TermMatchesFood(term, meal.Name)
                || meal.IngredientNames.Any(ingredient => FoodDislikeResolver.TermMatchesFood(term, ingredient))))
            .Select(meal => meal.MealId)
            .ToHashSet();
    }
}
