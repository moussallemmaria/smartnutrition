using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;

namespace SmartNutrition.Clinics;

/// <summary>
/// FR-072 Dietitian Management Within Clinic. A clinic administrator lists, adds and removes the dietitians of a
/// clinic they manage. The only record changed is <c>Dietitians.ClinicID</c> of the chosen dietitian: no account,
/// appointment, availability window, assignment or payment is created, cancelled, moved or deleted.
/// <para>
/// Rules: only an existing, Verified dietitian account that belongs to no clinic can be added (the same accounts
/// the FR-060 directory lists). A dietitian with upcoming appointments (Booked, or PendingDeposit not yet started)
/// cannot be removed, except that independent appointments (BR-105: ClinicID NULL and attribution Independent) never
/// block, because those appointments show the clinic's address and the clinic's payment and client
/// views follow the roster; the administrator is told how many appointments block the removal. Nothing is
/// cancelled or reassigned.
/// </para>
/// </summary>
public sealed class ClinicDietitianService
{
    public const int MaxCandidates = 20;
    public const int MinQueryLength = 2;
    public const int MaxQueryLength = 80;

    public static class Messages
    {
        public const string NotAvailable = "This dietitian cannot be added. Choose a verified dietitian who is not part of a clinic.";
        public const string AlreadyInClinic = "This dietitian is already part of your clinic.";
        public const string NotInClinic = "This dietitian is not part of your clinic.";
        public const string Added = "Dietitian added to your clinic.";
        public const string Removed = "Dietitian removed from your clinic.";
        public const string DietitianRequired = "Choose a dietitian.";
        public const string QueryLength = "Search with 2 to 80 characters.";

        public static string HasUpcoming(int count) =>
            $"This dietitian has {count} upcoming appointment{(count == 1 ? string.Empty : "s")}. They stay booked and are not moved, so the dietitian can be removed only after they have taken place or been cancelled.";
    }

    private const string Verified = "Verified";
    private static readonly string[] UpcomingStatuses = ["Booked", "PendingDeposit"];

    /// <summary>
    /// BR-105: an independent appointment (ClinicID NULL and attributed Independent at booking) never involves a
    /// clinic, so it neither blocks leaving one nor counts in the roster's upcoming appointments (which drive the
    /// app's Remove confirmation). Clinic, Unresolved and other-clinic appointments still count.
    /// </summary>
    private static readonly Expression<Func<Appointment, bool>> CountsTowardClinicRemoval =
        item => !(item.ClinicID == null && item.ClinicAttribution == DomainRules.ClinicAttributions.Independent);

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;

    public ClinicDietitianService(ITrustedDatabase trusted, TimeProvider clock)
    {
        _trusted = trusted;
        _clock = clock;
    }

