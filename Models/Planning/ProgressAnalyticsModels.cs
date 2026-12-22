namespace SmartNutrition.Models.Planning;

// FR-029 Progress Analytics + FR-049 Progress Tracking.
// Free Basic / Premium Detailed via PlanAccess.ProgressAnalytics.
// Tracking history is available on both tiers; Detailed remains Premium-only.

public sealed class ProgressAccessResponse
{
    public required string PlanCode { get; init; }
    public required bool IsPremium { get; init; }
    public required string AccessMode { get; init; }
    public required bool IsDetailed { get; init; }
}

public sealed class ProgressAnalyticsResponse
{
    public required ProgressAccessResponse Access { get; init; }
    public required DateTimeOffset GeneratedAt { get; init; }
    public required string TimeZone { get; init; }
    public required DateOnly WindowStart { get; init; }
    public required DateOnly WindowEnd { get; init; }
    public required int WindowDays { get; init; }
    public required IReadOnlyList<int> SupportedWindowDays { get; init; }
    public string? Goal { get; init; }
    public string? GoalLabel { get; init; }
    public required ProgressBasicSummary Basic { get; init; }
    /// <summary>FR-049. Recorded progress history for the selected window (all entitled users).</summary>
    public required ProgressTrackingHistory Tracking { get; init; }
    public ProgressDetailedAnalytics? Detailed { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public string? UpgradePrompt { get; init; }
    /// <summary>FR-081. Current and historical progress toward the selected goal (all entitled tiers, Free included).</summary>
    public ProgressGoalProgress? GoalProgress { get; init; }
}

/// <summary>FR-081. The current goal period plus earlier goal periods from GoalChanges, newest first.</summary>
public sealed class ProgressGoalProgress
{
    public required ProgressGoalPeriod Current { get; init; }
    public required IReadOnlyList<ProgressGoalPeriod> History { get; init; }
}

/// <summary>
/// FR-081. One period during which a goal was selected. Weights are recorded progress weights only: start is the last
/// weight on or before the period began (else the first inside it), latest is the last weight inside it.
/// </summary>
public sealed class ProgressGoalPeriod
{
    public string? Goal { get; init; }
    public string? GoalLabel { get; init; }
    public DateOnly? StartedOn { get; init; }
    public DateOnly? EndedOn { get; init; }
    public required bool IsCurrent { get; init; }
    public decimal? StartWeightKg { get; init; }
    public decimal? LatestWeightKg { get; init; }
    public decimal? WeightChangeKg { get; init; }
    public required int WeightRecordCount { get; init; }
    public string? Interpretation { get; init; }
    public required bool HasEnoughData { get; init; }
}

/// <summary>FR-049 aggregated recorded progress. Missing categories stay empty — never fabricated.</summary>
public sealed class ProgressTrackingHistory
{
    public required IReadOnlyList<ProgressWeightPoint> WeightHistory { get; init; }
    public required IReadOnlyList<ProgressMeasurementPoint> Measurements { get; init; }
    public required IReadOnlyList<ProgressNutritionAssessmentPoint> NutritionAssessments { get; init; }
    public required IReadOnlyList<ProgressBodyAssessmentPoint> BodyAssessments { get; init; }
    public required ProgressNutritionIntake Nutrition { get; init; }
    /// <summary>FR-050. Daily countable nutrition totals (null macros when no recorded values that day).</summary>
    public required IReadOnlyList<ProgressNutritionDay> NutritionByDay { get; init; }
    public required ProgressWaterSummary Water { get; init; }
    public required IReadOnlyList<ProgressWaterDay> WaterByDay { get; init; }
    public required ProgressActivitySummary Activity { get; init; }
    public required ProgressAdherenceSummary MealAdherence { get; init; }
    public required IReadOnlyList<ProgressAdherenceDay> MealAdherenceByDay { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
}

public sealed class ProgressNutritionDay
{
    public required DateOnly Date { get; init; }
    public required int FoodLogCount { get; init; }
    public decimal? Calories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
}

public sealed class ProgressBasicSummary
{
    public decimal? LatestWeightKg { get; init; }
    public string? WeightSource { get; init; }
    public DateOnly? WeightRecordedOn { get; init; }
    public decimal? BaselineWeightKg { get; init; }
    public decimal? WeightChangeKg { get; init; }
    public ProgressAssessmentSnapshot? LatestAssessment { get; init; }
    public required ProgressTrackingCounts TrackingCounts { get; init; }
    public required ProgressAdherenceSummary MealAdherence { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
}

public sealed class ProgressAssessmentSnapshot
{
    public required DateTime AssessedAt { get; init; }
    public decimal? EstimatedBmi { get; init; }
    public decimal? CalorieTarget { get; init; }
    public decimal? ProteinTargetG { get; init; }
    public decimal? CarbTargetG { get; init; }
    public decimal? FatTargetG { get; init; }
    public int? WaterTargetMl { get; init; }
    public string? NutritionalDirection { get; init; }
}

public sealed class ProgressTrackingCounts
{
    public required int FoodLogCount { get; init; }
    public required int WaterLogCount { get; init; }
    public required int ActivityLogCount { get; init; }
    public required int ProgressRecordCount { get; init; }
}

public sealed class ProgressAdherenceSummary
{
    public required int CompletedSlots { get; init; }
    public required int SkippedSlots { get; init; }
    public required int PlannedSlots { get; init; }
    public required int TotalSlots { get; init; }
    public decimal? CompletionRatePercent { get; init; }
}

public sealed class ProgressDetailedAnalytics
{
    public required IReadOnlyList<ProgressWeightPoint> WeightHistory { get; init; }
    public required IReadOnlyList<ProgressMeasurementPoint> Measurements { get; init; }
    public required ProgressNutritionIntake Nutrition { get; init; }
    public required ProgressWaterSummary Water { get; init; }
    public required ProgressActivitySummary Activity { get; init; }
    public required ProgressAdherenceSummary MealAdherence { get; init; }
    public required IReadOnlyList<ProgressAdherenceDay> MealAdherenceByDay { get; init; }
    public required ProgressGoalInsight GoalProgress { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
}

public sealed class ProgressWeightPoint
{
    public required DateOnly RecordedOn { get; init; }
    public required decimal WeightKg { get; init; }
}

public sealed class ProgressMeasurementPoint
{
    public required DateOnly RecordedOn { get; init; }
    public required string MeasurementName { get; init; }
    public required decimal ValueCm { get; init; }
}

public sealed class ProgressNutritionIntake
{
    public required int DaysWithLogs { get; init; }
    public required int FoodLogCount { get; init; }
    public decimal? TotalCalories { get; init; }
    public decimal? AverageCalories { get; init; }
    public decimal? TotalProteinG { get; init; }
    public decimal? AverageProteinG { get; init; }
    public decimal? TotalCarbsG { get; init; }
    public decimal? AverageCarbsG { get; init; }
    public decimal? TotalFatG { get; init; }
    public decimal? AverageFatG { get; init; }
    public decimal? CalorieTarget { get; init; }
    public decimal? ProteinTargetG { get; init; }
    public decimal? CarbTargetG { get; init; }
    public decimal? FatTargetG { get; init; }
    public required bool HasIncompleteNutritionData { get; init; }
}

public sealed class ProgressWaterSummary
{
    public required int TotalMl { get; init; }
    public required int DaysWithLogs { get; init; }
    public int? AverageMl { get; init; }
    public int? WaterTargetMl { get; init; }
    /// <summary>True when no WaterLogs exist in the window (distinct from a recorded 0 ml day).</summary>
    public required bool IsEmpty { get; init; }
}

public sealed class ProgressWaterDay
{
    public required DateOnly Date { get; init; }
    public required int ConsumedMl { get; init; }
    public int? TargetMl { get; init; }
    public int? RemainingMl { get; init; }
}

public sealed class ProgressActivitySummary
{
    public required int ActivityDayCount { get; init; }
    public required int TotalSteps { get; init; }
    public required int StepDayCount { get; init; }
    public required int WorkoutCount { get; init; }
    public required IReadOnlyList<ProgressActivityPoint> RecentSteps { get; init; }
    public required IReadOnlyList<ProgressActivityPoint> RecentWorkouts { get; init; }
    public required IReadOnlyList<ProgressActivityPoint> RecentActivities { get; init; }
}

public sealed class ProgressActivityPoint
{
    public required DateOnly ActivityDate { get; init; }
    public required string ActivityType { get; init; }
    public string? Source { get; init; }
    public int? DurationMinutes { get; init; }
    public int? Steps { get; init; }
}

public sealed class ProgressNutritionAssessmentPoint
{
    public required Guid AssessmentId { get; init; }
    public required DateTime AssessedAt { get; init; }
    public decimal? EstimatedBmi { get; init; }
    public decimal? CalorieTarget { get; init; }
    public string? NutritionalDirection { get; init; }
}

public sealed class ProgressBodyAssessmentPoint
{
    public required Guid BodyAssessmentId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public string? EstimateSummary { get; init; }
    public required bool IsSimulated { get; init; }
    public required string PhotoRetentionStatus { get; init; }
    public required bool HasBodyPhotos { get; init; }
    public required int PhotoCount { get; init; }
}

public sealed class ProgressAdherenceDay
{
    public required DateOnly PlanDate { get; init; }
    public required int CompletedSlots { get; init; }
    public required int SkippedSlots { get; init; }
    public required int PlannedSlots { get; init; }
}

public sealed class ProgressGoalInsight
{
    public string? Goal { get; init; }
    public string? GoalLabel { get; init; }
    public decimal? WeightChangeKg { get; init; }
    public string? Interpretation { get; init; }
    public required bool HasEnoughData { get; init; }
}
