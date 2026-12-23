using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;
using SmartNutrition.Professional;

namespace SmartNutrition.Clinics;

/// <summary>
/// FR-073 Clinic Availability. A clinic administrator creates, edits and removes (soft: Status Removed) the one-off
/// availability windows of the dietitians currently in a clinic they manage. There is no opening-hours system.
/// <para>
/// The FR-062 rules and messages apply unchanged (<see cref="AvailabilityRules"/>): start in the future, start
/// before end, a mode the dietitian offers, no overlap with another Open window, and no edit or removal while a
/// PendingDeposit or Booked appointment overlaps the window. Independent dietitians and dietitians of other clinics
/// cannot be changed; such windows answer 404 without saying why.
/// </para>
/// <para>
/// Concurrency: the per-dietitian transaction lock (shared with the dietitian's own flow and with booking), the
/// window row lock, a comparison with the values the administrator last saw (409 when they differ) and the
/// database exclusion constraint. The database records every change in DietitianAvailabilityChanges with the
/// administrator as the actor (declared per transaction and re-checked by the trigger).
/// </para>
/// </summary>
public sealed class ClinicAvailabilityService
{
    public const int MaxWindows = 300;

    public static class Messages
    {
        public const string DietitianRequired = "Choose a dietitian.";
        public const string DietitianNotInClinic = "This dietitian is not in this clinic.";
        public const string ExpectedRequired = "Reload availability and try again.";
        public const string Changed = "This availability changed since you opened it. Reload and try again.";
        public const string Created = "Availability added.";
        public const string Updated = "Availability updated.";
        public const string Removed = "Availability removed.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;

    public ClinicAvailabilityService(ITrustedDatabase trusted, TimeProvider clock)
    {
        _trusted = trusted;
        _clock = clock;
    }

    public async Task<ClinicManagementResult<ClinicAvailabilityResponse>> ListAsync(
        Guid viewerId,
        Guid clinicId,
        Guid? dietitianId,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Unavailable<ClinicAvailabilityResponse>();
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var denied = await AuthorizeAsync<ClinicAvailabilityResponse>(db, viewerId, clinicId, cancellationToken);
        if (denied is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return denied;
        }

        var roster = await RosterAsync(db, clinicId, cancellationToken);
        var ids = roster.Select(item => item.DietitianId).ToList();
        if (dietitianId is Guid filter)
        {
            ids = ids.Where(id => id == filter).ToList();
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var windows = ids.Count == 0
            ? []
            : await db.DietitianAvailability.AsNoTracking()
                .Where(item => ids.Contains(item.DietitianID) && item.EndsAt > now)
                .OrderBy(item => item.StartsAt)
                .ThenBy(item => item.AvailabilityID)
                .Take(MaxWindows + 1)
                .ToListAsync(cancellationToken);
        var blocking = ids.Count == 0
            ? new Dictionary<Guid, IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)>>()
            : await BlockingAsync(db, ids, now, cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var names = roster.ToDictionary(item => item.DietitianId, item => item.Name);
        return ClinicManagementResult<ClinicAvailabilityResponse>.Ok(new ClinicAvailabilityResponse
        {
            ClinicId = clinicId,
            Dietitians = roster,
            Items = windows.Take(MaxWindows)
                .Select(row => Map(row, names.GetValueOrDefault(row.DietitianID) ?? "Dietitian", blocking.GetValueOrDefault(row.DietitianID) ?? []))
                .ToList(),
            Truncated = windows.Count > MaxWindows,
        });
    }

    public async Task<ClinicManagementResult<ClinicAvailabilityChangeResponse>> CreateAsync(
        Guid viewerId,
        Guid clinicId,
        CreateClinicAvailabilityRequest? request,
        CancellationToken cancellationToken)
    {
        if (request?.DietitianId is not Guid dietitianId || dietitianId == Guid.Empty)
        {
            return Invalid("dietitianId", Messages.DietitianRequired);
        }

        if (!_trusted.IsConfigured)
        {
            return Unavailable<ClinicAvailabilityChangeResponse>();
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var denied = await AuthorizeAsync<ClinicAvailabilityChangeResponse>(db, viewerId, clinicId, cancellationToken);
        if (denied is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return denied;
        }

        await AvailabilityRules.LockDietitianAsync(db, dietitianId, cancellationToken);
        var dietitian = await ClinicDietitianAsync(db, clinicId, dietitianId, cancellationToken);
        if (dietitian is null)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.NotFound, Messages.DietitianNotInClinic);
        }

        var now = _clock.GetUtcNow();
        var validation = AvailabilityRules.ValidateWindow(request.StartsAt, request.EndsAt, request.Mode, dietitian, now, allowPast: false);
        if (validation is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return Invalid("window", validation);
        }

        var startsAt = request.StartsAt.UtcDateTime;
        var endsAt = request.EndsAt.UtcDateTime;
        if (await AvailabilityRules.HasOpenOverlapAsync(db, dietitianId, startsAt, endsAt, excludeId: null, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.Overlap);
        }

        var row = new DietitianAvailability
        {
            AvailabilityID = Guid.NewGuid(),
            DietitianID = dietitianId,
            StartsAt = startsAt,
            EndsAt = endsAt,
            Mode = AvailabilityRules.NormalizeMode(request.Mode)!,
            Status = AvailabilityRules.OpenStatus(),
        };
        await ClinicActorSession.DeclareClinicAdminAsync(db, viewerId, cancellationToken);
        db.DietitianAvailability.Add(row);
        var saved = await TrySaveAsync(db, cancellationToken);
        if (saved != SaveOutcome.Saved)
        {
            return saved == SaveOutcome.Overlap
                ? Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.Overlap)
                : Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.NotFound, Messages.DietitianNotInClinic);
        }

