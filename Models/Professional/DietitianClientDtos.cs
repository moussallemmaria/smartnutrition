namespace SmartNutrition.Models.Professional;

/// <summary>FR-061 query for assigned-client list. Search is optional.</summary>
public sealed class DietitianClientListQuery
{
    public string? Q { get; init; }
}

/// <summary>Assigned client row. Never includes email or credentials.</summary>
public sealed class DietitianClientSummaryResponse
{
    public required Guid ClientId { get; init; }
    public string? DisplayName { get; init; }
    public required string AssignmentStatus { get; init; }
    public required DateTimeOffset AssignedAt { get; init; }
    public string? Goal { get; init; }
    public string? ActivityLevel { get; init; }
}

public sealed class DietitianClientListResponse
{
    public required IReadOnlyList<DietitianClientSummaryResponse> Items { get; init; }
}

public sealed class DietitianClientOverviewResponse
{
    public required Guid ClientId { get; init; }
    public string? DisplayName { get; init; }
    public required string AssignmentStatus { get; init; }
    public required DateTimeOffset AssignedAt { get; init; }
    public string? Goal { get; init; }
    public string? ActivityLevel { get; init; }
    public string? Gender { get; init; }
    public decimal? HeightCm { get; init; }
    public decimal? WeightKg { get; init; }
    public short? PreferredMealsPerDay { get; init; }
    public required IReadOnlyList<string> Allergies { get; init; }
    public required IReadOnlyList<string> DietaryPreferences { get; init; }
    public required IReadOnlyList<string> Cuisines { get; init; }
}

public sealed class DietitianClientAssessmentSummaryResponse
{
    public required Guid AssessmentId { get; init; }
    public required DateTimeOffset AssessedAt { get; init; }
    public decimal CalorieTarget { get; init; }
    public decimal ProteinTargetG { get; init; }
    public decimal CarbTargetG { get; init; }
    public decimal FatTargetG { get; init; }
    public int WaterTargetMl { get; init; }
    public string? NutritionalDirection { get; init; }
}

public sealed class DietitianClientPlanSummaryResponse
{
    public required Guid PlanId { get; init; }
    public required DateOnly StartDate { get; init; }
    public required DateOnly EndDate { get; init; }
    public required string Status { get; init; }
    public required string AdaptationLevel { get; init; }
}

public sealed class DietitianClientAppointmentSummaryResponse
{
    public required Guid AppointmentId { get; init; }
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public required string Mode { get; init; }
    public required string Status { get; init; }
}

public sealed class DietitianClientProgressSummaryResponse
{
    public required Guid ProgressId { get; init; }
    public required DateOnly RecordedOn { get; init; }
    public decimal? WeightKg { get; init; }
    public string? Notes { get; init; }
}

/// <summary>FR-061 client detail. Nested collections are empty when the client has no rows.</summary>
public sealed class DietitianClientDetailResponse
{
    public required DietitianClientOverviewResponse Overview { get; init; }
    public required IReadOnlyList<DietitianClientAssessmentSummaryResponse> Assessments { get; init; }
    public required IReadOnlyList<DietitianClientPlanSummaryResponse> Plans { get; init; }
    public required IReadOnlyList<DietitianClientAppointmentSummaryResponse> Appointments { get; init; }
    public required IReadOnlyList<DietitianClientProgressSummaryResponse> Progress { get; init; }
}

/// <summary>
/// Client who already has Booked/Completed care with this dietitian but no Active assignment.
/// Creating an assignment does not create appointments or payments.
/// </summary>
public sealed class DietitianAssignableClientSummaryResponse
{
    public required Guid ClientId { get; init; }
    public string? DisplayName { get; init; }
    public required DateTimeOffset LatestCareAt { get; init; }
    public required string LatestCareStatus { get; init; }
}

public sealed class DietitianAssignableClientListResponse
{
    public required IReadOnlyList<DietitianAssignableClientSummaryResponse> Items { get; init; }
}

/// <summary>Result of creating or ending a ClientAssignment. Never includes email.</summary>
public sealed class DietitianClientAssignmentActionResponse
{
    public required Guid ClientId { get; init; }
    public string? DisplayName { get; init; }
    public required string AssignmentStatus { get; init; }
    public required DateTimeOffset AssignedAt { get; init; }
}
