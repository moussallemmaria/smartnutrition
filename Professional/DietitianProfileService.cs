using Microsoft.EntityFrameworkCore;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Dietitians;

namespace SmartNutrition.Professional;

/// <summary>
/// FR-076: a dietitian's own professional profile. Shows whether the dietitian is independent ("Independent
/// dietitian", no clinic) or a clinic member ("Member of {clinic}"), the verification status and the professional
/// fields. A Verified dietitian may change only the specialization, languages and visit modes (BR-103). The role,
/// verification status, clinic and review history are never read from the request and never written here; clinic
/// membership changes only through the clinic administrator (FR-072, BR-022, BR-104).
/// Runs on the trusted login, always filtered to the caller's own rows.
/// </summary>
public sealed class DietitianProfileService
{
    public static class Messages
    {
        public const string NotDietitian = "The dietitian profile is for dietitian accounts.";
        public const string ProfileMissing = "Your dietitian profile was not found.";
        public const string NotVerified = "Your dietitian account must be verified before you can change your professional profile.";
        public const string Invalid = "Check the profile details.";
        public const string Unavailable = "Your dietitian profile is temporarily unavailable. Please try again shortly.";
        public const string IndependentLabel = "Independent dietitian";
        public const string MemberLabel = "Member of {0}";
    }

    public const string Independent = "Independent";
    public const string ClinicMember = "ClinicMember";

    private readonly ITrustedDatabase _trusted;

    public DietitianProfileService(ITrustedDatabase trusted)
    {
        _trusted = trusted;
    }

    public async Task<ClinicManagementResult<DietitianOwnProfileResponse>> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var snapshot = await LoadAsync(db, userId, cancellationToken);
        var gate = Gate(snapshot);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return gate;
        }

        var response = await BuildAsync(db, snapshot!, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<DietitianOwnProfileResponse>.Ok(response);
    }

    public async Task<ClinicManagementResult<DietitianOwnProfileResponse>> UpdateAsync(
        Guid userId,
        UpdateDietitianProfileRequest? request,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var specialization = DietitianApplicationService.CollapseSpaces(request?.Specialization);
        if (DietitianApplicationService.ValidateSpecialization(specialization) is { } specializationError)
        {
            errors["specialization"] = [specializationError];
        }

        var languages = DietitianApplicationService.NormalizeLanguages(request?.Languages, out var languageError);
        if (languageError is not null)
        {
            errors["languages"] = [languageError];
        }

        if (request is null || (!request.OffersOnline && !request.OffersInPerson))
        {
            errors["modes"] = [DietitianApplicationService.Messages.ModesRequired];
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var gate = await GateAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return gate;
        }

        // Always the caller's own row; the request carries no dietitian, clinic or status.
        var dietitian = await db.Dietitians.SingleAsync(item => item.DietitianID == userId, cancellationToken);
        if (!IsVerified(dietitian))
        {
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<DietitianOwnProfileResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.NotVerified);
        }

        if (errors.Count > 0)
        {
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<DietitianOwnProfileResponse>.Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
        }

        dietitian.Specialization = specialization;
        dietitian.OffersOnline = request!.OffersOnline;
        dietitian.OffersInPerson = request.OffersInPerson;
        var current = await db.DietitianLanguages.Where(item => item.DietitianID == userId).ToListAsync(cancellationToken);
        var removed = current.Where(item => !languages.Contains(item.LanguageName, StringComparer.Ordinal)).ToList();
        db.DietitianLanguages.RemoveRange(removed);
        foreach (var language in languages.Where(name => current.All(item => !string.Equals(item.LanguageName, name, StringComparison.Ordinal))))
        {
            db.DietitianLanguages.Add(new DietitianLanguage { DietitianID = userId, LanguageName = language });
        }

        await db.SaveChangesAsync(cancellationToken);
        var response = await BuildAsync(db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<DietitianOwnProfileResponse>.Ok(response);
    }

    internal static bool IsVerified(Dietitian dietitian) =>
        string.Equals(dietitian.VerificationStatus, "Verified", StringComparison.Ordinal);

    internal static string AffiliationLabel(string? clinicName) =>
        clinicName is null ? Messages.IndependentLabel : string.Format(System.Globalization.CultureInfo.InvariantCulture, Messages.MemberLabel, clinicName);

    private sealed record Snapshot(string? Role, string FullName, Dietitian? Dietitian, string? ClinicName);

    /// <summary>The caller's account, dietitian row and clinic name in one query (one database round trip).</summary>
    private static Task<Snapshot?> LoadAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        (from user in db.Users.AsNoTracking()
         where user.UserID == userId
         from dietitian in db.Dietitians.AsNoTracking().Where(item => item.DietitianID == user.UserID).DefaultIfEmpty()
         select new Snapshot(
             user.Role,
             user.FullName,
             dietitian,
             dietitian == null || dietitian.ClinicID == null
                 ? null
                 : db.Clinics.Where(clinic => clinic.ClinicID == dietitian.ClinicID).Select(clinic => clinic.ClinicName).FirstOrDefault()))
        .FirstOrDefaultAsync(cancellationToken);

    private static async Task<ClinicManagementResult<DietitianOwnProfileResponse>?> GateAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var snapshot = await LoadAsync(db, userId, cancellationToken);
        return Gate(snapshot);
    }

    private static ClinicManagementResult<DietitianOwnProfileResponse>? Gate(Snapshot? snapshot)
    {
        if (!string.Equals(snapshot?.Role, DomainRules.Roles.Dietitian, StringComparison.Ordinal))
        {
            return ClinicManagementResult<DietitianOwnProfileResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.NotDietitian);
        }

        return snapshot!.Dietitian is null
            ? ClinicManagementResult<DietitianOwnProfileResponse>.Fail(ClinicManagementOutcome.NotFound, Messages.ProfileMissing)
            : null;
    }

    private static async Task<DietitianOwnProfileResponse> BuildAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        await BuildAsync(db, (await LoadAsync(db, userId, cancellationToken))!, userId, cancellationToken);

    private static async Task<DietitianOwnProfileResponse> BuildAsync(
        ApplicationDbContext db,
        Snapshot snapshot,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var dietitian = snapshot.Dietitian!;
        var languages = await db.DietitianLanguages.AsNoTracking()
            .Where(item => item.DietitianID == userId)
            .OrderBy(item => item.LanguageName)
            .Select(item => item.LanguageName)
            .ToListAsync(cancellationToken);
        var member = dietitian.ClinicID is not null;
        return new DietitianOwnProfileResponse
        {
            DietitianId = userId,
            FullName = snapshot.FullName,
            VerificationStatus = dietitian.VerificationStatus,
            Affiliation = member ? ClinicMember : Independent,
            ClinicName = member ? snapshot.ClinicName : null,
            AffiliationLabel = member ? AffiliationLabel(snapshot.ClinicName ?? "a clinic") : Messages.IndependentLabel,
            Specialization = dietitian.Specialization,
            Languages = languages,
            OffersOnline = dietitian.OffersOnline,
            OffersInPerson = dietitian.OffersInPerson,
            CanEdit = IsVerified(dietitian),
        };
    }
}
