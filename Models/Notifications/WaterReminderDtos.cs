namespace SmartNutrition.Models.Notifications;

public sealed class WaterReminderPreferenceRequest
{
    public bool Enabled { get; init; }
    /// <summary>HH:mm or HH:mm:ss local clock time.</summary>
    public string? StartTime { get; init; }
    /// <summary>HH:mm or HH:mm:ss local clock time.</summary>
    public string? EndTime { get; init; }
    public int? IntervalMinutes { get; init; }
}

public sealed class WaterReminderPreferenceResponse
{
    public required bool Enabled { get; init; }
    public required string StartTime { get; init; }
    public required string EndTime { get; init; }
    public required int IntervalMinutes { get; init; }
    public required IReadOnlyList<string> ReminderTimes { get; init; }
    public required string TimeZoneId { get; init; }
    public required string Disclaimer { get; init; }
}
