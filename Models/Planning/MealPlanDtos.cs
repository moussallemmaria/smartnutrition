using SmartNutrition.Models.Nutrition;

namespace SmartNutrition.Models.Planning;

// FR-010 / FR-011. The body never names a user; the plan belongs to the token subject.
public sealed class GenerateMealPlanRequest
{
    public int Days { get; init; }
}

// FR-014. The chosen option must be one of the slot's own options.
public sealed class SelectMealRequest
{
    public Guid MealId { get; init; }
}

public sealed class MealPlanSettingsResponse
{
    public required IReadOnlyList<int> SupportedPeriods { get; init; }
    public required int DefaultPeriod { get; init; }
    public required int OptionsPerMeal { get; init; }
}

public sealed class MealPlanResponse
{
    public required Guid PlanId { get; init; }
    public required DateOnly StartDate { get; init; }
    public required DateOnly EndDate { get; init; }
    public required string Status { get; init; }
    public string AdaptationLevel { get; init; } = "Basic";
    public required MealPlanTargets Targets { get; init; }
    public required IReadOnlyList<PlanDayResponse> Days { get; init; }
    public required MealSwapStatus SwapStatus { get; init; }
}

// FR-016 / BR-009 / BR-010. Today's meal-change allowance in the user's time zone.
public sealed class MealSwapStatus
{
    public required bool FreeSwapAvailable { get; init; }
    public required int SwapsToday { get; init; }

    // An active subscription whose plan includes MultipleMealSwaps (FR-021).
    public required bool HasUnlimitedSwaps { get; init; }

    // FR-022. Meals on upcoming days other than today can be changed.
    public bool CanEditOtherDays { get; init; }

    // The user's local date, so the app compares plan days the same way the server does.
    public DateOnly Today { get; init; }

    public string PlanCode { get; init; } = "Free";
}

// FR-014 choice, or FR-015 new options: the updated slot and today's allowance.
public sealed class SelectMealResponse
{
    public required MealSlotResponse Slot { get; init; }
    public required MealSwapStatus SwapStatus { get; init; }
}

public sealed class MealPlanTargets
{
    public required decimal CalorieTarget { get; init; }
    public required decimal ProteinTargetG { get; init; }
    public required decimal CarbTargetG { get; init; }
    public required decimal FatTargetG { get; init; }
    public required int WaterTargetMl { get; init; }
}

public sealed class PlanDayResponse
{
    public required Guid PlanDayId { get; init; }
    public required DateOnly Date { get; init; }
    public int? WaterTargetMl { get; init; }
    public required IReadOnlyList<MealSlotResponse> Slots { get; init; }
}

public sealed class MealSlotResponse
{
    public required Guid SlotId { get; init; }
    public required string SlotType { get; init; }
    public required string Status { get; init; }
    public Guid? SelectedMealId { get; init; }
    public required IReadOnlyList<MealOptionResponse> Options { get; init; }
}

public sealed class MealOptionResponse
{
    public required Guid MealId { get; init; }
    public required int Rank { get; init; }
    public required string Name { get; init; }
    public decimal? Calories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public string? ServingSize { get; init; }
    public required IReadOnlyList<string> Cuisines { get; init; }
    /// <summary>FR-031. True when the caller has saved this catalog meal as a favorite.</summary>
    public bool IsFavorite { get; init; }
    /// <summary>FR-032. True when a home-cooking recipe (ingredients) is available for this meal.</summary>
    public bool HasRecipe { get; init; }
}

public sealed class MealPlanProblem
{
    public required string Title { get; init; }
    public IReadOnlyList<PlanGenerationBlocker> PlanBlockers { get; init; } = Array.Empty<PlanGenerationBlocker>();
    public IReadOnlyList<string> UnfilledSlotTypes { get; init; } = Array.Empty<string>();
}
