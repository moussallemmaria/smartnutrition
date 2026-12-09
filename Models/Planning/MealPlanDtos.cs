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

// FR-057. Mark a plan day as a free (flexible) day, or give it its meal schedule back.
public sealed class SetFlexibleDayRequest
{
    public bool IsFlexible { get; init; }
}

// FR-034. "Home" (cook it) or "Restaurant" (order it) for one meal.
public sealed class SetPreparationModeRequest
{
    public string? Mode { get; init; }
}

// FR-043. Mark a scheduled meal Completed, or return it to Planned / Skipped.
public sealed class SetMealSlotStatusRequest
{
    public string? Status { get; init; }
}

// FR-044. Mark a scheduled water intake Completed or return it to Planned.
public sealed class SetWaterIntakeStatusRequest
{
    public string? Status { get; init; }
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

    // FR-039 / BR-004. A recorded medical condition still awaits a dietitian's clearance,
    // so no new automatic meal suggestions are generated for this plan.
    public bool RequiresDietitianConsultation { get; init; }
}

// FR-037 / FR-038. What changed in the current plan after the profile's restrictions changed.
public sealed class PlanRestrictionsUpdate
{
    public int OptionsReplaced { get; init; }
    public int SelectionsCleared { get; init; }
    public int SlotsWithoutOptions { get; init; }
    public bool Changed => OptionsReplaced + SelectionsCleared > 0;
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

    // FR-057. A free day has no meal schedule (Slots is empty) but water, food photos and
    // activity are still tracked. The hidden meals come back if the day is switched back.
    public bool IsFlexibleDay { get; init; }
    public int? WaterTargetMl { get; init; }
    public required IReadOnlyList<MealSlotResponse> Slots { get; init; }

    // FR-044. Scheduled glasses + consumed progress for this plan day.
    public DayWaterProgressResponse? Water { get; init; }
}

public sealed class DayWaterProgressResponse
{
    public required int TargetMl { get; init; }
    public required int ConsumedMl { get; init; }
    public required int RemainingMl { get; init; }
    public required int CompletedCount { get; init; }
    public required int TotalCount { get; init; }
    public required IReadOnlyList<ScheduledWaterIntakeResponse> Intakes { get; init; }
}

public sealed class ScheduledWaterIntakeResponse
{
    public required Guid ScheduledWaterId { get; init; }
    public required int SortOrder { get; init; }
    public required string Status { get; init; }
    public DateTime? CompletedAt { get; init; }
    public required int AmountMl { get; init; }
    public Guid? WaterLogId { get; init; }
}

public sealed class WaterIntakeStatusResponse
{
    public required Guid PlanDayId { get; init; }
    public required DateOnly Date { get; init; }
    public required DayWaterProgressResponse Water { get; init; }
}

public sealed class MealSlotResponse
{
    public required Guid SlotId { get; init; }
    public required string SlotType { get; init; }
    public required string Status { get; init; }
    public Guid? SelectedMealId { get; init; }
    public required IReadOnlyList<MealOptionResponse> Options { get; init; }

    // FR-034. "Home" or "Restaurant". Home options are kept while ordering, so
    // switching back offers the same choices and is never a meal change.
    public string PreparationMode { get; init; } = "Home";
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
