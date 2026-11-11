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
}

// A recorded payment. No card, Whish, or OMT integration is included.
public class Payment
{
    public Guid PaymentID { get; set; }
    public Guid? UserID { get; set; }
    public Guid? AppointmentID { get; set; }
    public Guid? SubscriptionID { get; set; }
    public Guid? ClinicID { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string Method { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string? Provider { get; set; }
    public string? ProviderReference { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime CreatedAt { get; set; }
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
