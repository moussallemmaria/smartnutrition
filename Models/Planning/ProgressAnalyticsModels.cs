namespace SmartNutrition.Models.Planning;

// FR-029 Progress Analytics. Free Basic / Premium Detailed via PlanAccess.ProgressAnalytics.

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
    public string? Goal { get; init; }
    public string? GoalLabel { get; init; }
    public required ProgressBasicSummary Basic { get; init; }
    public ProgressDetailedAnalytics? Detailed { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public string? UpgradePrompt { get; init; }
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
}

public sealed class ProgressActivitySummary
{
    public required int ActivityDayCount { get; init; }
    public required int TotalSteps { get; init; }
    public required int WorkoutCount { get; init; }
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
