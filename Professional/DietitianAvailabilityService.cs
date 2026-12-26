using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;

namespace SmartNutrition.Professional;

/// <summary>
/// FR-062 Dietitian Availability. Authenticated Dietitian accounts manage their own
/// DietitianAvailability rows (create / update / soft-remove). Never books appointments,
/// never invents payments, and never mutates another dietitian's windows. Soft-remove uses
/// Status=Removed so FR-060 browse (Open + EndsAt &gt; now) stops listing the slot.
/// </summary>
public sealed class DietitianAvailabilityService
{
    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;

    public DietitianAvailabilityService(IUserDatabase database, TimeProvider clock)
    {
        _database = database;
        _clock = clock;
    }

    public async Task<MealPlanResult<DietitianAvailabilityListResponse>> ListAsync(
        Guid dietitianId,
        DietitianAvailabilityListQuery? query,
        CancellationToken cancellationToken)
    {
        query ??= new DietitianAvailabilityListQuery();
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        var open = OpenStatus();
        var removed = RemovedStatus();
        var rowsQuery = db.DietitianAvailability.AsNoTracking()
            .Where(item => item.DietitianID == dietitianId);

        if (!query.IncludeRemoved)
        {
            rowsQuery = rowsQuery.Where(item => item.Status == open);
        }
        else
        {
            rowsQuery = rowsQuery.Where(item => item.Status == open || item.Status == removed);
        }

        if (query.From is { } from)
        {
            var fromUtc = from.UtcDateTime;
            rowsQuery = rowsQuery.Where(item => item.EndsAt > fromUtc);
        }

        if (query.To is { } to)
        {
            var toUtc = to.UtcDateTime;
            rowsQuery = rowsQuery.Where(item => item.StartsAt < toUtc);
        }

        // NFR-002: every lookup only needs the caller's id, so all go in one message, under the same RLS.
        var batch = new QueryBatch(db);
        var roleRead = batch.Add(
            db.Users.AsNoTracking().Where(user => user.UserID == dietitianId).Select(user => user.Role),
            row => row.GetString(0));
        var statusRead = batch.Add(
            db.Dietitians.AsNoTracking().Where(item => item.DietitianID == dietitianId).Select(item => item.VerificationStatus),
            row => row.GetString(0));
        var rowsRead = batch.Add(rowsQuery.OrderBy(item => item.StartsAt));
        var clinicRead = batch.Add(db.Clinics.AsNoTracking()
            .Where(clinic => db.Dietitians.Any(item => item.DietitianID == dietitianId && item.ClinicID == clinic.ClinicID)));
        var blockingRead = batch.Add(
            AvailabilityEligibility.BlockingIntervals(db, dietitianId, _clock.GetUtcNow().UtcDateTime),
            row => new AvailabilityEligibility.Interval(row.GetDateTime(0), row.GetDateTime(1)));
        await batch.ExecuteAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var gate = GateFor(roleRead.Rows.SingleOrDefault(), statusRead.Rows.SingleOrDefault() == "Verified");
        if (gate is not null)
        {
            return MealPlanResult<DietitianAvailabilityListResponse>.Fail(gate.Value);
        }

        var place = clinicRead.Rows.SingleOrDefault();
        var clinic = (EmptyToNull(place?.ClinicName), EmptyToNull(place?.Address));
        var blocking = blockingRead.Rows.Select(item => (item.StartsAt, item.EndsAt)).ToList();
        var items = rowsRead.Rows.Select(row => MapSlot(row, clinic, blocking)).ToList();
        return MealPlanResult<DietitianAvailabilityListResponse>.Ok(
            new DietitianAvailabilityListResponse { Items = items });
    }

    public async Task<MealPlanResult<DietitianAvailabilitySlotResponse>> CreateAsync(
        Guid dietitianId,
        CreateDietitianAvailabilityRequest request,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(gate.Value);
        }

        // FR-073: one change at a time per dietitian (also against the clinic administrator's flow).
        await AvailabilityRules.LockDietitianAsync(db, dietitianId, cancellationToken);

