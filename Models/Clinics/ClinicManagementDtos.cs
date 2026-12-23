namespace SmartNutrition.Models.Clinics;

/// <summary>FR-071. The clinics a clinic administrator manages. Empty when no clinic is linked to the account.</summary>
public sealed class ManagedClinicsResponse
{
    public required IReadOnlyList<ManagedClinicSummary> Clinics { get; init; }
}

public sealed class ManagedClinicSummary
{
    public required Guid ClinicId { get; init; }
    public required string Name { get; init; }
    public string? Address { get; init; }
}

/// <summary>FR-071. Clinic information that the clinic administrator can view and edit.</summary>
public sealed class ClinicInfoResponse
{
    public required Guid ClinicId { get; init; }
    public required string Name { get; init; }
    public string? Address { get; init; }
}

/// <summary>FR-071 dashboard: the clinic and counts computed from stored records at <see cref="ClinicOverview.AsOf"/>.</summary>
public sealed class ClinicDashboardResponse
{
    public required ClinicInfoResponse Clinic { get; init; }
    public required ClinicOverview Overview { get; init; }
}

public sealed class ClinicOverview
{
    /// <summary>Dietitians whose <c>ClinicID</c> is this clinic, whatever their verification status.</summary>
    public required int DietitianCount { get; init; }

    public required int VerifiedDietitianCount { get; init; }

    /// <summary>Booked appointments with this clinic's dietitians that start at or after <see cref="AsOf"/>.</summary>
    public required int UpcomingBookedAppointmentCount { get; init; }

    public required DateTime AsOf { get; init; }
}

/// <summary>FR-071 edit. Only the name and address; the manager is not changed here.</summary>
public sealed class UpdateClinicRequest
{
    public string? Name { get; init; }
    public string? Address { get; init; }
}

/// <summary>FR-071 clinic clients. Only names and appointment counts; at most 200 items (<see cref="Truncated"/>).</summary>
public sealed class ClinicClientsResponse
{
    public required Guid ClinicId { get; init; }
    public required IReadOnlyList<ClinicClientSummary> Items { get; init; }
    public required bool Truncated { get; init; }
}

public sealed class ClinicClientSummary
{
    public required Guid ClientId { get; init; }
    public required string Name { get; init; }

    /// <summary>
    /// Dietitians of this clinic's appointments with the client (FR-073: by the clinic recorded on each
    /// appointment, so a former dietitian can appear) plus current dietitians with an active assignment.
    /// </summary>
    public required IReadOnlyList<string> DietitianNames { get; init; }

    /// <summary>
    /// FR-073. Current relationship, not appointment history: dietitians now in this clinic who have an active
    /// assignment with the client. Empty when the client is listed only through this clinic's appointments.
    /// </summary>
    public IReadOnlyList<string> AssignedDietitianNames { get; init; } = [];

    /// <summary>FR-073. True when <see cref="AssignedDietitianNames"/> is not empty.</summary>
    public bool HasCurrentAssignment { get; init; }

    /// <summary>Appointments recorded for this clinic (FR-073 stored ownership); Unresolved ones are not counted.</summary>
    public required int AppointmentCount { get; init; }
    public required int UpcomingBookedAppointmentCount { get; init; }
    public DateTime? NextAppointmentAt { get; init; }
    public DateTime? LastAppointmentAt { get; init; }
}

/// <summary>FR-072. One dietitian of the clinic: professional details only (no email or other contact data).</summary>
public sealed class ClinicDietitianSummary
{
    public required Guid DietitianId { get; init; }
    public required string Name { get; init; }
    public string? Specialization { get; init; }
    public required string VerificationStatus { get; init; }
    public required IReadOnlyList<string> Languages { get; init; }
    public required bool OffersOnline { get; init; }
    public required bool OffersInPerson { get; init; }

    /// <summary>Booked or PendingDeposit appointments that have not started. While above zero the dietitian cannot be removed.</summary>
    public required int UpcomingAppointmentCount { get; init; }
}

public sealed class ClinicDietitianRosterResponse
{
    public required Guid ClinicId { get; init; }
    public required IReadOnlyList<ClinicDietitianSummary> Items { get; init; }
}

/// <summary>FR-072. A dietitian who can be added: Verified and in no clinic.</summary>
public sealed class ClinicDietitianCandidate
{
    public required Guid DietitianId { get; init; }
    public required string Name { get; init; }
    public string? Specialization { get; init; }
    public required IReadOnlyList<string> Languages { get; init; }
    public required bool OffersOnline { get; init; }
    public required bool OffersInPerson { get; init; }
}

public sealed class ClinicDietitianCandidatesResponse
{
    public required Guid ClinicId { get; init; }
    public required IReadOnlyList<ClinicDietitianCandidate> Items { get; init; }

    /// <summary>More than 20 matched; the administrator should search by name.</summary>
    public required bool HasMore { get; init; }
}

public sealed class AddClinicDietitianRequest
{
    public Guid? DietitianId { get; init; }
}

/// <summary>FR-072 add or remove result: the changed dietitian and the clinic's updated roster.</summary>
public sealed class ClinicDietitianChangeResponse
{
    public required Guid ClinicId { get; init; }
    public required Guid DietitianId { get; init; }
    public required string Message { get; init; }
    public required IReadOnlyList<ClinicDietitianSummary> Items { get; init; }
}
