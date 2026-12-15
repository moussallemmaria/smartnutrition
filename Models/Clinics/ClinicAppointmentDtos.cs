namespace SmartNutrition.Models.Clinics;

/// <summary>
/// FR-073. One appointment of the clinic, read-only. Ownership is the clinic recorded on the appointment when
/// it was booked; Unresolved appointments (booked before that was recorded) are never listed. No contact
/// details, price, deposit or payment data.
/// </summary>
public sealed class ClinicAppointmentSummary
{
    public required Guid AppointmentId { get; init; }
    public required DateTime StartsAt { get; init; }
    public required DateTime EndsAt { get; init; }
    public required string Mode { get; init; }
    public required string Status { get; init; }
    public required bool IsPast { get; init; }

    /// <summary>The client's name, or "Deleted account" after FR-004 account deletion.</summary>
    public required string ClientName { get; init; }

    public required Guid DietitianId { get; init; }
    public required string DietitianName { get; init; }

    /// <summary>False when the dietitian has since left the clinic (a former dietitian).</summary>
    public required bool DietitianInClinic { get; init; }
}

/// <summary>FR-073. A dietitian the appointment list can be filtered by.</summary>
public sealed class ClinicAppointmentDietitianOption
{
    public required Guid DietitianId { get; init; }
    public required string Name { get; init; }
    public required bool InClinic { get; init; }
}

public sealed class ClinicAppointmentsResponse
{
    public required Guid ClinicId { get; init; }

    /// <summary>"upcoming" (start time from now, soonest first) or "past" (most recent first).</summary>
    public required string Scope { get; init; }

    public required IReadOnlyList<ClinicAppointmentSummary> Items { get; init; }

    /// <summary>Pass back as <c>cursor</c> for the next page; null on the last page.</summary>
    public string? NextCursor { get; init; }

    public required IReadOnlyList<ClinicAppointmentDietitianOption> Dietitians { get; init; }
}
