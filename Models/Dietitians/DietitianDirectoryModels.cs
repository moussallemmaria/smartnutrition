namespace SmartNutrition.Models.Dietitians;

// FR-060 Dietitian Search and Profiles. Verified dietitians only; the caller is the JWT subject.

public sealed class DietitianSearchRequest
{
    public string? Specialty { get; init; }
    public string? Language { get; init; }
    public decimal? MaxPrice { get; init; }

    // Required with MaxPrice: prices are compared only in the same currency (no conversion).
    public string? Currency { get; init; }
    public Guid? ClinicId { get; init; }

    // "Online" or "InPerson".
    public string? Mode { get; init; }

    // Only dietitians with an open slot starting within this many days.
    public int? AvailableWithinDays { get; init; }
}

public sealed class DietitianSummaryDto
{
    public required Guid DietitianId { get; init; }

    // Null until Scripts/ApplyDietitianPublicNames.sql is applied.
    public string? Name { get; init; }
    public string? Specialization { get; init; }
    public required IReadOnlyList<string> Languages { get; init; }
    public decimal? ConsultationPrice { get; init; }
    public string? ConsultationCurrency { get; init; }
    public Guid? ClinicId { get; init; }
    public string? ClinicName { get; init; }
    public required bool OffersOnline { get; init; }
    public required bool OffersInPerson { get; init; }
    public DateTime? NextAvailableAt { get; init; }
    public required int OpenSlotsNextTwoWeeks { get; init; }
}

public sealed class DietitianAvailabilityDto
{
    public required Guid AvailabilityId { get; init; }
    public required DateTime StartsAt { get; init; }
    public required DateTime EndsAt { get; init; }
    public required string Mode { get; init; }
}

public sealed class DietitianProfileDto
{
    public required DietitianSummaryDto Dietitian { get; init; }
    public string? ClinicAddress { get; init; }
    public required IReadOnlyList<DietitianAvailabilityDto> UpcomingAvailability { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
}

public sealed class DietitianSearchResponse
{
    public required IReadOnlyList<DietitianSummaryDto> Dietitians { get; init; }
    public required int TotalVerified { get; init; }
    public required DietitianFiltersDto Filters { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
}

// Filter choices that exist among verified dietitians, so the app never offers an empty filter.
public sealed class DietitianFiltersDto
{
    public required IReadOnlyList<string> Specialties { get; init; }
    public required IReadOnlyList<string> Languages { get; init; }
    public required IReadOnlyList<string> Currencies { get; init; }
    public required IReadOnlyList<DietitianClinicOption> Clinics { get; init; }
}

public sealed class DietitianClinicOption
{
    public required Guid ClinicId { get; init; }
    public required string Name { get; init; }
}
