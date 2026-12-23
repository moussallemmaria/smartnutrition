namespace SmartNutrition.Data;

public class Clinic
{
    public Guid ClinicID { get; set; }
    public string ClinicName { get; set; } = string.Empty;
    public string? Address { get; set; }
    public Guid ManagerUserID { get; set; }

    /// <summary>
    /// FR-075 (BR-081): first billed month. Set by the database (go-live month for clinics that existed when
    /// FR-075 was applied, otherwise the month after creation) and never changed.
    /// </summary>
    public DateOnly BillingStartMonth { get; set; }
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

    // FR-073: the clinic the appointment belongs to, recorded when it is created (database trigger
    // appointments_clinic_ownership). Never changed afterwards. NULL for Independent and Unresolved.
    public Guid? ClinicID { get; set; }

    // FR-073: where ClinicID comes from. Booking (clinic recorded at booking), Independent (the
    // dietitian had no clinic at booking) or Unresolved (created before clinic ownership was recorded).
    public string ClinicAttribution { get; set; } = "Unresolved";

    public Appointment? RescheduledFrom { get; set; }
}

/// <summary>
/// FR-073. Append-only history of Dietitians.ClinicID, written only by the database trigger
/// dietitians_record_clinic_change. A Baseline row records a membership observed when the FR-073
/// script was applied; it is not the date the dietitian joined.
/// </summary>
public class DietitianClinicChange
{
    public Guid ChangeID { get; set; }
    public Guid DietitianID { get; set; }
    public Guid? PreviousClinicID { get; set; }
    public Guid? NewClinicID { get; set; }
    public DateTime ChangedAt { get; set; }
    public Guid? ChangedByUserID { get; set; }
    public string Source { get; set; } = "ClinicAdmin";
}

/// <summary>
/// FR-073. Append-only history of DietitianAvailability changes, written only by the database trigger
/// dietitian_availability_record_change, for the dietitian's own flow and the clinic administrator's.
/// </summary>
public class DietitianAvailabilityChange
{
    public Guid ChangeID { get; set; }
    public Guid AvailabilityID { get; set; }
    public Guid DietitianID { get; set; }
    public string Action { get; set; } = "Created";
    public Guid? ActorUserID { get; set; }
    public string ActorType { get; set; } = "Dietitian";
    public DateTime ChangedAt { get; set; }
    public DateTime? PreviousStartsAt { get; set; }
    public DateTime? PreviousEndsAt { get; set; }
    public string? PreviousMode { get; set; }
    public string? PreviousStatus { get; set; }
    public DateTime? NewStartsAt { get; set; }
    public DateTime? NewEndsAt { get; set; }
    public string? NewMode { get; set; }
    public string? NewStatus { get; set; }
}

// FR-076: an application to become an independent dietitian. ApplicantUserID is the applicant's Supabase Auth
// identity (auth.users.id); the applicant has no Users row until a System Administrator approves the application.
// Written only by the trusted backend; the database (Scripts/ApplyDietitianApplications.sql) refuses every other
// writer, keeps the applicant's details immutable and never deletes a row.
public class DietitianApplication
{
    public Guid ApplicationID { get; set; }
    public Guid ApplicantUserID { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Specialization { get; set; } = string.Empty;

    // Languages as one ", "-separated list of validated names (letters, spaces, hyphens and apostrophes only).
    public string Languages { get; set; } = string.Empty;
    public bool OffersOnline { get; set; }
    public bool OffersInPerson { get; set; }
    public string? ProfessionalDescription { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime SubmittedAt { get; set; }
    public Guid? ReviewedByUserID { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? RejectionReason { get; set; }
}
