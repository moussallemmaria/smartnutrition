namespace SmartNutrition.Models.Payments;

/// <summary>
/// FR-070 payment history, details and receipts. Every value comes from the stored payment and appointment
/// records. Card numbers, CVVs, expiry dates, wallet PINs and logins are never stored (BR-061), so they can
/// never appear here.
/// </summary>
public sealed class PaymentHistoryPageResponse
{
    /// <summary>How the caller sees payments: "User" (own payments), "Dietitian" or "ClinicAdmin".</summary>
    public string ViewerRole { get; set; } = string.Empty;
    public List<PaymentHistoryItemResponse> Items { get; set; } = [];
    public int Offset { get; set; }
    public int Limit { get; set; }
    public bool HasMore { get; set; }
}

public sealed class PaymentHistoryItemResponse
{
    public Guid PaymentId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string PurposeLabel { get; set; } = string.Empty;
    /// <summary>The stored status: Pending, Succeeded, Failed, RefundPending, Reversed or Refunded.</summary>
    public string Status { get; set; } = string.Empty;
    /// <summary>The stored reason, for Failed and RefundPending payments.</summary>
    public string? StatusReason { get; set; }
    /// <summary>Plain-language status, for example "Paid", "Declined", "Expired" or "Refund pending".</summary>
    public string StatusLabel { get; set; } = string.Empty;
    /// <summary>success, pending, failed or refund: how the app colours the status.</summary>
    public string StatusTone { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? VerifiedAt { get; set; }
    /// <summary>True for the simulated and isolated-test providers: no money moved.</summary>
    public bool IsTest { get; set; }
    /// <summary>A confirmation/receipt exists only for a Succeeded payment.</summary>
    public bool ReceiptAvailable { get; set; }
    /// <summary>The provider's reference. Shown only to the payer.</summary>
    public string? Reference { get; set; }
    public PaymentAppointmentSummary? Appointment { get; set; }

    /// <summary>FR-075: the monthly fee a Clinic Platform Fee payment was for.</summary>
    public PaymentPlatformFeeSummary? PlatformFee { get; set; }
}

/// <summary>FR-075: the billing period and stored status of the fee a payment was for.</summary>
public sealed class PaymentPlatformFeeSummary
{
    public Guid FeeId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public string PeriodLabel { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }
    public string FeeStatus { get; set; } = string.Empty;
    public string? ClinicName { get; set; }
}

public sealed class PaymentAppointmentSummary
{
    public Guid AppointmentId { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string Mode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? DietitianName { get; set; }
    /// <summary>The client's name: shown to the dietitian and clinic administrator only.</summary>
    public string? ClientName { get; set; }
    public decimal ConsultationPrice { get; set; }
    public string ConsultationCurrency { get; set; } = string.Empty;
    public decimal RequiredDepositAmount { get; set; }
}

public sealed class PaymentDetailResponse
{
    public string ViewerRole { get; set; } = string.Empty;
    public PaymentHistoryItemResponse Payment { get; set; } = new();
    /// <summary>One sentence explaining the status to the viewer.</summary>
    public string Explanation { get; set; } = string.Empty;
    public DateTime? UpdatedAt { get; set; }
}

public sealed class PaymentReceiptResponse
{
    /// <summary>Derived from the payment ID ("SN-" and its first 12 hex digits); not a separate stored number.</summary>
    public string ReceiptNumber { get; set; } = string.Empty;
    public Guid PaymentId { get; set; }
    public string Title { get; set; } = "Payment confirmation";
    /// <summary>The payer's name as stored on their account.</summary>
    public string? PaidBy { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string PurposeLabel { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    /// <summary>When the provider's answer was confirmed (falls back to the record's creation time).</summary>
    public DateTime PaidAt { get; set; }
    /// <summary>The provider's reference. Shown only to the payer.</summary>
    public string? Reference { get; set; }
    public bool IsTest { get; set; }
    public string? TestNotice { get; set; }
    public PaymentAppointmentSummary? Appointment { get; set; }
    /// <summary>FR-075: the monthly fee this payment settled.</summary>
    public PaymentPlatformFeeSummary? PlatformFee { get; set; }
    /// <summary>Consultation price minus this deposit, from the appointment's saved price.</summary>
    public decimal? RemainingAmount { get; set; }
}
