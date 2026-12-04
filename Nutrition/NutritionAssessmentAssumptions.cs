namespace SmartNutrition.Nutrition;

/// <summary>
/// Documented defaults for FR-005. The SRS does not prescribe equations or
/// macronutrient splits; these values are evidence-based coaching defaults for
/// adult estimates and are intentional team-review points, not medical orders.
/// </summary>
public static class NutritionAssessmentAssumptions
{
    /// <summary>
    /// Mifflin–St Jeor (1990), widely used for resting energy expenditure in adults.
    /// Male: 10·kg + 6.25·cm − 5·age + 5; Female: 10·kg + 6.25·cm − 5·age − 161.
    /// </summary>
    public const string BmrEquation = "Mifflin-St Jeor (1990)";

    /// <summary>
    /// Standard physical-activity multipliers applied to BMR to estimate TDEE
    /// (commonly associated with Harris–Benedict activity scaling).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, decimal> ActivityFactors =
        new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["Sedentary"] = 1.2m,
            ["LightlyActive"] = 1.375m,
            ["ModeratelyActive"] = 1.55m,
            ["VeryActive"] = 1.725m,
            ["ExtraActive"] = 1.9m
        };

    /// <summary>
    /// Goal calorie adjustments relative to TDEE. Mild deficit/surplus only —
    /// never extreme restriction. Floors below prevent unsafe low targets.
    /// </summary>
    public const decimal LoseWeightDeltaKcal = -500m;
    public const decimal MaintainWeightDeltaKcal = 0m;
    public const decimal GainWeightDeltaKcal = 300m;
    public const decimal ImproveBodyCompositionDeltaKcal = -250m;

    public const decimal MinDailyCaloriesFemale = 1200m;
    public const decimal MinDailyCaloriesMale = 1500m;

    /// <summary>
    /// Macro energy splits (% of calorie target). Protein/carbs 4 kcal/g, fat 9 kcal/g.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, MacroSplit> MacroSplits =
        new Dictionary<string, MacroSplit>(StringComparer.Ordinal)
        {
            ["LoseWeight"] = new(0.30m, 0.40m, 0.30m),
            ["MaintainWeight"] = new(0.25m, 0.45m, 0.30m),
            ["GainWeight"] = new(0.25m, 0.50m, 0.25m),
            ["ImproveBodyComposition"] = new(0.30m, 0.40m, 0.30m)
        };

    /// <summary>
    /// FR-045 base adult water heuristic (~35 ml per kg body weight). Not a lab measure;
    /// climate, illness, and pregnancy are out of scope for automatic adjustment.
    /// Activity extras below are coaching defaults so the target reflects profile activity
    /// (SRS: personal information and activity). They are not medical prescriptions.
    /// </summary>
    public const decimal WaterMlPerKg = 35m;

    /// <summary>
    /// Extra millilitres added after the weight baseline, keyed by validated ActivityLevel.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> WaterActivityExtraMl =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Sedentary"] = 0,
            ["LightlyActive"] = 250,
            ["ModeratelyActive"] = 500,
            ["VeryActive"] = 750,
            ["ExtraActive"] = 1000
        };

    public const int MinWaterMl = 1500;
    public const int MaxWaterMl = 5000;

    public const decimal MinRealisticBmi = 10m;
    public const decimal MaxRealisticBmi = 70m;
}

public readonly record struct MacroSplit(decimal ProteinFraction, decimal CarbFraction, decimal FatFraction);
