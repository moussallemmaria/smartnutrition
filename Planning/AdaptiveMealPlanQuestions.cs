using SmartNutrition.Data;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-053. The SRS does not fix question text. These codes are the project's
/// fixed set for next-plan questionnaires. Core questions always appear.
/// Dynamic questions are selected from available history (BR-016).
/// </summary>
public static class AdaptiveMealPlanQuestions
{
    public const string PeriodDays = "period_days";
    public const string KeepMealPattern = "keep_meal_pattern";
    public const string UpcomingPreferences = "upcoming_preferences";
    // FR-053. Meals the user would like in the next plan (matched against the catalog).
    public const string DesiredMeals = "desired_meals";
    public const string PreferVariety = "prefer_variety";
    public const string BusySchedule = "busy_schedule";
    public const string GoalCheckIn = "goal_check_in";

    public static readonly IReadOnlyList<QuestionDefinition> Core =
    [
        new(
            PeriodDays,
            DomainRules.QuestionKinds.Core,
            "How many days should your next plan cover?",
            "choice",
            ["3", "7", "14"],
            Required: true),
        new(
            KeepMealPattern,
            DomainRules.QuestionKinds.Core,
            "Keep your current meals-per-day pattern for the next plan?",
            "choice",
            ["yes", "no"],
            Required: true),
        new(
            UpcomingPreferences,
            DomainRules.QuestionKinds.Core,
            "Any preferences or expectations for the upcoming period? (optional)",
            "text",
            null,
            Required: false),
        new(
            DesiredMeals,
            DomainRules.QuestionKinds.Core,
            "Which meals or foods would you like more of? Separate them with commas. (optional)",
            "text",
            null,
            Required: false)
    ];

    public static readonly IReadOnlyList<QuestionDefinition> DynamicCatalog =
    [
        new(
            PreferVariety,
            DomainRules.QuestionKinds.Dynamic,
            "Should the next plan avoid repeating meals you already selected when possible?",
            "choice",
            ["yes", "no"],
            Required: true),
        new(
            BusySchedule,
            DomainRules.QuestionKinds.Dynamic,
            "Is the upcoming period busier than usual for you?",
            "choice",
            ["yes", "no"],
            Required: true),
        new(
            GoalCheckIn,
            DomainRules.QuestionKinds.Dynamic,
            "Do you want the next plan to keep emphasizing your current nutrition goal?",
            "choice",
            ["yes", "no"],
            Required: true)
    ];

    public sealed record QuestionDefinition(
        string Code,
        string Kind,
        string Prompt,
        string InputType,
        IReadOnlyList<string>? Choices,
        bool Required);
}
