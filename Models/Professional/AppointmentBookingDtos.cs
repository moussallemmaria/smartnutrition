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
    /// <summary>FR-065. The original appointment this one replaces, when it is a reschedule.</summary>
    public Guid? RescheduledFromAppointmentId { get; init; }
    /// <summary>FR-065. The replacement appointment, when this one was rescheduled.</summary>
    public Guid? RescheduledToAppointmentId { get; init; }
    /// <summary>FR-065. True when the caller may cancel this appointment now.</summary>
    public bool CanCancel { get; init; }
    /// <summary>FR-065. True when the caller may reschedule this appointment now (Regular User only).</summary>
    public bool CanReschedule { get; init; }
    /// <summary>FR-065. Last moment a Regular User may cancel a Booked appointment (start minus 24 hours).</summary>
    public DateTimeOffset? CancellationCutoffAt { get; init; }
    /// <summary>
    /// FR-065 deposit record outcome: Retained (user cancellation, non-refundable),
    /// RefundRecorded (dietitian cancellation; a database record only, no real money movement),
    /// TransferredToReplacement (rescheduled), TransferredFromOriginal, or null.
    /// This is the only deposit information a dietitian receives: PaymentId, PaymentStatus,
    /// PaymentMethod and IsolatedTestDeposit are always empty on dietitian responses.
    /// </summary>
    public string? DepositOutcome { get; init; }

    /// <summary>
    /// FR-068 (BR-052): for an unpaid PendingDeposit appointment, when its 30-minute hold ends
    /// (or its start time, if sooner). Null for any other status.
    /// </summary>
    public DateTimeOffset? HoldExpiresAt { get; init; }

    /// <summary>
    /// FR-068: true when a PendingDeposit hold has already ended but the background sweep has not yet
    /// cancelled it. It can no longer be paid and no longer reserves the time.
    /// </summary>
    public bool HoldExpired { get; init; }
}

/// <summary>FR-065. Move a Booked appointment to another open window of the same dietitian.</summary>
public sealed class RescheduleAppointmentRequest
{
    public Guid AvailabilityId { get; init; }
    /// <summary>Online or InPerson. Defaults to the original appointment mode when empty.</summary>
    public string? Mode { get; init; }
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
