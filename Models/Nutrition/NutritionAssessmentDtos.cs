namespace SmartNutrition.Models.Nutrition;

public sealed class MissingProfileField
{
    public required string Field { get; init; }
    public required string Label { get; init; }
    public required string Message { get; init; }
}

public sealed class NutritionAssessmentResponse
{
    /// <summary>FR-082. Set only on the recalculation response that expired a plan.</summary>
    public ExpiredMealPlanNotice? ExpiredPlan { get; set; }

    public required Guid AssessmentId { get; init; }
    public required DateTime AssessedAt { get; init; }
    public required decimal EstimatedBmi { get; init; }
    public required string BmiCategory { get; init; }
    public required decimal EstimatedBmr { get; init; }
    public required decimal EstimatedTdee { get; init; }
    public required decimal CalorieTarget { get; init; }
    public required decimal ProteinTargetG { get; init; }
    public required decimal CarbTargetG { get; init; }
    public required decimal FatTargetG { get; init; }
    public required int WaterTargetMl { get; init; }
    public required string NutritionalDirection { get; init; }
    public required string BmrEquation { get; init; }
    public required decimal ActivityFactor { get; init; }
    public required string Disclaimer { get; init; }

    /// <summary>
    /// BR-004 / FR-039: automatic meal planning must not proceed until dietitian
    /// consultation when medical conditions are recorded without planning clearance.
    /// </summary>
    public required bool RequiresDietitianConsultationBeforeMealPlanning { get; init; }

    public required IReadOnlyList<string> MedicalConditionNames { get; init; }
    public required IReadOnlyList<string> AllergyNames { get; init; }
    public required IReadOnlyList<string> DietaryPreferenceNames { get; init; }
    public required IReadOnlyList<string> FoodDislikes { get; init; }

    /// <summary>
    /// FR-009. True when the current profile would produce different results
    /// (or can no longer be calculated). The stored row itself is never changed.
    /// </summary>
    public bool IsOutdated { get; init; }

    /// <summary>FR-009. Stored value versus the value the current profile produces.</summary>
    public IReadOnlyList<NutritionAssessmentChange> Changes { get; init; } = Array.Empty<NutritionAssessmentChange>();
}

public sealed class NutritionAssessmentChange
{
    public required string Metric { get; init; }
    public required string Label { get; init; }
    public string? Unit { get; init; }

    // Null for text-only changes such as the nutritional direction.
    public decimal? Previous { get; init; }
    public decimal? Current { get; init; }
}

public sealed class PlanGenerationBlocker
{
    public required string Code { get; init; }
    public required string Message { get; init; }
}

public sealed class NutritionAssessmentListResponse
{
    public required IReadOnlyList<NutritionAssessmentSummary> Items { get; init; }
}

public sealed class NutritionAssessmentSummary
{
    public required Guid AssessmentId { get; init; }
    public required DateTime AssessedAt { get; init; }
    public required decimal EstimatedBmi { get; init; }
    public required decimal CalorieTarget { get; init; }
    public required string? NutritionalDirection { get; init; }
}

public sealed class NutritionAssessmentReadinessResponse
{
    public required bool IsReady { get; init; }
    public required IReadOnlyList<MissingProfileField> MissingFields { get; init; }
    public NutritionAssessmentResponse? LatestAssessment { get; init; }
    public required bool RequiresDietitianConsultationBeforeMealPlanning { get; init; }
    public required string Disclaimer { get; init; }

    /// <summary>
    /// FR-009 gate for FR-010: a current, reviewed assessment exists and nothing
    /// blocks automatic planning. PlanBlockers explains every reason when false.
    /// </summary>
    public bool CanGeneratePlan { get; init; }
    public IReadOnlyList<PlanGenerationBlocker> PlanBlockers { get; init; } = Array.Empty<PlanGenerationBlocker>();

    /// <summary>FR-082. Set while a plan expired by the latest assessment has no replacement yet.</summary>
    public ExpiredMealPlanNotice? ExpiredPlan { get; init; }
}

/// <summary>FR-082. A meal plan that ended early because a recalculation after a goal change saved new targets.</summary>
public sealed class ExpiredMealPlanNotice
{
    public required Guid PlanId { get; init; }
    public required DateOnly StartDate { get; init; }
    public required DateOnly EndDate { get; init; }
    public required DateOnly ExpiredOn { get; init; }
    public required string Reason { get; init; }
    public required string Message { get; init; }
}
