namespace SmartNutrition.Models.Tracking;

public sealed class ActivityTrackingSyncRequest
{
    /// <summary>Local calendar day yyyy-MM-dd.</summary>
    public string? ActivityDate { get; init; }
    public int? Steps { get; init; }
    /// <summary>Phone or FitnessService.</summary>
    public string? Source { get; init; }
}

public sealed class ActivityDayDto
{
    public required string ActivityDate { get; init; }
    public required string ActivityType { get; init; }
    public required string Source { get; init; }
    public required int Steps { get; init; }
}

public sealed class ActivityTrackingSummaryResponse
{
    public required string TimeZoneId { get; init; }
    public required string Today { get; init; }
    public ActivityDayDto? TodaySteps { get; init; }
    public required int TotalStepsInWindow { get; init; }
    public required int DayCountInWindow { get; init; }
    public required IReadOnlyList<ActivityDayDto> RecentDays { get; init; }
    public required string Disclaimer { get; init; }
}
