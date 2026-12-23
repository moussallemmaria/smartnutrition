namespace SmartNutrition.Models.Professional;

/// <summary>FR-062. List filter for the authenticated dietitian's own availability.</summary>
public sealed class DietitianAvailabilityListQuery
{
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
    /// <summary>When true, include soft-removed rows. Default is Open only.</summary>
    public bool IncludeRemoved { get; init; }
}

public sealed class DietitianAvailabilityListResponse
{
    public required IReadOnlyList<DietitianAvailabilitySlotResponse> Items { get; init; }
}

/// <summary>FR-062 managed slot. Never invents clinic data beyond the dietitian's own clinic.</summary>
public sealed class DietitianAvailabilitySlotResponse
{
    public required Guid AvailabilityId { get; init; }
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public required string Mode { get; init; }
    public required string Status { get; init; }
    /// <summary>True when a PendingDeposit or Booked appointment overlaps this window.</summary>
    public required bool HasBlockingAppointment { get; init; }
    public required bool CanEdit { get; init; }
    public required bool CanRemove { get; init; }
    public string? ClinicName { get; init; }
    public string? ClinicAddress { get; init; }
}

public sealed class CreateDietitianAvailabilityRequest
{
    public DateTimeOffset StartsAt { get; init; }
    public DateTimeOffset EndsAt { get; init; }
    public string Mode { get; init; } = "Online";
}

public sealed class UpdateDietitianAvailabilityRequest
{
    public DateTimeOffset StartsAt { get; init; }
    public DateTimeOffset EndsAt { get; init; }
    public string Mode { get; init; } = "Online";
}
