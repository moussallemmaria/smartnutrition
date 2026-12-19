using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Dietitians;
using SmartNutrition.PlatformFees;

namespace SmartNutrition.Professional;

/// <summary>
/// FR-076 Independent Dietitian Accounts (BR-095 to BR-104).
/// <list type="bullet">
/// <item>A person registers a new, separate Supabase Auth account and submits one application with their
/// professional details. The application is stored Pending. It grants nothing: the applicant has no Users row, so
/// no stored role, and every dietitian or Regular User endpoint refuses the account (BR-095, BR-096, BR-097).</item>
/// <item>An account that already has a Users row (a Regular User, dietitian, clinic administrator or System
/// Administrator) cannot apply: dietitian activity needs a separate account and e-mail address (BR-096).</item>
/// <item>Only the stored System Administrator role (Admin) lists, approves or rejects applications. "Approve &amp;
/// Verify" creates, in one trusted transaction, the Users row with role Dietitian, the Dietitians row as Verified
/// with no clinic (an independent dietitian), and the languages, then records the decision with the reviewing
/// administrator and the time. Rejection needs a reason. A decided application never changes again (BR-098 to
/// BR-101).</item>
/// <item>Applications are never deleted; a rejected applicant may submit a new application (BR-102).</item>
/// </list>
/// Everything runs on the trusted login with the applicant or administrator filter in every statement. The
/// database (Scripts/ApplyDietitianApplications.sql) enforces the same rules and re-checks the declared administrator.
/// </summary>
public sealed partial class DietitianApplicationService
{
    public const int NameMinLength = 2;
    public const int NameMaxLength = 120;
    public const int SpecializationMinLength = 2;
    public const int SpecializationMaxLength = 120;
    public const int LanguageMinLength = 2;
    public const int LanguageMaxLength = 40;
    public const int MaxLanguages = 10;
    public const int DescriptionMaxLength = 1000;
    public const int ReasonMinLength = 3;
    public const int ReasonMaxLength = 500;
    public const int MaxListed = 200;

    public const string AccountNone = "None";
    public const string AccountApplication = "Application";
    public const string AccountRegular = "RegularAccount";
    public const string AccountDietitian = "DietitianAccount";

    public static class Messages
    {
        public const string Unavailable = "Dietitian applications are temporarily unavailable. Please try again shortly.";
        public const string Invalid = "Check the application details.";
        public const string NameRequired = "Enter your full name (2 to 120 characters).";
        public const string SpecializationRequired = "Enter your specialization (2 to 120 characters).";
        public const string LanguagesRequired = "Add at least one language you consult in (up to 10).";
        public const string LanguageInvalid = "Use letters, spaces, hyphens or apostrophes for each language (2 to 40 characters).";
        public const string ModesRequired = "Choose online, in-person or both.";
        public const string DescriptionTooLong = "Keep the professional description to 1,000 characters.";
        public const string ControlCharacters = "Remove special control characters.";
        public const string EmailMissing = "Your account has no e-mail address. Sign in again and retry.";
        public const string ExistingAccount =
            "This e-mail is already used by a SmartNutrition account. Register as a dietitian with a separate account and e-mail address.";
        public const string AlreadyPending = "Your application is already waiting for review.";
        public const string AlreadyApproved = "Your application was already approved. Sign in to use your dietitian account.";
        public const string AdminForbidden = "Dietitian applications are reviewed by the System Administrator.";
        public const string NotFound = "This application was not found.";
        public const string AlreadyReviewedApproved = "This application was already approved.";
        public const string AlreadyReviewedRejected = "This application was already rejected.";
        public const string AccountExists = "An account already exists for this applicant, so it cannot be approved.";
        public const string ReasonRequired = "Enter the reason for the rejection (3 to 500 characters).";
        public const string StatusInvalid = "Choose Pending, Approved or Rejected.";
    }

    private static readonly string[] RefusalCodes =
    [
        "dietitian_application_requires_trusted_backend", "dietitian_application_already_reviewed",
        "dietitian_application_requires_system_administrator", "dietitian_application_applicant_has_account",
        "dietitian_application_details_are_immutable", "dietitian_application_approval_incomplete",
        "UX_DietitianApplications_OnePendingPerApplicant", "UX_DietitianApplications_OneApprovedPerApplicant",
    ];

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;

    public DietitianApplicationService(ITrustedDatabase trusted, TimeProvider clock)
    {
        _trusted = trusted;
        _clock = clock;
    }

