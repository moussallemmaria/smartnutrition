namespace SmartNutrition.Models.PlatformFees;

// FR-075 Platform Clinic Fee. Amounts and currency always come from the stored fee record or price
// schedule; no client value is trusted. Overdue is derived (Due and past the due date), never stored.

/// <summary>One monthly fee record as shown to a clinic administrator or the System Administrator.</summary>
public sealed class PlatformFeeItemResponse
{
    public Guid FeeId { get; set; }
    public Guid ClinicId { get; set; }
    public string? ClinicName { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }

    /// <summary>For example "December 2026".</summary>
    public string PeriodLabel { get; set; } = string.Empty;

    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public DateOnly DueDate { get; set; }

    /// <summary>Stored status: Due, Paid or Waived.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Due, Overdue, Paid or Waived.</summary>
    public string DisplayStatus { get; set; } = string.Empty;

    public bool IsOverdue { get; set; }
    public DateTime? PaidAt { get; set; }
    public string? PaidByName { get; set; }
    public DateTime? WaivedAt { get; set; }
    public string? WaivedByName { get; set; }
    public string? WaiverReason { get; set; }

    /// <summary>The payment that settled the fee (its FR-070 receipt), when Paid.</summary>
    public Guid? PaymentId { get; set; }

    public bool ReceiptAvailable { get; set; }

    /// <summary>A payment attempt for this fee is still Pending (the fee stays Due until it is verified).</summary>
    public bool PaymentInProgress { get; set; }

    /// <summary>Clinic administrator only: the fee is Due and can be paid.</summary>
    public bool CanPay { get; set; }

    /// <summary>System Administrator only: the fee is Due with no Pending attempt and can be waived.</summary>
    public bool CanWaive { get; set; }

    /// <summary>Number of payment attempts recorded for this fee (all outcomes).</summary>
    public int PaymentAttempts { get; set; }
}

/// <summary>GET api/clinic-admin/clinics/{clinicId}/platform-fees.</summary>
public sealed class ClinicPlatformFeesResponse
{
    public Guid ClinicId { get; set; }
    public string ClinicName { get; set; } = string.Empty;

    /// <summary>Today in Asia/Beirut (BR-080).</summary>
    public DateOnly Today { get; set; }

    public DateOnly CurrentMonth { get; set; }
    public DateOnly BillingStartMonth { get; set; }

    /// <summary>The fee for the current month, when one applies.</summary>
    public PlatformFeeItemResponse? Current { get; set; }

    /// <summary>Every fee record of the clinic, newest period first.</summary>
    public List<PlatformFeeItemResponse> Fees { get; set; } = [];

    /// <summary>Why there is no current fee yet (billing starts later, or no price is configured).</summary>
    public string? Notice { get; set; }
}

public sealed class PlatformFeeScheduleItemResponse
{
    public Guid ScheduleId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public DateOnly EffectiveMonth { get; set; }
    public string EffectiveMonthLabel { get; set; } = string.Empty;
    public string? CreatedByName { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Current (in effect this month), Upcoming, Replaced (a later row for the same month), or Past.</summary>
    public string State { get; set; } = string.Empty;
}

/// <summary>GET api/admin/platform-fees/schedule.</summary>
public sealed class PlatformFeeScheduleResponse
{
    public DateOnly CurrentMonth { get; set; }
    public PlatformFeeScheduleItemResponse? Current { get; set; }
    public List<PlatformFeeScheduleItemResponse> History { get; set; } = [];

    /// <summary>The earliest month a new price may start in (BR-087).</summary>
    public DateOnly EarliestEffectiveMonth { get; set; }

    public DateOnly LatestEffectiveMonth { get; set; }
    public string Currency { get; set; } = "USD";
    public decimal MaxAmount { get; set; }
}

/// <summary>POST api/admin/platform-fees/schedule.</summary>
public sealed class ConfigurePlatformFeeRequest
{
    public decimal? Amount { get; set; }

    /// <summary>yyyy-MM, Asia/Beirut billing month.</summary>
    public string? EffectiveMonth { get; set; }
}

/// <summary>GET api/admin/platform-fees.</summary>
public sealed class AdminPlatformFeesResponse
{
    public DateOnly Today { get; set; }
    public DateOnly CurrentMonth { get; set; }
    public List<PlatformFeeClinicOption> Clinics { get; set; } = [];
    public List<PlatformFeeItemResponse> Fees { get; set; } = [];
    public int DueCount { get; set; }
    public int OverdueCount { get; set; }
    public int PaidCount { get; set; }
    public int WaivedCount { get; set; }
}

public sealed class PlatformFeeClinicOption
{
    public Guid ClinicId { get; set; }
    public string ClinicName { get; set; } = string.Empty;
    public DateOnly BillingStartMonth { get; set; }
}

/// <summary>POST api/admin/platform-fees/{feeId}/waive.</summary>
public sealed class WaivePlatformFeeRequest
{
    public string? Reason { get; set; }
}

/// <summary>POST api/clinic-admin/clinics/{clinicId}/platform-fees/{feeId}/payment-attempts.</summary>
public sealed class StartPlatformFeePaymentRequest
{
    public string? Method { get; set; }
}

/// <summary>A fee payment attempt (FR-069 attempt rules applied to FR-075).</summary>
public sealed class PlatformFeeAttemptResponse
{
    public Guid PaymentId { get; set; }
    public Guid FeeId { get; set; }
    public Guid ClinicId { get; set; }
    public string Method { get; set; } = string.Empty;
    public string? Provider { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? StatusReason { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public DateTime? AttemptExpiresAt { get; set; }

    /// <summary>Only on start or resume of a Pending attempt.</summary>
    public string? CheckoutPath { get; set; }

    public bool IsTest { get; set; }
    public string? TestLabel { get; set; }

    /// <summary>The fee's stored status after this attempt: Due, Paid or Waived.</summary>
    public string FeeStatus { get; set; } = string.Empty;

    public bool RecordLost { get; set; }
    public string? ReversalLabel { get; set; }
    public string? Notice { get; set; }
}
