namespace SmartNutrition.Models.Professional;

/// <summary>FR-063 booking slots + FR-064 offered consultation types for the dietitian.</summary>
public sealed class BookableAvailabilityListResponse
{
    public required Guid DietitianId { get; init; }
    public required string Mode { get; init; }
    /// <summary>FR-064. True when the dietitian profile offers Online consultations.</summary>
    public required bool OffersOnline { get; init; }
    /// <summary>FR-064. True when the dietitian profile offers InPerson consultations.</summary>
    public required bool OffersInPerson { get; init; }
    /// <summary>FR-064. Clinic address when InPerson is offered and a clinic is linked.</summary>
    public string? ClinicAddress { get; init; }
    public decimal? ConsultationPrice { get; init; }
    public string? ConsultationCurrency { get; init; }
    public decimal? RequiredDepositAmount { get; init; }
    public required IReadOnlyList<BookableAvailabilitySlotResponse> Items { get; init; }
}

public sealed class BookableAvailabilitySlotResponse
{
    public required Guid AvailabilityId { get; init; }
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public required string WindowMode { get; init; }
    public required string AppointmentMode { get; init; }
}

public sealed class CreateAppointmentBookingRequest
{
    public Guid DietitianId { get; init; }
    public Guid AvailabilityId { get; init; }
    /// <summary>Online or InPerson. Required when the window Mode is Either.</summary>
    public string Mode { get; init; } = "Online";
    /// <summary>Optional client idempotency key to prevent duplicate PendingDeposit rows.</summary>
    public string? IdempotencyKey { get; init; }
}

public sealed record AppointmentBookingResponse
{
    public required Guid AppointmentId { get; init; }
    public required Guid DietitianId { get; init; }
    public string? DietitianDisplayName { get; init; }
    /// <summary>Present on dietitian appointment lists. Never includes email.</summary>
    public Guid? ClientUserId { get; init; }
    /// <summary>Present on dietitian appointment lists when the client name is readable.</summary>
    public string? ClientDisplayName { get; init; }
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    /// <summary>Persisted appointment mode: Online or InPerson (FR-064).</summary>
    public required string Mode { get; init; }
    public required string Status { get; init; }
    public required decimal ConsultationPriceSnapshot { get; init; }
    public required string ConsultationCurrency { get; init; }
    public required decimal RequiredDepositAmount { get; init; }
    public Guid? PaymentId { get; init; }
    public string? PaymentStatus { get; init; }
    public string? PaymentMethod { get; init; }
    public bool IsolatedTestDeposit { get; init; }
    /// <summary>FR-064. Clinic address for InPerson appointments when the dietitian has a clinic.</summary>
    public string? ClinicAddress { get; init; }
    /// <summary>FR-064. Short trusted consultation detail for the persisted mode (no invented meeting links).</summary>
    public string? ConsultationDetail { get; init; }
}

public sealed class AppointmentBookingListResponse
{
    public required IReadOnlyList<AppointmentBookingResponse> Items { get; init; }
}

public sealed class PayAppointmentDepositRequest
{
    /// <summary>Card, Whish, or OMT — domain methods only.</summary>
    public string Method { get; init; } = "Card";

    /// <summary>
    /// Isolated/test settle only. When true and the host allows it, records a Succeeded
    /// AppointmentDeposit via the trusted backend without a real payment-provider charge.
    /// Never claim this is a live card/Whish/OMT transaction.
    /// </summary>
    public bool IsolatedTestSettle { get; init; }
}
