namespace SmartNutrition.Models.Clinics;

/// <summary>FR-073. A dietitian currently in the clinic whose availability the administrator can manage.</summary>
public sealed class ClinicAvailabilityDietitian
{
    public required Guid DietitianId { get; init; }
    public required string Name { get; init; }
    public required bool OffersOnline { get; init; }
    public required bool OffersInPerson { get; init; }
}

/// <summary>FR-073. One availability window of a current clinic dietitian.</summary>
public sealed class ClinicAvailabilityWindow
{
    public required Guid AvailabilityId { get; init; }
    public required Guid DietitianId { get; init; }
    public required string DietitianName { get; init; }
    public required DateTime StartsAt { get; init; }
    public required DateTime EndsAt { get; init; }
    public required string Mode { get; init; }
    public required string Status { get; init; }

    /// <summary>True when a PendingDeposit or Booked appointment overlaps this window.</summary>
    public required bool HasBlockingAppointment { get; init; }
    public required bool CanEdit { get; init; }
    public required bool CanRemove { get; init; }
}

public sealed class ClinicAvailabilityResponse
{
    public required Guid ClinicId { get; init; }
    public required IReadOnlyList<ClinicAvailabilityDietitian> Dietitians { get; init; }

    /// <summary>Windows that have not ended yet, soonest first.</summary>
    public required IReadOnlyList<ClinicAvailabilityWindow> Items { get; init; }
    public required bool Truncated { get; init; }
}

public sealed class CreateClinicAvailabilityRequest
{
    public Guid? DietitianId { get; init; }
    public DateTimeOffset StartsAt { get; init; }
    public DateTimeOffset EndsAt { get; init; }
    public string? Mode { get; init; }
}

/// <summary>
/// The window as the administrator last saw it. A change is refused (409) when the stored window differs,
/// so two people editing the same window cannot silently overwrite each other.
/// </summary>
public sealed class ClinicAvailabilityExpected
{
    public DateTimeOffset StartsAt { get; init; }
    public DateTimeOffset EndsAt { get; init; }
    public string? Mode { get; init; }
    public string? Status { get; init; }
}

public sealed class UpdateClinicAvailabilityRequest
{
    public DateTimeOffset StartsAt { get; init; }
    public DateTimeOffset EndsAt { get; init; }
    public string? Mode { get; init; }
    public ClinicAvailabilityExpected? Expected { get; init; }
}

public sealed class RemoveClinicAvailabilityRequest
{
    public ClinicAvailabilityExpected? Expected { get; init; }
}

public sealed class ClinicAvailabilityChangeResponse
{
    public required string Message { get; init; }
    public required ClinicAvailabilityWindow Window { get; init; }
}