    // ------------------------------------------------------------------ applicant

    /// <summary>The caller's account state and latest application (never another person's).</summary>
    public async Task<ClinicManagementResult<DietitianApplicationStatusResponse>> GetOwnStatusAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var response = await BuildStatusAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<DietitianApplicationStatusResponse>.Ok(response);
    }

    /// <summary>Submits the caller's application as Pending. The e-mail comes from the validated token only.</summary>
    public async Task<ClinicManagementResult<DietitianApplicationStatusResponse>> SubmitAsync(
        Guid userId,
        string? tokenEmail,
        SubmitDietitianApplicationRequest? request,
        CancellationToken cancellationToken)
    {
        var errors = Validate(request, out var details);
        var email = tokenEmail?.Trim();
        if (string.IsNullOrEmpty(email))
        {
            errors["email"] = [Messages.EmailMissing];
        }

        if (errors.Count > 0)
        {
            return Fail<DietitianApplicationStatusResponse>(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            await LockApplicantAsync(db, userId, cancellationToken);

            if (await db.Users.AsNoTracking().AnyAsync(user => user.UserID == userId, cancellationToken)
                || await db.Users.AsNoTracking().AnyAsync(user => user.Email.ToLower() == email!.ToLower(), cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<DietitianApplicationStatusResponse>(ClinicManagementOutcome.Conflict, Messages.ExistingAccount);
            }

            var existing = await db.DietitianApplications.AsNoTracking()
                .Where(item => item.ApplicantUserID == userId
                    && (item.Status == DomainRules.DietitianApplicationStatuses.Pending
                        || item.Status == DomainRules.DietitianApplicationStatuses.Approved))
                .Select(item => item.Status)
                .FirstOrDefaultAsync(cancellationToken);
            if (existing is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<DietitianApplicationStatusResponse>(
                    ClinicManagementOutcome.Conflict,
                    existing == DomainRules.DietitianApplicationStatuses.Pending ? Messages.AlreadyPending : Messages.AlreadyApproved);
            }

            db.DietitianApplications.Add(new DietitianApplication
            {
                ApplicationID = Guid.NewGuid(),
                ApplicantUserID = userId,
                FullName = details.FullName,
                Email = email!,
                Specialization = details.Specialization,
                Languages = string.Join(", ", details.Languages),
                OffersOnline = details.OffersOnline,
                OffersInPerson = details.OffersInPerson,
                ProfessionalDescription = details.Description,
                Status = DomainRules.DietitianApplicationStatuses.Pending,
                SubmittedAt = _clock.GetUtcNow().UtcDateTime,
            });
            await db.SaveChangesAsync(cancellationToken);
            var response = await BuildStatusAsync(db, userId, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<DietitianApplicationStatusResponse>.Ok(response);
        }
        catch (Exception exception) when (DatabaseRefusal(exception) is { } code)
        {
            return code switch
            {
                "dietitian_application_applicant_has_account" =>
                    Fail<DietitianApplicationStatusResponse>(ClinicManagementOutcome.Conflict, Messages.ExistingAccount),
                "UX_DietitianApplications_OneApprovedPerApplicant" =>
                    Fail<DietitianApplicationStatusResponse>(ClinicManagementOutcome.Conflict, Messages.AlreadyApproved),
                _ => Fail<DietitianApplicationStatusResponse>(ClinicManagementOutcome.Conflict, Messages.AlreadyPending),
            };
        }
    }

    // ------------------------------------------------------------------ System Administrator

    /// <summary>Applications for review, Pending first and oldest first; <paramref name="status"/> filters.</summary>
    public async Task<ClinicManagementResult<AdminDietitianApplicationsResponse>> ListAsync(
        Guid adminId,
        string? status,
        CancellationToken cancellationToken)
    {
        string? filter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            filter = DomainRules.DietitianApplicationStatuses.All
                .FirstOrDefault(item => string.Equals(item, status.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        if (!await PlatformFeeService.IsSystemAdminAsync(db, adminId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<AdminDietitianApplicationsResponse>(ClinicManagementOutcome.Forbidden, Messages.AdminForbidden);
        }

        if (!string.IsNullOrWhiteSpace(status) && filter is null)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<AdminDietitianApplicationsResponse>(
                ClinicManagementOutcome.Invalid,
                Messages.Invalid,
                new Dictionary<string, string[]> { ["status"] = [Messages.StatusInvalid] });
        }

        var query = db.DietitianApplications.AsNoTracking();
        if (filter is not null)
        {
            query = query.Where(item => item.Status == filter);
        }

        var rows = await query
            .OrderBy(item => item.Status == DomainRules.DietitianApplicationStatuses.Pending ? 0 : 1)
            .ThenBy(item => item.Status == DomainRules.DietitianApplicationStatuses.Pending ? item.SubmittedAt : DateTime.MinValue)
            .ThenByDescending(item => item.ReviewedAt)
            .Take(MaxListed)
            .ToListAsync(cancellationToken);
        var reviewerIds = rows.Where(item => item.ReviewedByUserID is not null).Select(item => item.ReviewedByUserID!.Value).Distinct().ToList();
        var names = reviewerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking()
                .Where(user => reviewerIds.Contains(user.UserID))
                .ToDictionaryAsync(user => user.UserID, user => user.FullName, cancellationToken);
        var pending = await db.DietitianApplications.AsNoTracking()
            .CountAsync(item => item.Status == DomainRules.DietitianApplicationStatuses.Pending, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<AdminDietitianApplicationsResponse>.Ok(new AdminDietitianApplicationsResponse
        {
            Applications = rows.Select(row => MapAdmin(row, names)).ToList(),
            PendingCount = pending,
        });
    }

    /// <summary>
    /// "Approve &amp; Verify": creates the independent dietitian account (role Dietitian, Verified, no clinic) and records
    /// the decision, all in one transaction. Refused unless the application is still Pending.
    /// </summary>
    public Task<ClinicManagementResult<AdminDietitianApplicationItem>> ApproveAsync(
        Guid adminId,
        Guid applicationId,
        CancellationToken cancellationToken) =>
        DecideAsync(adminId, applicationId, approve: true, reason: null, cancellationToken);

    /// <summary>Rejects a Pending application with a reason. No account or role is created.</summary>
    public Task<ClinicManagementResult<AdminDietitianApplicationItem>> RejectAsync(
        Guid adminId,
        Guid applicationId,
        RejectDietitianApplicationRequest? request,
        CancellationToken cancellationToken) =>
        DecideAsync(adminId, applicationId, approve: false, reason: request?.Reason, cancellationToken);

    private async Task<ClinicManagementResult<AdminDietitianApplicationItem>> DecideAsync(
        Guid adminId,
        Guid applicationId,
        bool approve,
        string? reason,
        CancellationToken cancellationToken)
    {
        var trimmed = reason?.Trim();
        string? reasonError = approve
            ? null
            : string.IsNullOrEmpty(trimmed) || trimmed.Length < ReasonMinLength || trimmed.Length > ReasonMaxLength
                ? Messages.ReasonRequired
                : trimmed.Any(char.IsControl) ? Messages.ControlCharacters
                : null;

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            if (!await PlatformFeeService.IsSystemAdminAsync(db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<AdminDietitianApplicationItem>(ClinicManagementOutcome.Forbidden, Messages.AdminForbidden);
            }

            if (reasonError is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<AdminDietitianApplicationItem>(
                    ClinicManagementOutcome.Invalid, Messages.Invalid, new Dictionary<string, string[]> { ["reason"] = [reasonError] });
            }

            await LockApplicationAsync(db, applicationId, cancellationToken);
            var application = await db.DietitianApplications
                .FirstOrDefaultAsync(item => item.ApplicationID == applicationId, cancellationToken);
            if (application is null)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<AdminDietitianApplicationItem>(ClinicManagementOutcome.NotFound, Messages.NotFound);
            }

            if (application.Status != DomainRules.DietitianApplicationStatuses.Pending)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<AdminDietitianApplicationItem>(
                    ClinicManagementOutcome.Conflict,
                    application.Status == DomainRules.DietitianApplicationStatuses.Approved
                        ? Messages.AlreadyReviewedApproved
                        : Messages.AlreadyReviewedRejected);
            }

            var now = _clock.GetUtcNow().UtcDateTime;
            await PlatformFeeActorSession.DeclareSystemAdminAsync(db, adminId, cancellationToken);
            if (approve)
            {
                if (await db.Users.AsNoTracking().AnyAsync(user => user.UserID == application.ApplicantUserID, cancellationToken)
                    || await db.Dietitians.AsNoTracking().AnyAsync(item => item.DietitianID == application.ApplicantUserID, cancellationToken))
                {
                    await scope.CommitAsync(cancellationToken);
                    return Fail<AdminDietitianApplicationItem>(ClinicManagementOutcome.Conflict, Messages.AccountExists);
                }

                // The account first (role Dietitian, Verified, no clinic), then the decision: the database refuses an
                // Approved application without that account.
                db.Users.Add(new User
                {
                    UserID = application.ApplicantUserID,
                    FullName = application.FullName,
                    Email = application.Email,
                    Role = DomainRules.Roles.Dietitian,
                    CreatedAt = now,
                });
                db.Dietitians.Add(new Dietitian
                {
                    DietitianID = application.ApplicantUserID,
                    Specialization = application.Specialization,
                    VerificationStatus = "Verified",
                    ClinicID = null,
                    OffersOnline = application.OffersOnline,
                    OffersInPerson = application.OffersInPerson,
                });
                foreach (var language in SplitLanguages(application.Languages))
                {
                    db.DietitianLanguages.Add(new DietitianLanguage
                    {
                        DietitianID = application.ApplicantUserID,
                        LanguageName = language,
                    });
                }

                await db.SaveChangesAsync(cancellationToken);
                application.Status = DomainRules.DietitianApplicationStatuses.Approved;
            }
            else
            {
                application.Status = DomainRules.DietitianApplicationStatuses.Rejected;
                application.RejectionReason = trimmed;
            }

            application.ReviewedByUserID = adminId;
            application.ReviewedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            await db.Entry(application).ReloadAsync(cancellationToken); // the database sets ReviewedAt
            var reviewer = await db.Users.AsNoTracking()
                .Where(user => user.UserID == adminId)
                .Select(user => user.FullName)
                .FirstOrDefaultAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminDietitianApplicationItem>.Ok(
                MapAdmin(application, reviewer is null ? new Dictionary<Guid, string>() : new Dictionary<Guid, string> { [adminId] = reviewer }));
        }
        catch (Exception exception) when (DatabaseRefusal(exception) is { } code)
        {
            return code switch
            {
                "dietitian_application_requires_system_administrator" =>
                    Fail<AdminDietitianApplicationItem>(ClinicManagementOutcome.Forbidden, Messages.AdminForbidden),
                "dietitian_application_applicant_has_account" or "UX_DietitianApplications_OneApprovedPerApplicant" =>
                    Fail<AdminDietitianApplicationItem>(ClinicManagementOutcome.Conflict, Messages.AccountExists),
                _ => Fail<AdminDietitianApplicationItem>(ClinicManagementOutcome.Conflict, Messages.AlreadyReviewedApproved),
            };
        }
    }

    // ------------------------------------------------------------------ shared

    internal sealed record ApplicationDetails(
        string FullName,
        string Specialization,
        IReadOnlyList<string> Languages,
        bool OffersOnline,
        bool OffersInPerson,
        string? Description);

    internal static Dictionary<string, string[]> Validate(SubmitDietitianApplicationRequest? request, out ApplicationDetails details)
    {
        var errors = new Dictionary<string, string[]>();
        var name = CollapseSpaces(request?.FullName);
        if (name.Length < NameMinLength || name.Length > NameMaxLength)
        {
            errors["fullName"] = [Messages.NameRequired];
        }
        else if (name.Any(char.IsControl))
        {
            errors["fullName"] = [Messages.ControlCharacters];
        }

        var specialization = CollapseSpaces(request?.Specialization);
        var specializationError = ValidateSpecialization(specialization);
        if (specializationError is not null)
        {
            errors["specialization"] = [specializationError];
        }

        var languages = NormalizeLanguages(request?.Languages, out var languageError);
        if (languageError is not null)
        {
            errors["languages"] = [languageError];
        }

        if (request is null || (!request.OffersOnline && !request.OffersInPerson))
        {
            errors["modes"] = [Messages.ModesRequired];
        }

        var description = request?.ProfessionalDescription?.Trim();
        if (string.IsNullOrEmpty(description))
        {
            description = null;
        }
        else if (description.Length > DescriptionMaxLength)
        {
            errors["professionalDescription"] = [Messages.DescriptionTooLong];
        }
        else if (description.Any(ch => char.IsControl(ch) && ch != '\n' && ch != '\r'))
        {
            errors["professionalDescription"] = [Messages.ControlCharacters];
        }

        details = new ApplicationDetails(
            name,
            specialization,
            languages,
            request?.OffersOnline ?? false,
            request?.OffersInPerson ?? false,
            description);
        return errors;
    }

    internal static string? ValidateSpecialization(string specialization) =>
        specialization.Length < SpecializationMinLength || specialization.Length > SpecializationMaxLength
            ? Messages.SpecializationRequired
            : specialization.Any(char.IsControl) ? Messages.ControlCharacters
            : null;

    /// <summary>Trims, collapses spaces, removes case-insensitive duplicates; null error when 1 to 10 valid names.</summary>
    internal static IReadOnlyList<string> NormalizeLanguages(IReadOnlyList<string>? raw, out string? error)
    {
        error = null;
        var result = new List<string>();
        foreach (var item in raw ?? [])
        {
            var name = CollapseSpaces(item);
            if (name.Length == 0)
            {
                continue;
            }

            if (name.Length < LanguageMinLength || name.Length > LanguageMaxLength || !LanguagePattern().IsMatch(name))
            {
                error = Messages.LanguageInvalid;
                return [];
            }

            if (!result.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(name);
            }
        }

        if (result.Count == 0 || result.Count > MaxLanguages)
        {
            error = Messages.LanguagesRequired;
            return [];
        }

        return result;
    }

    internal static IReadOnlyList<string> SplitLanguages(string stored) =>
        stored.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static string CollapseSpaces(string? value) =>
        string.Join(' ', (value ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim();

    [GeneratedRegex(@"^\p{L}[\p{L}\p{M} '\-]*\p{L}$")]
    private static partial Regex LanguagePattern();

    private static async Task<DietitianApplicationStatusResponse> BuildStatusAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var role = await db.Users.AsNoTracking()
            .Where(user => user.UserID == userId)
            .Select(user => user.Role)
            .FirstOrDefaultAsync(cancellationToken);
        var latest = await db.DietitianApplications.AsNoTracking()
            .Where(item => item.ApplicantUserID == userId)
            .OrderByDescending(item => item.SubmittedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var state = role switch
        {
            null => latest is null ? AccountNone : AccountApplication,
            DomainRules.Roles.Dietitian => AccountDietitian,
            _ => AccountRegular,
        };
        var canApply = role is null
            && (latest is null || latest.Status == DomainRules.DietitianApplicationStatuses.Rejected);
        return new DietitianApplicationStatusResponse
        {
            AccountState = state,
            Application = latest is null ? null : MapOwn(latest),
            CanApply = canApply,
        };
    }

    private static DietitianApplicationView MapOwn(DietitianApplication row) => new()
    {
        ApplicationId = row.ApplicationID,
        FullName = row.FullName,
        Email = row.Email,
        Specialization = row.Specialization,
        Languages = SplitLanguages(row.Languages),
        OffersOnline = row.OffersOnline,
        OffersInPerson = row.OffersInPerson,
        ProfessionalDescription = row.ProfessionalDescription,
        Status = row.Status,
        SubmittedAt = Utc(row.SubmittedAt),
        ReviewedAt = row.ReviewedAt is DateTime reviewed ? Utc(reviewed) : null,
        RejectionReason = row.RejectionReason,
    };

    private static AdminDietitianApplicationItem MapAdmin(DietitianApplication row, IReadOnlyDictionary<Guid, string> names) => new()
    {
        ApplicationId = row.ApplicationID,
        FullName = row.FullName,
        Email = row.Email,
        Specialization = row.Specialization,
        Languages = SplitLanguages(row.Languages),
        OffersOnline = row.OffersOnline,
        OffersInPerson = row.OffersInPerson,
        ProfessionalDescription = row.ProfessionalDescription,
        Status = row.Status,
        SubmittedAt = Utc(row.SubmittedAt),
        ReviewedAt = row.ReviewedAt is DateTime reviewed ? Utc(reviewed) : null,
        ReviewedByName = row.ReviewedByUserID is Guid id && names.TryGetValue(id, out var name) ? name : null,
        RejectionReason = row.RejectionReason,
    };

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static async Task LockApplicantAsync(ApplicationDbContext db, Guid applicantId, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            var key = "smartnutrition.fr076.applicant." + applicantId.ToString("D");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
        }
    }

    private static async Task LockApplicationAsync(ApplicationDbContext db, Guid applicationId, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM public.\"DietitianApplications\" WHERE \"ApplicationID\" = {applicationId} FOR UPDATE",
                cancellationToken);
        }
    }

    internal static string? DatabaseRefusal(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            foreach (var code in RefusalCodes)
            {
                if (current.Message.Contains(code, StringComparison.Ordinal))
                {
                    return code;
                }
            }
        }

        return null;
    }

    private static ClinicManagementResult<T> Fail<T>(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null)
        where T : class =>
        new(outcome, null, message, errors);
}
