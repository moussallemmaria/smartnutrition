namespace SmartNutrition.Data;

// Catalog of Free and Premium rules. This does not charge a user.
public class SubscriptionPlan
{
    public Guid SubscriptionPlanID { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

// UsageLimit is null when the SRS does not give a number.
public class PlanEntitlement
{
    public Guid EntitlementID { get; set; }
    public Guid SubscriptionPlanID { get; set; }
    public string FeatureCode { get; set; } = string.Empty;
    public string AccessMode { get; set; } = string.Empty;
    public int? UsageLimit { get; set; }
}

// One use of a feature whose numeric Free-tier limit and usage window are still unset.
// Meal swaps stay in DailyMealSwapQuotas and are not recorded here.
// The proposed SQL script allows the owner and an admin to read a row.
// Inserts, updates, and deletes are reserved for the trusted server connection.
public class FeatureUsageEvent
{
    public Guid UsageEventID { get; set; }
    public Guid? UserID { get; set; }
    public string FeatureCode { get; set; } = string.Empty;
    public DateTime UsedAt { get; set; }
}

public class Subscription
{
    public Guid SubscriptionID { get; set; }
    public Guid? UserID { get; set; }
    public Guid SubscriptionPlanID { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string Status { get; set; } = "Active";

    /// <summary>FR-083: when the user cancelled renewal. Premium stays until EndDate; null = not cancelled.</summary>
    public DateTime? UserCancelledAt { get; set; }

    /// <summary>
    /// FR-083: when a platform administrator ended Premium early (UTC; set once with Status Cancelled, never
    /// changed). EndDate and the periods keep their original scheduled ends; history shows the effective end.
    /// </summary>
    public DateTime? AdminCancelledAt { get; set; }
}

/// <summary>
/// FR-083: one month added to a subscription, with its own source. A Paid period links its payment;
/// a Granted period records the administrator and reason (the audit log holds the full entry).
/// </summary>
public class SubscriptionPeriod
{
    public Guid SubscriptionPeriodID { get; set; }
    public Guid SubscriptionID { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string Source { get; set; } = "Paid";
    public Guid? PaymentID { get; set; }
    public Guid? GrantedByUserID { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
}

// A recorded payment. No card, Whish, or OMT integration is included.
public class Payment
{
    public Guid PaymentID { get; set; }
    public Guid? UserID { get; set; }
    public Guid? AppointmentID { get; set; }
    public Guid? SubscriptionID { get; set; }
    public Guid? ClinicID { get; set; }

    /// <summary>FR-075: the fee a ClinicPlatformFee payment pays; null for every other purpose.</summary>
    public Guid? ClinicPlatformFeeID { get; set; }

    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string? Provider { get; set; }
    public string? ProviderReference { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime CreatedAt { get; set; }

    // FR-069 payment attempts. All nullable (or zero) so existing rows are unchanged.

    /// <summary>Why the attempt ended as Failed or RefundPending (DomainRules.PaymentStatusReasons).</summary>
    public string? StatusReason { get; set; }

    /// <summary>When a Pending attempt stops being payable: the appointment's deposit hold end.</summary>
    public DateTime? AttemptExpiresAt { get; set; }

    /// <summary>When the backend last confirmed this payment's status directly with the provider.</summary>
    public DateTime? VerifiedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }

    /// <summary>The provider's void or refund reference once a RefundPending payment is Reversed.</summary>
    public string? ReversalReference { get; set; }

    /// <summary>How many times a void or refund has been attempted for a RefundPending payment.</summary>
    public int ReversalAttempts { get; set; }

    /// <summary>
    /// FR-069: when the simulated provider permanently lost the record of a RefundPending payment (an
    /// API restart), so its reversal can never be confirmed. Set once, never cleared; the payment stays
    /// RefundPending with its original StatusReason for manual reconciliation, and automatic reversal
    /// retries skip it. Not personal data.
    /// </summary>
    public DateTime? RecordLostAt { get; set; }
}

/// <summary>
/// FR-069 (BR-058): one accepted provider callback, kept so a replayed callback is ignored.
/// Holds no personal data: provider, the provider's event id, the matched payment and the outcome.
/// </summary>
public class PaymentCallbackEvent
{
    public Guid CallbackEventID { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string ProviderEventID { get; set; } = string.Empty;
    public Guid? PaymentID { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public DateTime ReceivedAt { get; set; }
}

/// <summary>
/// FR-070: one row per payment whose confirmation email was claimed, so a confirmation is sent at most once
/// however often callbacks or verifications repeat. Holds no address or other personal data.
/// </summary>
public class PaymentConfirmationEmail
{
    public Guid PaymentID { get; set; }
    public string Status { get; set; } = "Sending";
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
}

public class ClinicPlatformFee
{
    public Guid FeeID { get; set; }
    public Guid ClinicID { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string Status { get; set; } = "Due";
    public Guid? PaymentID { get; set; }

    // FR-075 (Scripts/ApplyPlatformClinicFees.sql). Amount, Currency, period, DueDate and ScheduleID are a
    // snapshot of the price in effect when the record was created and never change (BR-087, BR-090).

    /// <summary>The PlatformFeeSchedules row the amount was copied from.</summary>
    public Guid ScheduleID { get; set; }

    /// <summary>The 10th of the billing month (BR-082). Overdue is derived from it, never stored.</summary>
    public DateOnly DueDate { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? PaidAt { get; set; }

    /// <summary>The clinic administrator whose verified payment settled the fee.</summary>
    public Guid? PaidByUserID { get; set; }

    public DateTime? WaivedAt { get; set; }

    /// <summary>The System Administrator who waived the fee (stored role Admin, checked by the database).</summary>
    public Guid? WaivedByUserID { get; set; }

    public string? WaiverReason { get; set; }
}

/// <summary>
/// FR-075 append-only price history (BR-077, BR-087). The price for a month is the newest row whose
/// EffectiveMonth is on or before it. Written only by the trusted backend for a System Administrator.
/// </summary>
public class PlatformFeeSchedule
{
    public Guid ScheduleID { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";

    /// <summary>First day of the first billing month this price applies to.</summary>
    public DateOnly EffectiveMonth { get; set; }

    public Guid CreatedByUserID { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Notification
{
    public Guid NotificationID { get; set; }
    public Guid UserID { get; set; }
    public string Message { get; set; } = string.Empty;
    public string NotificationType { get; set; } = string.Empty;
    public DateTime? ScheduledAt { get; set; }
    public DateTime? SentAt { get; set; }
}

public class NotificationPreference
{
    public Guid UserID { get; set; }
    public string NotificationType { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public TimeOnly? PreferredTime { get; set; }
}
