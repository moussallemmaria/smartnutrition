using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Admin;

/// <summary>FR-078: one dietitian as the System Administrator reviews it. Never includes medical or payment data.</summary>
public sealed class AdminDietitianVerificationItem
{
    public Guid DietitianId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string AccountStatus { get; init; } = string.Empty;
    public string VerificationStatus { get; init; } = string.Empty;
    public string? Specialization { get; init; }
    public IReadOnlyList<string> Languages { get; init; } = [];
    public string? ClinicName { get; init; }
    public bool OffersOnline { get; init; }
    public bool OffersInPerson { get; init; }
    public decimal? ConsultationPrice { get; init; }
    public string? ConsultationCurrency { get; init; }

    /// <summary>True only when Verify and Reject are allowed: Pending, stored role Dietitian, account Active.</summary>
    public bool CanDecide { get; init; }
}

public sealed class AdminDietitianVerificationList
{
    public IReadOnlyList<AdminDietitianVerificationItem> Items { get; init; } = [];
    public int PendingCount { get; init; }
}

/// <summary>
/// FR-078 Dietitian Verification: a System Administrator lists every dietitian with its stored verification status and
/// decides Pending ones.
/// <list type="bullet">
/// <item>BR-117: only an active System Administrator (stored role Admin, checked on the server) may list or decide.
/// The caller is identified by the validated access token alone; no role or status is read from the request.</item>
/// <item>BR-118: the only transitions are Pending → Verified and Pending → Rejected (the existing
/// <see cref="DomainRules.VerificationStatuses"/>). A decided status never changes again here (409). Only an account
/// whose stored role is Dietitian and that is Active can be decided; no role is ever changed.</item>
/// <item>BR-119: the status change and its audit entry (dietitian.verify / dietitian.reject, resource User, before and
/// after status) are saved in one trusted transaction; without the entry nothing changes. The database trigger
/// <c>protect_dietitian_verification</c> still refuses this change from any non-trusted session.</item>
/// </list>
/// Directory and booking keep showing Verified dietitians only (unchanged).
/// </summary>
public sealed class AdminDietitianVerificationService
{
    public const long DecisionLockKey = 780101;
    public const string VerifyAction = "dietitian.verify";
    public const string RejectAction = "dietitian.reject";
    public const int MaxListed = 500;

    public const string Pending = "Pending";
    public const string Verified = "Verified";
    public const string Rejected = "Rejected";

    public static class Messages
    {
        public const string Forbidden = "Only an active System Administrator can review dietitian verification.";
        public const string Invalid = "Choose a dietitian.";
        public const string StatusInvalid = "Choose Pending, Verified or Rejected.";
        public const string NotFound = "This dietitian was not found.";
        public const string AlreadyVerified = "This dietitian is already verified.";
        public const string AlreadyRejected = "This dietitian was already rejected.";
        public const string NotDietitian = "Only an account with the Dietitian role can be verified.";
        public const string Suspended = "This dietitian's account is suspended.";
        public const string Unavailable = "Dietitian verification is unavailable right now. Nothing was changed. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly AdminAuditService _audit;

    public AdminDietitianVerificationService(ITrustedDatabase trusted, AdminAuditService audit)
    {
        _trusted = trusted;
        _audit = audit;
    }

