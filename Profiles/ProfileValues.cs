namespace SmartNutrition.Profiles;

public sealed record ProfileChoice(string Value, string Label);

// FR-002 names these fields without fixing their values, and the columns are free
// text. The nutrition calculations read these exact values, so change them together.
public static class ProfileValues
{
    public const int MinimumAge = 18;
    public const decimal MinHeightCm = 100m;
    public const decimal MaxHeightCm = 250m;
    public const decimal MinWeightKg = 30m;
    public const decimal MaxWeightKg = 350m;
    public const decimal MaxDailyBudget = 99_999_999.99m;
    public const short MinMealsPerDay = 1;
    public const short MaxMealsPerDay = 6;
    public const int MaxFullNameLength = 120;
    public const int MaxPlanningPreferencesLength = 500;
    public const int MaxFoodDislikeLength = 160;
    public const int MaxFoodDislikes = 50;
    public const int MaxConditionNameLength = 120;
    public const int MaxMedicalConditions = 20;
    public const int MaxLookupSelections = 50;

    public static readonly IReadOnlyList<ProfileChoice> Genders =
    [
        new("Male", "Male"),
        new("Female", "Female")
    ];

    public static readonly IReadOnlyList<ProfileChoice> ActivityLevels =
    [
        new("Sedentary", "Sedentary (little or no exercise)"),
        new("LightlyActive", "Lightly active (1–3 days a week)"),
        new("ModeratelyActive", "Moderately active (3–5 days a week)"),
        new("VeryActive", "Very active (6–7 days a week)"),
        new("ExtraActive", "Extra active (physical job or training twice a day)")
    ];

    public static readonly IReadOnlyList<ProfileChoice> WorkoutTypes =
    [
        new("None", "No regular workouts"),
        new("Cardio", "Cardio"),
        new("Strength", "Strength training"),
        new("Mixed", "Cardio and strength"),
        new("Sports", "Sports")
    ];

    public static readonly IReadOnlyList<ProfileChoice> Goals =
    [
        new("LoseWeight", "Lose weight"),
        new("MaintainWeight", "Maintain weight"),
        new("GainWeight", "Gain weight"),
        new("ImproveBodyComposition", "Improve body composition")
    ];

    public static readonly IReadOnlyList<ProfileChoice> Currencies =
    [
        new("USD", "US dollar (USD)"),
        new("LBP", "Lebanese pound (LBP)")
    ];

    public static bool IsOneOf(IReadOnlyList<ProfileChoice> choices, string? value) =>
        value is not null && choices.Any(choice => string.Equals(choice.Value, value, StringComparison.Ordinal));
}