        return await RespondAsync(scope, db, row, Messages.Created, cancellationToken);
    }

    public async Task<ClinicManagementResult<ClinicAvailabilityChangeResponse>> UpdateAsync(
        Guid viewerId,
        Guid clinicId,
        Guid availabilityId,
        UpdateClinicAvailabilityRequest? request,
        CancellationToken cancellationToken)
    {
        if (request?.Expected is null)
        {
            return Invalid("expected", Messages.ExpectedRequired);
        }

        if (!_trusted.IsConfigured)
        {
            return Unavailable<ClinicAvailabilityChangeResponse>();
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var located = await LocateAsync(db, viewerId, clinicId, availabilityId, cancellationToken);
        if (located.Failure is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return located.Failure;
        }

        var (row, dietitian) = (located.Row!, located.Dietitian!);
        if (string.Equals(row.Status, AvailabilityRules.RemovedStatus(), StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.NotFound, AvailabilityRules.Messages.NotFound);
        }

        if (!Matches(row, request.Expected))
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.Conflict, Messages.Changed);
        }

        var now = _clock.GetUtcNow();
        var blocking = await AvailabilityEligibility.LoadBlockingIntervalsAsync(db, row.DietitianID, now.UtcDateTime, cancellationToken);
        if (AvailabilityEligibility.OverlapsAnyBlocking(row.StartsAt, row.EndsAt, blocking))
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.BlockedChange);
        }

        var validation = AvailabilityRules.ValidateWindow(request.StartsAt, request.EndsAt, request.Mode, dietitian, now, allowPast: false);
        if (validation is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return Invalid("window", validation);
        }

        var startsAt = request.StartsAt.UtcDateTime;
        var endsAt = request.EndsAt.UtcDateTime;
        if (await AvailabilityRules.HasOpenOverlapAsync(db, row.DietitianID, startsAt, endsAt, excludeId: row.AvailabilityID, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.Overlap);
        }

        await ClinicActorSession.DeclareClinicAdminAsync(db, viewerId, cancellationToken);
        row.StartsAt = startsAt;
        row.EndsAt = endsAt;
        row.Mode = AvailabilityRules.NormalizeMode(request.Mode)!;
        var saved = await TrySaveAsync(db, cancellationToken);
        if (saved != SaveOutcome.Saved)
        {
            return saved == SaveOutcome.Overlap
                ? Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.Overlap)
                : Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.NotFound, AvailabilityRules.Messages.NotFound);
        }

        return await RespondAsync(scope, db, row, Messages.Updated, cancellationToken);
    }

    public async Task<ClinicManagementResult<ClinicAvailabilityChangeResponse>> RemoveAsync(
        Guid viewerId,
        Guid clinicId,
        Guid availabilityId,
        RemoveClinicAvailabilityRequest? request,
        CancellationToken cancellationToken)
    {
        if (request?.Expected is null)
        {
            return Invalid("expected", Messages.ExpectedRequired);
        }

        if (!_trusted.IsConfigured)
        {
            return Unavailable<ClinicAvailabilityChangeResponse>();
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var located = await LocateAsync(db, viewerId, clinicId, availabilityId, cancellationToken);
        if (located.Failure is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return located.Failure;
        }

        var row = located.Row!;
        if (string.Equals(row.Status, AvailabilityRules.RemovedStatus(), StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.AlreadyRemoved);
        }

        if (!Matches(row, request.Expected))
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.Conflict, Messages.Changed);
        }

        var blocking = await AvailabilityEligibility.LoadBlockingIntervalsAsync(
            db, row.DietitianID, _clock.GetUtcNow().UtcDateTime, cancellationToken);
        if (AvailabilityEligibility.OverlapsAnyBlocking(row.StartsAt, row.EndsAt, blocking))
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.BlockedRemove);
        }

        await ClinicActorSession.DeclareClinicAdminAsync(db, viewerId, cancellationToken);
        row.Status = AvailabilityRules.RemovedStatus();
        if (await TrySaveAsync(db, cancellationToken) != SaveOutcome.Saved)
        {
            // Removing never overlaps; the only refusal is a dietitian who left the clinic meanwhile.
            return Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.NotFound, AvailabilityRules.Messages.NotFound);
        }

        return await RespondAsync(scope, db, row, Messages.Removed, cancellationToken);
    }

    private sealed record Located(
        DietitianAvailability? Row,
        Dietitian? Dietitian,
        ClinicManagementResult<ClinicAvailabilityChangeResponse>? Failure);

    /// <summary>
    /// Authorises the caller, then locks the dietitian (per-dietitian lock) and the window row, and re-reads both:
    /// the window must belong to a dietitian who is in this clinic now. Anything else is 404 without a reason.
    /// </summary>
    private static async Task<Located> LocateAsync(
        ApplicationDbContext db,
        Guid viewerId,
        Guid clinicId,
        Guid availabilityId,
        CancellationToken cancellationToken)
    {
        var denied = await AuthorizeAsync<ClinicAvailabilityChangeResponse>(db, viewerId, clinicId, cancellationToken);
        if (denied is not null)
        {
            return new Located(null, null, denied);
        }

        var owner = await db.DietitianAvailability.AsNoTracking()
            .Where(item => item.AvailabilityID == availabilityId)
            .Select(item => (Guid?)item.DietitianID)
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is not Guid dietitianId)
        {
            return new Located(null, null, Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.NotFound, AvailabilityRules.Messages.NotFound));
        }

        // Lock order, as everywhere: per-dietitian lock, then the dietitian row (inside ClinicDietitianAsync),
        // then the window row.
        await AvailabilityRules.LockDietitianAsync(db, dietitianId, cancellationToken);
        var dietitian = await ClinicDietitianAsync(db, clinicId, dietitianId, cancellationToken);
        if (dietitian is not null)
        {
            await AvailabilityRules.LockWindowAsync(db, availabilityId, cancellationToken);
        }

        var row = dietitian is null
            ? null
            : await db.DietitianAvailability.FirstOrDefaultAsync(
                item => item.AvailabilityID == availabilityId && item.DietitianID == dietitianId,
                cancellationToken);
        if (dietitian is null || row is null)
        {
            return new Located(null, null, Fail<ClinicAvailabilityChangeResponse>(ClinicManagementOutcome.NotFound, AvailabilityRules.Messages.NotFound));
        }

        return new Located(row, dietitian, null);
    }

    /// <summary>
    /// The dietitian, only while they are a Dietitian account in this clinic. Call after the per-dietitian lock.
    /// The dietitian row is locked FOR SHARE first (same connection and transaction), so a concurrent FR-072
    /// removal either commits before this read (and the dietitian is not found) or waits until this transaction ends.
    /// </summary>
    private static async Task<Dietitian?> ClinicDietitianAsync(
        ApplicationDbContext db,
        Guid clinicId,
        Guid dietitianId,
        CancellationToken cancellationToken)
    {
        await AvailabilityRules.LockDietitianRowAsync(db, dietitianId, cancellationToken);
        var dietitian = await db.Dietitians.AsNoTracking()
            .FirstOrDefaultAsync(item => item.DietitianID == dietitianId && item.ClinicID == clinicId, cancellationToken);
        if (dietitian is null)
        {
            return null;
        }

        var isDietitian = await db.Users.AsNoTracking()
            .AnyAsync(item => item.UserID == dietitianId && item.Role == DomainRules.Roles.Dietitian, cancellationToken);
        return isDietitian ? dietitian : null;
    }

    internal static bool Matches(DietitianAvailability row, ClinicAvailabilityExpected expected) =>
        row.StartsAt == expected.StartsAt.UtcDateTime
        && row.EndsAt == expected.EndsAt.UtcDateTime
        && string.Equals(row.Mode, expected.Mode?.Trim(), StringComparison.OrdinalIgnoreCase)
        && string.Equals(row.Status, expected.Status?.Trim(), StringComparison.OrdinalIgnoreCase);

    private async Task<ClinicManagementResult<ClinicAvailabilityChangeResponse>> RespondAsync(
        UserDatabaseScope scope,
        ApplicationDbContext db,
        DietitianAvailability row,
        string message,
        CancellationToken cancellationToken)
    {
        var name = await db.Users.AsNoTracking()
            .Where(item => item.UserID == row.DietitianID)
            .Select(item => item.FullName)
            .FirstOrDefaultAsync(cancellationToken);
        var blocking = await AvailabilityEligibility.LoadBlockingIntervalsAsync(
            db, row.DietitianID, _clock.GetUtcNow().UtcDateTime, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<ClinicAvailabilityChangeResponse>.Ok(new ClinicAvailabilityChangeResponse
        {
            Message = message,
            Window = Map(row, string.IsNullOrWhiteSpace(name) ? "Dietitian" : name.Trim(), blocking),
        });
    }

    private static async Task<IReadOnlyList<ClinicAvailabilityDietitian>> RosterAsync(
        ApplicationDbContext db,
        Guid clinicId,
        CancellationToken cancellationToken)
    {
        var rows = await (
            from dietitian in db.Dietitians.AsNoTracking()
            join account in db.Users.AsNoTracking() on dietitian.DietitianID equals account.UserID
            where dietitian.ClinicID == clinicId && account.Role == DomainRules.Roles.Dietitian
            select new { dietitian.DietitianID, account.FullName, dietitian.OffersOnline, dietitian.OffersInPerson })
            .ToListAsync(cancellationToken);
        return rows
            .Select(item => new ClinicAvailabilityDietitian
            {
                DietitianId = item.DietitianID,
                Name = string.IsNullOrWhiteSpace(item.FullName) ? "Dietitian" : item.FullName.Trim(),
                OffersOnline = item.OffersOnline,
                OffersInPerson = item.OffersInPerson,
            })
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.DietitianId)
            .ToList();
    }

    private static async Task<Dictionary<Guid, IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)>>> BlockingAsync(
        ApplicationDbContext db,
        IReadOnlyList<Guid> dietitianIds,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)>>();
        foreach (var id in dietitianIds)
        {
            result[id] = await AvailabilityEligibility.LoadBlockingIntervalsAsync(db, id, now, cancellationToken);
        }

        return result;
    }

    private static ClinicAvailabilityWindow Map(
        DietitianAvailability row,
        string dietitianName,
        IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)> blocking)
    {
        var isOpen = string.Equals(row.Status, AvailabilityRules.OpenStatus(), StringComparison.Ordinal);
        var hasBlocking = isOpen && AvailabilityEligibility.OverlapsAnyBlocking(row.StartsAt, row.EndsAt, blocking);
        return new ClinicAvailabilityWindow
        {
            AvailabilityId = row.AvailabilityID,
            DietitianId = row.DietitianID,
            DietitianName = dietitianName,
            StartsAt = DateTime.SpecifyKind(row.StartsAt, DateTimeKind.Utc),
            EndsAt = DateTime.SpecifyKind(row.EndsAt, DateTimeKind.Utc),
            Mode = row.Mode,
            Status = row.Status,
            HasBlockingAppointment = hasBlocking,
            CanEdit = isOpen && !hasBlocking,
            CanRemove = isOpen && !hasBlocking,
        };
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

        if (!await ClinicManagementService.Owned(db, viewerId).AnyAsync(item => item.ClinicID == clinicId, cancellationToken))
        {
            return Fail<T>(ClinicManagementOutcome.NotFound, ClinicManagementService.Messages.NotFound);
        }

        return null;
    }

    private enum SaveOutcome
    {
        Saved,
        Overlap,
        NotInClinic,
    }

    // The scope is disposed without commit after a refusal, so the failed transaction is rolled back.
    private static async Task<SaveOutcome> TrySaveAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return SaveOutcome.Saved;
        }
        catch (DbUpdateException exception) when (AvailabilityRules.IsOpenOverlapViolation(exception))
        {
            return SaveOutcome.Overlap;
        }
        catch (DbUpdateException exception) when (AvailabilityRules.IsChangeNotAuthorised(exception))
        {
            return SaveOutcome.NotInClinic;
        }
    }

    private static ClinicManagementResult<T> Fail<T>(ClinicManagementOutcome outcome, string message)
        where T : class =>
        ClinicManagementResult<T>.Fail(outcome, message);

    private static ClinicManagementResult<T> Unavailable<T>()
        where T : class =>
        ClinicManagementResult<T>.Fail(ClinicManagementOutcome.Unavailable, ClinicManagementService.Messages.Unavailable);

    private static ClinicManagementResult<ClinicAvailabilityChangeResponse> Invalid(string field, string message) =>
        ClinicManagementResult<ClinicAvailabilityChangeResponse>.Fail(
            ClinicManagementOutcome.Invalid,
            message,
            new Dictionary<string, string[]> { [field] = [message] });
}
