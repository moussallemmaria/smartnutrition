namespace SmartNutrition.Models.Nutrition;

public sealed class MissingProfileField
{
    public required string Field { get; init; }
    public required string Label { get; init; }
    public required string Message { get; init; }
}

public sealed class NutritionAssessmentResponse
{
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
    /// BR-004 / FR-040: automatic meal planning must not proceed until dietitian
    /// consultation when medical conditions are recorded without planning clearance.
    /// </summary>
    public required bool RequiresDietitianConsultationBeforeMealPlanning { get; init; }

    public required IReadOnlyList<string> MedicalConditionNames { get; init; }
    public required IReadOnlyList<string> AllergyNames { get; init; }
    public required IReadOnlyList<string> DietaryPreferenceNames { get; init; }
    public required IReadOnlyList<string> FoodDislikes { get; init; }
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
}
