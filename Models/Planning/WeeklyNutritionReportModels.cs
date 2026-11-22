namespace SmartNutrition.Models.Planning;

// FR-030 Weekly Nutrition Report. Premium Included via PlanAccess.WeeklyNutritionReport.

public sealed class WeeklyReportAccessResponse
{
    public required string PlanCode { get; init; }
    public required bool IsPremium { get; init; }
    public required string AccessMode { get; init; }
    public required bool IsAvailable { get; init; }
}

public sealed class WeeklyReportListItem
{
    public required Guid ReportId { get; init; }
    public required DateOnly WeekStartDate { get; init; }
    public required DateOnly WeekEndDate { get; init; }
    public string? Summary { get; init; }
    public required DateTime CreatedAt { get; init; }
}

public sealed class WeeklyReportListResponse
{
    public required WeeklyReportAccessResponse Access { get; init; }
    public required IReadOnlyList<WeeklyReportListItem> Items { get; init; }
}

public sealed class WeeklyNutritionReportResponse
{
    public required WeeklyReportAccessResponse Access { get; init; }
    public Guid? ReportId { get; init; }
    public required DateOnly WeekStartDate { get; init; }
    public required DateOnly WeekEndDate { get; init; }
    public required bool IsCompletedWeek { get; init; }
    public required string TimeZone { get; init; }
    public required DateTimeOffset GeneratedAt { get; init; }
    public string? Goal { get; init; }
    public string? GoalLabel { get; init; }
    public required WeeklyNutritionSection Nutrition { get; init; }
    public required WeeklyAdherenceSection MealAdherence { get; init; }
    public required WeeklyWaterSection Water { get; init; }
    public required WeeklyActivitySection Activity { get; init; }
    public required WeeklyProgressSection Progress { get; init; }
    public required IReadOnlyList<WeeklyDayBreakdown> Days { get; init; }
    public string? Summary { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
}

public sealed class WeeklyNutritionSection
{
    public required int DaysWithFoodLogs { get; init; }
    public required int FoodLogCount { get; init; }
    public decimal? TotalCalories { get; init; }
    public decimal? AverageCaloriesOnLoggedDays { get; init; }
    public decimal? TotalProteinG { get; init; }
    public decimal? AverageProteinGOnLoggedDays { get; init; }
    public decimal? TotalCarbsG { get; init; }
    public decimal? AverageCarbsGOnLoggedDays { get; init; }
    public decimal? TotalFatG { get; init; }
    public decimal? AverageFatGOnLoggedDays { get; init; }
    public decimal? CalorieTarget { get; init; }
    public decimal? ProteinTargetG { get; init; }
    public decimal? CarbTargetG { get; init; }
    public decimal? FatTargetG { get; init; }
    public required bool HasIncompleteNutritionData { get; init; }
}

public sealed class WeeklyAdherenceSection
{
    public required int CompletedSlots { get; init; }
    public required int SkippedSlots { get; init; }
    public required int PlannedSlots { get; init; }
    public required int TotalSlots { get; init; }
    public decimal? CompletionRatePercent { get; init; }
}

public sealed class WeeklyWaterSection
{
    public required int TotalMl { get; init; }
    public required int DaysWithLogs { get; init; }
    public int? AverageMlOnLoggedDays { get; init; }
    public int? WaterTargetMl { get; init; }
}

public sealed class WeeklyActivitySection
{
    public required int ActivityDayCount { get; init; }
    public required int TotalSteps { get; init; }
    public required int WorkoutCount { get; init; }
    public required IReadOnlyList<WeeklyActivityPoint> Activities { get; init; }
}

public sealed class WeeklyActivityPoint
{
    public required DateOnly ActivityDate { get; init; }
    public required string ActivityType { get; init; }
    public string? Source { get; init; }
    public int? DurationMinutes { get; init; }
    public int? Steps { get; init; }
}

public sealed class WeeklyProgressSection
{
    public decimal? StartWeightKg { get; init; }
    public decimal? EndWeightKg { get; init; }
    public decimal? WeightChangeKg { get; init; }
    public required int ProgressRecordCount { get; init; }
    public string? Interpretation { get; init; }
}

public sealed class WeeklyDayBreakdown
{
    public required DateOnly Date { get; init; }
    public required bool HasFoodLogs { get; init; }
    public decimal? Calories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public required bool HasWaterLogs { get; init; }
    public int? WaterMl { get; init; }
    public required bool HasActivity { get; init; }
    public int? Steps { get; init; }
    public required int CompletedSlots { get; init; }
    public required int SkippedSlots { get; init; }
    public required int PlannedSlots { get; init; }
}
