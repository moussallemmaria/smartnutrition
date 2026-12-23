namespace SmartNutrition.Models.Professional;

/// <summary>FR-060 public-safe dietitian summary for Regular User browsing.</summary>
public sealed class DietitianSummaryResponse
{
    public required Guid DietitianId { get; init; }
    public string? FullName { get; init; }
    public string? Specialization { get; init; }
    public required IReadOnlyList<string> Languages { get; init; }
    public decimal? ConsultationPrice { get; init; }
    public string? ConsultationCurrency { get; init; }
    public bool OffersOnline { get; init; }
    public bool OffersInPerson { get; init; }
    public Guid? ClinicId { get; init; }
    public string? ClinicName { get; init; }
    public string? ClinicAddress { get; init; }
    public bool HasOpenAvailability { get; init; }
    public DateTimeOffset? NextAvailableAt { get; init; }
}

public sealed class DietitianAvailabilityWindowResponse
{
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public required string Mode { get; init; }
}

/// <summary>FR-060 public profile detail. Never includes email or private user data.</summary>
public sealed class DietitianProfileResponse
{
    public required Guid DietitianId { get; init; }
    public string? FullName { get; init; }
    public string? Specialization { get; init; }
    public required string VerificationStatus { get; init; }
    public required IReadOnlyList<string> Languages { get; init; }
    public decimal? ConsultationPrice { get; init; }
    public string? ConsultationCurrency { get; init; }
    public bool OffersOnline { get; init; }
    public bool OffersInPerson { get; init; }
    public Guid? ClinicId { get; init; }
    public string? ClinicName { get; init; }
    public string? ClinicAddress { get; init; }
    public required IReadOnlyList<DietitianAvailabilityWindowResponse> UpcomingAvailability { get; init; }
}

public sealed class DietitianListResponse
{
    public required IReadOnlyList<DietitianSummaryResponse> Items { get; init; }
    /// <summary>
    /// Verified dietitian rows before optional browse filters.
    /// Distinguishes an empty catalog from filter-only misses (FR-060).
    /// </summary>
    public int TotalVerified { get; init; }
}

/// <summary>Query filters for FR-060 browse. All optional.</summary>
public sealed class DietitianBrowseQuery
{
    public string? Q { get; init; }
    public string? Specialty { get; init; }
    public string? Language { get; init; }
    public string? Clinic { get; init; }
    public bool? OffersOnline { get; init; }
    public bool? OffersInPerson { get; init; }
    public bool? HasOpenAvailability { get; init; }
    public decimal? MaxPrice { get; init; }
    public string? Currency { get; init; }
}