        var dietitian = await db.Dietitians.AsNoTracking()
            .FirstOrDefaultAsync(item => item.DietitianID == dietitianId, cancellationToken);
        if (dietitian is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.NotFound,
                "Dietitian profile was not found.");
        }

        var validation = ValidateWindow(
            request.StartsAt,
            request.EndsAt,
            request.Mode,
            dietitian,
            _clock.GetUtcNow(),
            allowPast: false);
        if (validation is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                validation);
        }

        var startsAt = request.StartsAt.UtcDateTime;
        var endsAt = request.EndsAt.UtcDateTime;
        var mode = NormalizeMode(request.Mode)!;

        if (await HasOpenOverlapAsync(db, dietitianId, startsAt, endsAt, excludeId: null, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That availability overlaps another open slot.");
        }

        var row = new DietitianAvailability
        {
            AvailabilityID = Guid.NewGuid(),
            DietitianID = dietitianId,
            StartsAt = startsAt,
            EndsAt = endsAt,
            Mode = mode,
            Status = OpenStatus(),
        };
        db.DietitianAvailability.Add(row);
        if (!await TrySaveAsync(db, cancellationToken))
        {
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.Conflict,
                AvailabilityRules.Messages.Overlap);
        }

        var clinic = await LoadClinicAsync(db, dietitianId, cancellationToken);
        var blocking = await AvailabilityEligibility.LoadBlockingIntervalsAsync(
            db, dietitianId, _clock.GetUtcNow().UtcDateTime, cancellationToken);
        var response = MapSlot(row, clinic, blocking);

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianAvailabilitySlotResponse>.Ok(response);
    }

    public async Task<MealPlanResult<DietitianAvailabilitySlotResponse>> UpdateAsync(
        Guid dietitianId,
        Guid availabilityId,
        UpdateDietitianAvailabilityRequest request,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(gate.Value);
        }

        // FR-073: serialise with other changes to this dietitian's windows, then lock the window itself.
        await AvailabilityRules.LockDietitianAsync(db, dietitianId, cancellationToken);
        await AvailabilityRules.LockWindowAsync(db, availabilityId, cancellationToken);

        var row = await db.DietitianAvailability
            .FirstOrDefaultAsync(
                item => item.AvailabilityID == availabilityId && item.DietitianID == dietitianId,
                cancellationToken);
        if (row is null || string.Equals(row.Status, RemovedStatus(), StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That availability slot was not found.");
        }

        var blocking = await AvailabilityEligibility.LoadBlockingIntervalsAsync(
            db, dietitianId, _clock.GetUtcNow().UtcDateTime, cancellationToken);
        if (AvailabilityEligibility.OverlapsAnyBlocking(row.StartsAt, row.EndsAt, blocking))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That slot has a pending or booked appointment and cannot be changed.");
        }

        var dietitian = await db.Dietitians.AsNoTracking()
            .FirstOrDefaultAsync(item => item.DietitianID == dietitianId, cancellationToken);
        if (dietitian is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.NotFound,
                "Dietitian profile was not found.");
        }

        var validation = ValidateWindow(
            request.StartsAt,
            request.EndsAt,
            request.Mode,
            dietitian,
            _clock.GetUtcNow(),
            allowPast: false);
        if (validation is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                validation);
        }

        var startsAt = request.StartsAt.UtcDateTime;
        var endsAt = request.EndsAt.UtcDateTime;
        var mode = NormalizeMode(request.Mode)!;

        if (await HasOpenOverlapAsync(db, dietitianId, startsAt, endsAt, excludeId: availabilityId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That availability overlaps another open slot.");
        }

        row.StartsAt = startsAt;
        row.EndsAt = endsAt;
        row.Mode = mode;
        if (!await TrySaveAsync(db, cancellationToken))
        {
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.Conflict,
                AvailabilityRules.Messages.Overlap);
        }

        var clinic = await LoadClinicAsync(db, dietitianId, cancellationToken);
        var response = MapSlot(row, clinic, blocking);

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianAvailabilitySlotResponse>.Ok(response);
    }

    public async Task<MealPlanResult<DietitianAvailabilitySlotResponse>> RemoveAsync(
        Guid dietitianId,
        Guid availabilityId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(gate.Value);
        }

        // FR-073: serialise with other changes to this dietitian's windows, then lock the window itself.
        await AvailabilityRules.LockDietitianAsync(db, dietitianId, cancellationToken);
        await AvailabilityRules.LockWindowAsync(db, availabilityId, cancellationToken);

        var row = await db.DietitianAvailability
            .FirstOrDefaultAsync(
                item => item.AvailabilityID == availabilityId && item.DietitianID == dietitianId,
                cancellationToken);
        if (row is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That availability slot was not found.");
        }

        if (string.Equals(row.Status, RemovedStatus(), StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That availability slot is already removed.");
        }

        var blocking = await AvailabilityEligibility.LoadBlockingIntervalsAsync(
            db, dietitianId, _clock.GetUtcNow().UtcDateTime, cancellationToken);
        if (AvailabilityEligibility.OverlapsAnyBlocking(row.StartsAt, row.EndsAt, blocking))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilitySlotResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That slot has a pending or booked appointment and cannot be removed.");
        }

        row.Status = RemovedStatus();
        await db.SaveChangesAsync(cancellationToken);

        var clinic = await LoadClinicAsync(db, dietitianId, cancellationToken);
        var response = MapSlot(row, clinic, blocking);

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<DietitianAvailabilitySlotResponse>.Ok(response);
    }

    // FR-073: the rules and messages live in AvailabilityRules, shared with the clinic administrator's flow.
    private static string? ValidateWindow(
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        string? mode,
        Dietitian dietitian,
        DateTimeOffset now,
        bool allowPast) =>
        AvailabilityRules.ValidateWindow(startsAt, endsAt, mode, dietitian, now, allowPast);

    private static string? NormalizeMode(string? mode) => AvailabilityRules.NormalizeMode(mode);

    private static Task<bool> HasOpenOverlapAsync(
        ApplicationDbContext db,
        Guid dietitianId,
        DateTime startsAt,
        DateTime endsAt,
        Guid? excludeId,
        CancellationToken cancellationToken) =>
        AvailabilityRules.HasOpenOverlapAsync(db, dietitianId, startsAt, endsAt, excludeId, cancellationToken);

    /// <summary>
    /// Saves; returns false (transaction left uncommitted, so it rolls back) only when the database
    /// exclusion constraint rejected an overlapping open window that the check above could not see.
    /// </summary>
    private static async Task<bool> TrySaveAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (AvailabilityRules.IsOpenOverlapViolation(exception))
        {
            return false;
        }
    }

    private static async Task<(string? Name, string? Address)> LoadClinicAsync(
        ApplicationDbContext db,
        Guid dietitianId,
        CancellationToken cancellationToken)
    {
        var dietitian = await db.Dietitians.AsNoTracking()
            .FirstOrDefaultAsync(item => item.DietitianID == dietitianId, cancellationToken);
        if (dietitian?.ClinicID is not { } clinicId)
        {
            return (null, null);
        }

        var clinic = await db.Clinics.AsNoTracking()
            .FirstOrDefaultAsync(item => item.ClinicID == clinicId, cancellationToken);
        return (EmptyToNull(clinic?.ClinicName), EmptyToNull(clinic?.Address));
    }

    private static DietitianAvailabilitySlotResponse MapSlot(
        DietitianAvailability row,
        (string? Name, string? Address) clinic,
        IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)> blocking)
    {
        var isOpen = string.Equals(row.Status, OpenStatus(), StringComparison.Ordinal);
        var hasBlocking = isOpen
            && AvailabilityEligibility.OverlapsAnyBlocking(row.StartsAt, row.EndsAt, blocking);
        return new DietitianAvailabilitySlotResponse
        {
            AvailabilityId = row.AvailabilityID,
            StartsAt = ToOffset(row.StartsAt),
            EndsAt = ToOffset(row.EndsAt),
            Mode = row.Mode,
            Status = row.Status,
            HasBlockingAppointment = hasBlocking,
            CanEdit = isOpen && !hasBlocking,
            CanRemove = isOpen && !hasBlocking,
            ClinicName = clinic.Name,
            ClinicAddress = clinic.Address,
        };
    }

    private static async Task<MealPlanOutcome?> EnsureDietitianAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (GateFor(user?.Role, verified: true) is { } refused)
        {
            return refused;
        }

        var verified = await db.Dietitians.AsNoTracking()
            .AnyAsync(item => item.DietitianID == userId && item.VerificationStatus == "Verified", cancellationToken);
        return GateFor(user!.Role, verified);
    }

    private static MealPlanOutcome? GateFor(string? role, bool verified)
    {
        if (role is null)
        {
            return MealPlanOutcome.NotFound;
        }

        if (!string.Equals(role, DomainRules.Roles.Dietitian, StringComparison.Ordinal))
        {
            return MealPlanOutcome.NotDietitian;
        }

        // FR-076 (BR-097): provider tools only for a Verified dietitian; Pending or Rejected stay refused server-side.
        return verified ? null : MealPlanOutcome.DietitianNotVerified;
    }

    private static string OpenStatus() =>
        DomainRules.AvailabilityStatuses.All.First(status =>
            string.Equals(status, "Open", StringComparison.Ordinal));

    private static string RemovedStatus() =>
        DomainRules.AvailabilityStatuses.All.First(status =>
            string.Equals(status, "Removed", StringComparison.Ordinal));

    private static DateTimeOffset ToOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
