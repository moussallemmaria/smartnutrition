namespace SmartNutrition.Models.Dietitians;

// FR-076 Independent Dietitian Accounts. Request models bind only the fields listed here: a role, a verification
// status, a clinic, a reviewer or a decision is never read from a request.

/// <summary>An applicant's own application (POST api/account/dietitian-application).</summary>
public sealed class SubmitDietitianApplicationRequest
{
    public string? FullName { get; init; }
    public string? Specialization { get; init; }
    public IReadOnlyList<string>? Languages { get; init; }
    public bool OffersOnline { get; init; }
    public bool OffersInPerson { get; init; }
    public string? ProfessionalDescription { get; init; }
}

/// <summary>Rejection by a System Administrator (POST api/admin/dietitian-applications/{id}/reject).</summary>
public sealed class RejectDietitianApplicationRequest
{
    public string? Reason { get; init; }
}

/// <summary>The caller's account state for routing: none, an application (any status), or an existing account.</summary>
public sealed class DietitianApplicationStatusResponse
{
    /// <summary>None (no application, no account), Application, RegularAccount or DietitianAccount.</summary>
    public string AccountState { get; init; } = "None";

    /// <summary>The caller's latest application, if any.</summary>
    public DietitianApplicationView? Application { get; init; }

    /// <summary>True when the caller may submit a new application now.</summary>
    public bool CanApply { get; init; }
}

/// <summary>An application as its applicant sees it: the details they submitted and the outcome.</summary>
public sealed class DietitianApplicationView
{
    public Guid ApplicationId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Specialization { get; init; } = string.Empty;
    public IReadOnlyList<string> Languages { get; init; } = [];
    public bool OffersOnline { get; init; }
    public bool OffersInPerson { get; init; }
    public string? ProfessionalDescription { get; init; }
    public string Status { get; init; } = "Pending";
    public DateTimeOffset SubmittedAt { get; init; }
    public DateTimeOffset? ReviewedAt { get; init; }
    public string? RejectionReason { get; init; }
}

/// <summary>An application as the System Administrator sees it, with the reviewer's name once decided.</summary>
public sealed class AdminDietitianApplicationItem
{
    public Guid ApplicationId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Specialization { get; init; } = string.Empty;
    public IReadOnlyList<string> Languages { get; init; } = [];
    public bool OffersOnline { get; init; }
    public bool OffersInPerson { get; init; }
    public string? ProfessionalDescription { get; init; }
    public string Status { get; init; } = "Pending";
    public DateTimeOffset SubmittedAt { get; init; }
    public DateTimeOffset? ReviewedAt { get; init; }
    public string? ReviewedByName { get; init; }
    public string? RejectionReason { get; init; }
}

public sealed class AdminDietitianApplicationsResponse
{
    public IReadOnlyList<AdminDietitianApplicationItem> Applications { get; init; } = [];
    public int PendingCount { get; init; }
}

/// <summary>A dietitian's own professional profile (GET/PUT api/account/dietitian-profile).</summary>
public sealed class DietitianOwnProfileResponse
{
    public Guid DietitianId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string VerificationStatus { get; init; } = "Pending";

    /// <summary>Independent (no clinic) or ClinicMember.</summary>
    public string Affiliation { get; init; } = "Independent";
    public string? ClinicName { get; init; }

    /// <summary>"Independent dietitian" or "Member of {clinic}".</summary>
    public string AffiliationLabel { get; init; } = string.Empty;
    public string? Specialization { get; init; }
    public IReadOnlyList<string> Languages { get; init; } = [];
    public bool OffersOnline { get; init; }
    public bool OffersInPerson { get; init; }
    public bool CanEdit { get; init; }
}

/// <summary>The professional fields a Verified dietitian may change. Nothing else is bound.</summary>
public sealed class UpdateDietitianProfileRequest
{
    public string? Specialization { get; init; }
    public IReadOnlyList<string>? Languages { get; init; }
    public bool OffersOnline { get; init; }
    public bool OffersInPerson { get; init; }
}
