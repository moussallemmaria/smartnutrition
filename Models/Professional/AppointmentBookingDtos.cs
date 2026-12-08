namespace SmartNutrition.Models.Professional;

/// <summary>FR-063. Bookable Open availability windows after soft conflict filtering.</summary>
public sealed class BookableAvailabilityListResponse
{
    public required Guid DietitianId { get; init; }
    public required string Mode { get; init; }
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
    public required DateTimeOffset StartsAt { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public required string Mode { get; init; }
    public required string Status { get; init; }
    public required decimal ConsultationPriceSnapshot { get; init; }
    public required string ConsultationCurrency { get; init; }
    public required decimal RequiredDepositAmount { get; init; }
    public Guid? PaymentId { get; init; }
    public string? PaymentStatus { get; init; }
    public string? PaymentMethod { get; init; }
    public bool IsolatedTestDeposit { get; init; }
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
