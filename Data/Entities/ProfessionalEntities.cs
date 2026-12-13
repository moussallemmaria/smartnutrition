namespace SmartNutrition.Data;

public class Clinic
{
    public Guid ClinicID { get; set; }
    public string ClinicName { get; set; } = string.Empty;
    public string? Address { get; set; }
    public Guid ManagerUserID { get; set; }
}

// DietitianID is the same value as Users.UserID.
public class Dietitian
{
    public Guid DietitianID { get; set; }
    public string? Specialization { get; set; }
    public string VerificationStatus { get; set; } = "Pending";

    // FR-067. One price and one currency cover both online and in-person visits.
    // No currency is assumed. The code is stored only when a price is stored.
    public decimal? ConsultationPrice { get; set; }
    public string? ConsultationCurrency { get; set; }
    public Guid? ClinicID { get; set; }
    public bool OffersOnline { get; set; }
    public bool OffersInPerson { get; set; }
}

public class DietitianLanguage
{
    public Guid DietitianID { get; set; }
    public string LanguageName { get; set; } = string.Empty;
}

public class DietitianAvailability
{
    public Guid AvailabilityID { get; set; }
    public Guid DietitianID { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string Mode { get; set; } = "Either";
    public string Status { get; set; } = "Open";
}

public class ClientAssignment
{
    public Guid DietitianID { get; set; }
    public Guid UserID { get; set; }
    public DateTime AssignedAt { get; set; }
    public string Status { get; set; } = "Active";
}

public class Appointment
{
    public Guid AppointmentID { get; set; }
    public Guid? UserID { get; set; }
    public Guid DietitianID { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string Mode { get; set; } = "Online";
    public string Status { get; set; } = "PendingDeposit";

    // Copy of the dietitian price at booking. The deposit is half of this amount
    // in the same currency. No currency is assumed and none is invented for old rows.
    public decimal ConsultationPriceSnapshot { get; set; }
    public string ConsultationCurrency { get; set; } = string.Empty;
    public decimal RequiredDepositAmount { get; set; }
    public Guid? RescheduledFromAppointmentID { get; set; }

    // FR-068: when the row was inserted (database clock_timestamp(), set by trigger). Starts the
    // 30-minute deposit hold. Null for appointments created before FR-068; nothing is invented for them.
    public DateTime? CreatedAt { get; set; }

    public Appointment? RescheduledFrom { get; set; }
}