    /// <summary>The clinic's current dietitians with their professional details and upcoming appointment counts.</summary>
    public async Task<ClinicManagementResult<ClinicDietitianRosterResponse>> ListAsync(Guid viewerId, Guid clinicId, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Fail<ClinicDietitianRosterResponse>(ClinicManagementOutcome.Unavailable, ClinicManagementService.Messages.Unavailable);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var denied = await AuthorizeAsync<ClinicDietitianRosterResponse>(db, viewerId, clinicId, cancellationToken);
        if (denied is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return denied;
        }

        var roster = await RosterAsync(db, clinicId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<ClinicDietitianRosterResponse>.Ok(new ClinicDietitianRosterResponse { ClinicId = clinicId, Items = roster });
    }

    /// <summary>Dietitians that can be added: Verified, with a Dietitian account, and in no clinic. Optional name search.</summary>
    public async Task<ClinicManagementResult<ClinicDietitianCandidatesResponse>> CandidatesAsync(
        Guid viewerId,
        Guid clinicId,
        string? query,
        CancellationToken cancellationToken)
    {
        var search = query?.Trim();
        if (!string.IsNullOrEmpty(search) && (search.Length < MinQueryLength || search.Length > MaxQueryLength))
        {
            return Fail<ClinicDietitianCandidatesResponse>(
                ClinicManagementOutcome.Invalid,
                Messages.QueryLength,
                new Dictionary<string, string[]> { ["query"] = [Messages.QueryLength] });
        }

        if (!_trusted.IsConfigured)
        {
            return Fail<ClinicDietitianCandidatesResponse>(ClinicManagementOutcome.Unavailable, ClinicManagementService.Messages.Unavailable);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var denied = await AuthorizeAsync<ClinicDietitianCandidatesResponse>(db, viewerId, clinicId, cancellationToken);
        if (denied is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return denied;
        }

        var eligible =
            from dietitian in db.Dietitians.AsNoTracking()
            join user in db.Users.AsNoTracking() on dietitian.DietitianID equals user.UserID
            where dietitian.ClinicID == null
                && dietitian.VerificationStatus == Verified
                && user.Role == DomainRules.Roles.Dietitian
            select new { dietitian, user.FullName };
        if (!string.IsNullOrEmpty(search))
        {
            var lowered = search.ToLower();
            eligible = eligible.Where(item => item.FullName.ToLower().Contains(lowered));
        }

        var rows = await eligible
            .OrderBy(item => item.FullName)
            .ThenBy(item => item.dietitian.DietitianID)
            .Take(MaxCandidates + 1)
            .ToListAsync(cancellationToken);
        var shown = rows.Take(MaxCandidates).ToList();
        var languages = await LanguagesAsync(db, shown.Select(item => item.dietitian.DietitianID).ToList(), cancellationToken);
        await scope.CommitAsync(cancellationToken);

        return ClinicManagementResult<ClinicDietitianCandidatesResponse>.Ok(new ClinicDietitianCandidatesResponse
        {
            ClinicId = clinicId,
            Items = shown.Select(item => new ClinicDietitianCandidate
            {
                DietitianId = item.dietitian.DietitianID,
                Name = item.FullName,
                Specialization = EmptyToNull(item.dietitian.Specialization),
                Languages = languages.GetValueOrDefault(item.dietitian.DietitianID) ?? [],
                OffersOnline = item.dietitian.OffersOnline,
                OffersInPerson = item.dietitian.OffersInPerson,
            }).ToList(),
            HasMore = rows.Count > MaxCandidates,
        });
    }

    /// <summary>Adds an eligible dietitian to the clinic; returns the updated roster.</summary>
    public async Task<ClinicManagementResult<ClinicDietitianChangeResponse>> AddAsync(
        Guid viewerId,
        Guid clinicId,
        AddClinicDietitianRequest? request,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Fail<ClinicDietitianChangeResponse>(ClinicManagementOutcome.Unavailable, ClinicManagementService.Messages.Unavailable);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var denied = await AuthorizeAsync<ClinicDietitianChangeResponse>(db, viewerId, clinicId, cancellationToken);
        if (denied is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return denied;
        }

        if (request?.DietitianId is not Guid dietitianId || dietitianId == Guid.Empty)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicDietitianChangeResponse>(
                ClinicManagementOutcome.Invalid,
                Messages.DietitianRequired,
                new Dictionary<string, string[]> { ["dietitianId"] = [Messages.DietitianRequired] });
        }

        await LockAsync(db, dietitianId, cancellationToken);
        var dietitian = await db.Dietitians.FirstOrDefaultAsync(item => item.DietitianID == dietitianId, cancellationToken);
        if (dietitian?.ClinicID == clinicId)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicDietitianChangeResponse>(ClinicManagementOutcome.Conflict, Messages.AlreadyInClinic);
        }

        // Unknown IDs, non-dietitians, unverified dietitians and dietitians of any other clinic all get the same answer.
        var isDietitianAccount = dietitian is not null && await db.Users.AsNoTracking()
            .AnyAsync(item => item.UserID == dietitianId && item.Role == DomainRules.Roles.Dietitian, cancellationToken);
        if (dietitian is null || !isDietitianAccount || dietitian.ClinicID is not null || dietitian.VerificationStatus != Verified)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicDietitianChangeResponse>(ClinicManagementOutcome.NotFound, Messages.NotAvailable);
        }

        // FR-073: the database only accepts the change for an authorised clinic administrator and records it.
        await ClinicActorSession.DeclareClinicAdminAsync(db, viewerId, cancellationToken);
        dietitian.ClinicID = clinicId;
        await db.SaveChangesAsync(cancellationToken);
        var roster = await RosterAsync(db, clinicId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<ClinicDietitianChangeResponse>.Ok(new ClinicDietitianChangeResponse
        {
            ClinicId = clinicId,
            DietitianId = dietitianId,
            Message = Messages.Added,
            Items = roster,
        });
    }

    /// <summary>
    /// Removes a dietitian from the clinic (sets <c>ClinicID</c> to none) when they have no upcoming appointments.
    /// The account and every historical record are kept.
    /// </summary>
    public async Task<ClinicManagementResult<ClinicDietitianChangeResponse>> RemoveAsync(
        Guid viewerId,
        Guid clinicId,
        Guid dietitianId,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Fail<ClinicDietitianChangeResponse>(ClinicManagementOutcome.Unavailable, ClinicManagementService.Messages.Unavailable);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var denied = await AuthorizeAsync<ClinicDietitianChangeResponse>(db, viewerId, clinicId, cancellationToken);
        if (denied is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return denied;
        }

        await LockAsync(db, dietitianId, cancellationToken);
        var dietitian = await db.Dietitians.FirstOrDefaultAsync(
            item => item.DietitianID == dietitianId && item.ClinicID == clinicId,
            cancellationToken);
        if (dietitian is null)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicDietitianChangeResponse>(ClinicManagementOutcome.NotFound, Messages.NotInClinic);
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var upcoming = await db.Appointments.AsNoTracking()
            .Where(CountsTowardClinicRemoval)
            .CountAsync(
                item => item.DietitianID == dietitianId && UpcomingStatuses.Contains(item.Status) && item.StartsAt >= now,
                cancellationToken);
        if (upcoming > 0)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicDietitianChangeResponse>(ClinicManagementOutcome.Conflict, Messages.HasUpcoming(upcoming));
        }

