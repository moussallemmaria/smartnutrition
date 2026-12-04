namespace SmartNutrition.Models.Tracking;

public sealed class WorkoutCreateRequest
{
    /// <summary>Local calendar day yyyy-MM-dd.</summary>
    public string? WorkoutDate { get; init; }
    /// <summary>Cardio, Legs, UpperBody, or FullBody.</summary>
    public string? WorkoutType { get; init; }
}

public sealed class WorkoutUpdateRequest
{
    public string? WorkoutDate { get; init; }
    public string? WorkoutType { get; init; }
}

public sealed class WorkoutRecordDto
{
    public required Guid ActivityId { get; init; }
    public required string WorkoutDate { get; init; }
    public required string WorkoutType { get; init; }
    public required string WorkoutTypeLabel { get; init; }
    public required string Source { get; init; }
}

public sealed class WorkoutHistoryResponse
{
    public required string TimeZoneId { get; init; }
    public required string Today { get; init; }
    public required IReadOnlyList<string> SupportedWorkoutTypes { get; init; }
    public required IReadOnlyList<WorkoutRecordDto> Workouts { get; init; }
    public required string Disclaimer { get; init; }
}
