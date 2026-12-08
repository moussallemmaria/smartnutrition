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
    private static readonly string[] BlockingAppointmentStatuses = ["PendingDeposit", "Booked"];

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

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<DietitianAvailabilityListResponse>.Fail(gate.Value);
        }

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

        var rows = await rowsQuery
            .OrderBy(item => item.StartsAt)
            .ToListAsync(cancellationToken);

        var clinic = await LoadClinicAsync(db, dietitianId, cancellationToken);
        var blocking = await LoadBlockingAppointmentsAsync(db, dietitianId, cancellationToken);
        var items = rows.Select(row => MapSlot(row, clinic, blocking)).ToList();

        await scope.CommitAsync(cancellationToken);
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
        await db.SaveChangesAsync(cancellationToken);

        var clinic = await LoadClinicAsync(db, dietitianId, cancellationToken);
        var blocking = await LoadBlockingAppointmentsAsync(db, dietitianId, cancellationToken);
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

        var blocking = await LoadBlockingAppointmentsAsync(db, dietitianId, cancellationToken);
        if (OverlapsAny(row.StartsAt, row.EndsAt, blocking))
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
        await db.SaveChangesAsync(cancellationToken);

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

        var blocking = await LoadBlockingAppointmentsAsync(db, dietitianId, cancellationToken);
        if (OverlapsAny(row.StartsAt, row.EndsAt, blocking))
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

    private static string? ValidateWindow(
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        string? mode,
        Dietitian dietitian,
        DateTimeOffset now,
        bool allowPast)
    {
        if (startsAt == default || endsAt == default)
        {
            return "Start and end times are required.";
        }

        if (startsAt >= endsAt)
        {
            return "Start time must be before end time.";
        }

        if (!allowPast && startsAt < now)
        {
            return "Availability cannot start in the past.";
        }

        var normalized = NormalizeMode(mode);
        if (normalized is null)
        {
            return "Mode must be Online, InPerson, or Either.";
        }

        if (string.Equals(normalized, "Online", StringComparison.Ordinal) && !dietitian.OffersOnline)
        {
            return "This dietitian profile does not offer online appointments.";
        }

        if (string.Equals(normalized, "InPerson", StringComparison.Ordinal) && !dietitian.OffersInPerson)
        {
            return "This dietitian profile does not offer in-person appointments.";
        }

        if (string.Equals(normalized, "Either", StringComparison.Ordinal)
            && !dietitian.OffersOnline
            && !dietitian.OffersInPerson)
        {
            return "This dietitian profile does not offer online or in-person appointments.";
        }

        return null;
    }

    private static string? NormalizeMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return null;
        }

        var trimmed = mode.Trim();
        return DomainRules.AvailabilityModes.All.FirstOrDefault(item =>
            string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<bool> HasOpenOverlapAsync(
        ApplicationDbContext db,
        Guid dietitianId,
        DateTime startsAt,
        DateTime endsAt,
        Guid? excludeId,
        CancellationToken cancellationToken)
    {
        var open = OpenStatus();
        var query = db.DietitianAvailability.AsNoTracking()
            .Where(item =>
                item.DietitianID == dietitianId
                && item.Status == open
                && item.StartsAt < endsAt
                && item.EndsAt > startsAt);
        if (excludeId is { } id)
        {
            query = query.Where(item => item.AvailabilityID != id);
        }

        return await query.AnyAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)>> LoadBlockingAppointmentsAsync(
        ApplicationDbContext db,
        Guid dietitianId,
        CancellationToken cancellationToken)
    {
        var rows = await db.Appointments.AsNoTracking()
            .Where(item =>
                item.DietitianID == dietitianId
                && BlockingAppointmentStatuses.Contains(item.Status))
            .Select(item => new { item.StartsAt, item.EndsAt })
            .ToListAsync(cancellationToken);
        return rows.Select(item => (item.StartsAt, item.EndsAt)).ToList();
    }

    private static bool OverlapsAny(
        DateTime startsAt,
        DateTime endsAt,
        IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)> appointments) =>
        appointments.Any(item => item.StartsAt < endsAt && item.EndsAt > startsAt);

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
        var hasBlocking = isOpen && OverlapsAny(row.StartsAt, row.EndsAt, blocking);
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
        if (user is null)
        {
            return MealPlanOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.Dietitian, StringComparison.Ordinal))
        {
            return MealPlanOutcome.NotDietitian;
        }

        return null;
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