        // FR-073: the database only accepts the change for an authorised clinic administrator and records it.
        await ClinicActorSession.DeclareClinicAdminAsync(db, viewerId, cancellationToken);
        dietitian.ClinicID = null;
        await db.SaveChangesAsync(cancellationToken);
        var roster = await RosterAsync(db, clinicId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<ClinicDietitianChangeResponse>.Ok(new ClinicDietitianChangeResponse
        {
            ClinicId = clinicId,
            DietitianId = dietitianId,
            Message = Messages.Removed,
            Items = roster,
        });
    }

    private static async Task<ClinicManagementResult<T>?> AuthorizeAsync<T>(
        ApplicationDbContext db,
        Guid viewerId,
        Guid clinicId,
        CancellationToken cancellationToken)
        where T : class
    {
        if (!await ClinicManagementService.IsClinicAdminAsync(db, viewerId, cancellationToken))
        {
            return Fail<T>(ClinicManagementOutcome.Forbidden, ClinicManagementService.Messages.Forbidden);
        }

        return await ClinicManagementService.Owned(db, viewerId).AnyAsync(item => item.ClinicID == clinicId, cancellationToken)
            ? null
            : Fail<T>(ClinicManagementOutcome.NotFound, ClinicManagementService.Messages.NotFound);
    }

    // On PostgreSQL the dietitian row is locked first, so two administrators adding the same dietitian, or an add
    // and a remove, run one after the other and the second re-checks the stored clinic.
    private static async Task LockAsync(ApplicationDbContext db, Guid dietitianId, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM public.\"Dietitians\" WHERE \"DietitianID\" = {dietitianId} FOR UPDATE",
                cancellationToken);
        }
    }

    private async Task<IReadOnlyList<ClinicDietitianSummary>> RosterAsync(ApplicationDbContext db, Guid clinicId, CancellationToken cancellationToken)
    {
        var rows = await (
                from dietitian in db.Dietitians.AsNoTracking()
                join user in db.Users.AsNoTracking() on dietitian.DietitianID equals user.UserID
                where dietitian.ClinicID == clinicId
                select new { dietitian, user.FullName })
            .ToListAsync(cancellationToken);
        var ids = rows.Select(item => item.dietitian.DietitianID).ToList();
        var languages = await LanguagesAsync(db, ids, cancellationToken);
        var now = _clock.GetUtcNow().UtcDateTime;
        var upcoming = ids.Count == 0
            ? new Dictionary<Guid, int>()
            : (await db.Appointments.AsNoTracking()
                    .Where(CountsTowardClinicRemoval)
                    .Where(item => ids.Contains(item.DietitianID) && UpcomingStatuses.Contains(item.Status) && item.StartsAt >= now)
                    .Select(item => item.DietitianID)
                    .ToListAsync(cancellationToken))
                .GroupBy(id => id)
                .ToDictionary(group => group.Key, group => group.Count());

        return rows
            .OrderBy(item => item.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.dietitian.DietitianID)
            .Select(item => new ClinicDietitianSummary
            {
                DietitianId = item.dietitian.DietitianID,
                Name = item.FullName,
                Specialization = EmptyToNull(item.dietitian.Specialization),
                VerificationStatus = item.dietitian.VerificationStatus,
                Languages = languages.GetValueOrDefault(item.dietitian.DietitianID) ?? [],
                OffersOnline = item.dietitian.OffersOnline,
                OffersInPerson = item.dietitian.OffersInPerson,
                UpcomingAppointmentCount = upcoming.GetValueOrDefault(item.dietitian.DietitianID),
            })
            .ToList();
    }

    private static async Task<Dictionary<Guid, IReadOnlyList<string>>> LanguagesAsync(
        ApplicationDbContext db,
        IReadOnlyList<Guid> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<string>>();
        }

        var rows = await db.DietitianLanguages.AsNoTracking()
            .Where(item => ids.Contains(item.DietitianID))
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(item => item.DietitianID)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group.Select(item => item.LanguageName).OrderBy(name => name, StringComparer.Ordinal).ToList());
    }

    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ClinicManagementResult<T> Fail<T>(ClinicManagementOutcome outcome, string message, IReadOnlyDictionary<string, string[]>? errors = null)
        where T : class =>
        ClinicManagementResult<T>.Fail(outcome, message, errors);
}