    /// <summary>Every dietitian, Pending first, then by name. <paramref name="status"/> optionally filters.</summary>
    public async Task<ClinicManagementResult<AdminDietitianVerificationList>> ListAsync(
        Guid callerId,
        string? status,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Fail<AdminDietitianVerificationList>(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            // The role is checked before the input, so a non-admin learns nothing from validation messages.
            if (!await AdminAccountSuspensionService.IsActiveSystemAdminAsync(db, callerId, cancellationToken))
            {
                return Fail<AdminDietitianVerificationList>(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            string? filter = null;
            if (!string.IsNullOrWhiteSpace(status))
            {
                filter = DomainRules.VerificationStatuses.All.FirstOrDefault(
                    value => string.Equals(value, status.Trim(), StringComparison.OrdinalIgnoreCase));
                if (filter is null)
                {
                    return Fail<AdminDietitianVerificationList>(
                        ClinicManagementOutcome.Invalid,
                        Messages.StatusInvalid,
                        new Dictionary<string, string[]> { ["status"] = [Messages.StatusInvalid] });
                }
            }

            var rows = await (
                    from dietitian in db.Dietitians.AsNoTracking()
                    join user in db.Users.AsNoTracking() on dietitian.DietitianID equals user.UserID
                    where filter == null || dietitian.VerificationStatus == filter
                    select new { Dietitian = dietitian, user.FullName, user.Email, user.Role, user.AccountStatus })
                .ToListAsync(cancellationToken);
            var pendingCount = filter is null or Pending
                ? rows.Count(row => row.Dietitian.VerificationStatus == Pending)
                : await db.Dietitians.AsNoTracking().CountAsync(item => item.VerificationStatus == Pending, cancellationToken);

            var ordered = rows
                .OrderBy(row => row.Dietitian.VerificationStatus == Pending ? 0 : 1)
                .ThenBy(row => row.FullName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Dietitian.DietitianID)
                .Take(MaxListed)
                .ToList();
            var ids = ordered.Select(row => row.Dietitian.DietitianID).ToList();
            var languages = (await db.DietitianLanguages.AsNoTracking()
                    .Where(item => ids.Contains(item.DietitianID))
                    .ToListAsync(cancellationToken))
                .ToLookup(item => item.DietitianID, item => item.LanguageName);
            var clinicIds = ordered.Where(row => row.Dietitian.ClinicID != null).Select(row => row.Dietitian.ClinicID!.Value).Distinct().ToList();
            var clinics = await db.Clinics.AsNoTracking()
                .Where(item => clinicIds.Contains(item.ClinicID))
                .ToDictionaryAsync(item => item.ClinicID, item => item.ClinicName, cancellationToken);

            return ClinicManagementResult<AdminDietitianVerificationList>.Ok(new AdminDietitianVerificationList
            {
                PendingCount = pendingCount,
                Items = ordered.Select(row => ToItem(
                        row.Dietitian,
                        row.FullName,
                        row.Email,
                        row.Role,
                        row.AccountStatus,
                        languages[row.Dietitian.DietitianID].Where(name => !string.IsNullOrWhiteSpace(name)).OrderBy(name => name).ToList(),
                        row.Dietitian.ClinicID is { } clinicId && clinics.TryGetValue(clinicId, out var name) ? name : null))
                    .ToList(),
            });
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            return Fail<AdminDietitianVerificationList>(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    /// <summary>Pending → Verified. The dietitian then appears in the directory and can be booked.</summary>
    public Task<ClinicManagementResult<AdminDietitianVerificationItem>> VerifyAsync(
        AdminActor actor,
        Guid dietitianId,
        CancellationToken cancellationToken) =>
        DecideAsync(actor, dietitianId, Verified, VerifyAction, cancellationToken);

    /// <summary>Pending → Rejected. The dietitian stays out of the directory and booking.</summary>
    public Task<ClinicManagementResult<AdminDietitianVerificationItem>> RejectAsync(
        AdminActor actor,
        Guid dietitianId,
        CancellationToken cancellationToken) =>
        DecideAsync(actor, dietitianId, Rejected, RejectAction, cancellationToken);

    private async Task<ClinicManagementResult<AdminDietitianVerificationItem>> DecideAsync(
        AdminActor actor,
        Guid dietitianId,
        string newStatus,
        string action,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Fail<AdminDietitianVerificationItem>(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            var relational = db.Database.IsRelational();
            if (relational)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({DecisionLockKey})", cancellationToken);
            }

            if (!await AdminAccountSuspensionService.IsActiveSystemAdminAsync(db, actor.UserId, cancellationToken))
            {
                return Fail<AdminDietitianVerificationItem>(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            if (dietitianId == Guid.Empty)
            {
                return Fail<AdminDietitianVerificationItem>(
                    ClinicManagementOutcome.Invalid,
                    Messages.Invalid,
                    new Dictionary<string, string[]> { ["dietitianId"] = [Messages.Invalid] });
            }

            var dietitian = relational
                ? await db.Dietitians.FromSqlInterpolated($"SELECT * FROM public.\"Dietitians\" WHERE \"DietitianID\" = {dietitianId} FOR UPDATE")
                    .SingleOrDefaultAsync(cancellationToken)
                : await db.Dietitians.SingleOrDefaultAsync(item => item.DietitianID == dietitianId, cancellationToken);
            var account = dietitian is null
                ? null
                : await db.Users.AsNoTracking()
                    .Where(user => user.UserID == dietitianId)
                    .Select(user => new { user.FullName, user.Email, user.Role, user.AccountStatus })
                    .SingleOrDefaultAsync(cancellationToken);
            if (dietitian is null || account is null)
            {
                return Fail<AdminDietitianVerificationItem>(ClinicManagementOutcome.NotFound, Messages.NotFound);
            }

            if (dietitian.VerificationStatus != Pending)
            {
                return Fail<AdminDietitianVerificationItem>(
                    ClinicManagementOutcome.Conflict,
                    dietitian.VerificationStatus == Verified ? Messages.AlreadyVerified : Messages.AlreadyRejected);
            }

            if (account.Role != DomainRules.Roles.Dietitian)
            {
                return Fail<AdminDietitianVerificationItem>(ClinicManagementOutcome.Conflict, Messages.NotDietitian);
            }

            if (account.AccountStatus != DomainRules.AccountStatuses.Active)
            {
                return Fail<AdminDietitianVerificationItem>(ClinicManagementOutcome.Conflict, Messages.Suspended);
            }

            dietitian.VerificationStatus = newStatus;

            // Saves the status change and the entry in one SaveChanges, inside this transaction.
            var audit = await _audit.RecordAsync(
                scope,
                actor,
                new AdminAuditEntryRequest(
                    action,
                    DomainRules.AdminAudit.User,
                    dietitianId.ToString("D"),
                    new JsonObject { ["VerificationStatus"] = Pending },
                    new JsonObject { ["VerificationStatus"] = newStatus }),
                cancellationToken);
            if (audit.Outcome != ClinicManagementOutcome.Ok)
            {
                // Never keep a change without its audit entry: the scope is disposed uncommitted.
                db.Entry(dietitian).State = EntityState.Detached;
                return audit.Outcome == ClinicManagementOutcome.Forbidden
                    ? Fail<AdminDietitianVerificationItem>(ClinicManagementOutcome.Forbidden, Messages.Forbidden)
                    : Fail<AdminDietitianVerificationItem>(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
            }

            await scope.CommitAsync(cancellationToken);
            var languages = await db.DietitianLanguages.AsNoTracking()
                .Where(item => item.DietitianID == dietitianId)
                .Select(item => item.LanguageName)
                .ToListAsync(cancellationToken);
            var clinicName = dietitian.ClinicID is { } clinicId
                ? await db.Clinics.AsNoTracking().Where(item => item.ClinicID == clinicId).Select(item => item.ClinicName).SingleOrDefaultAsync(cancellationToken)
                : null;
            return ClinicManagementResult<AdminDietitianVerificationItem>.Ok(
                ToItem(dietitian, account.FullName, account.Email, account.Role, account.AccountStatus, languages.OrderBy(name => name).ToList(), clinicName));
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            return Fail<AdminDietitianVerificationItem>(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    private static AdminDietitianVerificationItem ToItem(
        Dietitian dietitian,
        string fullName,
        string email,
        string role,
        string accountStatus,
        IReadOnlyList<string> languages,
        string? clinicName) => new()
    {
        DietitianId = dietitian.DietitianID,
        FullName = fullName,
        Email = email,
        Role = role,
        AccountStatus = accountStatus,
        VerificationStatus = dietitian.VerificationStatus,
        Specialization = dietitian.Specialization,
        Languages = languages,
        ClinicName = clinicName,
        OffersOnline = dietitian.OffersOnline,
        OffersInPerson = dietitian.OffersInPerson,
        ConsultationPrice = dietitian.ConsultationPrice,
        ConsultationCurrency = dietitian.ConsultationCurrency,
        CanDecide = dietitian.VerificationStatus == Pending
            && role == DomainRules.Roles.Dietitian
            && accountStatus == DomainRules.AccountStatuses.Active,
    };

    private static bool IsDatabaseFailure(Exception exception) =>
        exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException or DbUpdateException
            or InvalidOperationException { InnerException: NpgsqlException };

    private static ClinicManagementResult<T> Fail<T>(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null)
        where T : class =>
        ClinicManagementResult<T>.Fail(outcome, message, errors);
}
