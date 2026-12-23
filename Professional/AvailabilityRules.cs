using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Data;

namespace SmartNutrition.Professional;

/// <summary>
/// FR-062 availability rules, shared since FR-073 by the dietitian's own flow
/// (<see cref="DietitianAvailabilityService"/>) and the clinic administrator's flow
/// (<c>ClinicAvailabilityService</c>), so both enforce identical checks with identical messages.
/// <para>
/// Concurrency (FR-073): every change to one dietitian's windows, and every new booking, first takes the
/// transaction-scoped lock <see cref="LockDietitianAsync"/>, then locks the window row it changes; the
/// database exclusion constraint EX_DietitianAvailability_Open_NoOverlap is the final safeguard.
/// </para>
/// </summary>
public static class AvailabilityRules
{
    public static class Messages
    {
        public const string TimesRequired = "Start and end times are required.";
        public const string StartBeforeEnd = "Start time must be before end time.";
        public const string NoPastStart = "Availability cannot start in the past.";
        public const string InvalidMode = "Mode must be Online, InPerson, or Either.";
        public const string NoOnline = "This dietitian profile does not offer online appointments.";
        public const string NoInPerson = "This dietitian profile does not offer in-person appointments.";
        public const string NoModes = "This dietitian profile does not offer online or in-person appointments.";
        public const string Overlap = "That availability overlaps another open slot.";
        public const string NotFound = "That availability slot was not found.";
        public const string AlreadyRemoved = "That availability slot is already removed.";
        public const string BlockedChange = "That slot has a pending or booked appointment and cannot be changed.";
        public const string BlockedRemove = "That slot has a pending or booked appointment and cannot be removed.";
    }

    public const string OpenNoOverlapConstraint = "EX_DietitianAvailability_Open_NoOverlap";

    public static string? ValidateWindow(
        DateTimeOffset startsAt,
        DateTimeOffset endsAt,
        string? mode,
        Dietitian dietitian,
        DateTimeOffset now,
        bool allowPast)
    {
        if (startsAt == default || endsAt == default)
        {
            return Messages.TimesRequired;
        }

        if (startsAt >= endsAt)
        {
            return Messages.StartBeforeEnd;
        }

        if (!allowPast && startsAt < now)
        {
            return Messages.NoPastStart;
        }

        var normalized = NormalizeMode(mode);
        if (normalized is null)
        {
            return Messages.InvalidMode;
        }

        if (string.Equals(normalized, "Online", StringComparison.Ordinal) && !dietitian.OffersOnline)
        {
            return Messages.NoOnline;
        }

        if (string.Equals(normalized, "InPerson", StringComparison.Ordinal) && !dietitian.OffersInPerson)
        {
            return Messages.NoInPerson;
        }

        if (string.Equals(normalized, "Either", StringComparison.Ordinal)
            && !dietitian.OffersOnline
            && !dietitian.OffersInPerson)
        {
            return Messages.NoModes;
        }

        return null;
    }

    public static string? NormalizeMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return null;
        }

        var trimmed = mode.Trim();
        return DomainRules.AvailabilityModes.All.FirstOrDefault(item =>
            string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public static async Task<bool> HasOpenOverlapAsync(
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

    /// <summary>
    /// Serialises availability changes and bookings for one dietitian until the transaction ends.
    /// No effect on the in-memory provider used by unit tests.
    /// </summary>
    public static async Task LockDietitianAsync(ApplicationDbContext db, Guid dietitianId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            return;
        }

        var key = "smartnutrition.availability:" + dietitianId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))",
            cancellationToken);
    }

    /// <summary>Locks one window row until the transaction ends (call after <see cref="LockDietitianAsync"/>).</summary>
    public static async Task LockWindowAsync(ApplicationDbContext db, Guid availabilityId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            return;
        }

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM public.\"DietitianAvailability\" WHERE \"AvailabilityID\" = {availabilityId} FOR UPDATE",
            cancellationToken);
    }

    /// <summary>
    /// Message raised by the FR-073 audit trigger when a declared clinic administrator does not manage the
    /// dietitian's current clinic (for example, the dietitian left the clinic during the request).
    /// </summary>
    public const string ChangeNotAuthorised = "availability_change_not_authorised";

    /// <summary>
    /// Locks the dietitian row FOR SHARE until the transaction ends (call after <see cref="LockDietitianAsync"/>
    /// and before reading the dietitian's clinic). A concurrent FR-072 add or remove, which locks the row
    /// FOR UPDATE, then runs entirely before or after, and the next read sees its committed result.
    /// </summary>
    public static async Task LockDietitianRowAsync(ApplicationDbContext db, Guid dietitianId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            return;
        }

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM public.\"Dietitians\" WHERE \"DietitianID\" = {dietitianId} FOR SHARE",
            cancellationToken);
    }

    /// <summary>True when a save was refused by the FR-073 audit trigger because the actor is no longer authorised.</summary>
    public static bool IsChangeNotAuthorised(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgres
        && postgres.SqlState == PostgresErrorCodes.RaiseException
        && string.Equals(postgres.MessageText, ChangeNotAuthorised, StringComparison.Ordinal);

    /// <summary>True when a save failed on the open-window exclusion constraint.</summary>
    public static bool IsOpenOverlapViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException postgres
        && postgres.SqlState == PostgresErrorCodes.ExclusionViolation
        && string.Equals(postgres.ConstraintName, OpenNoOverlapConstraint, StringComparison.Ordinal);

    public static string OpenStatus() =>
        DomainRules.AvailabilityStatuses.All.First(status =>
            string.Equals(status, "Open", StringComparison.Ordinal));

    public static string RemovedStatus() =>
        DomainRules.AvailabilityStatuses.All.First(status =>
            string.Equals(status, "Removed", StringComparison.Ordinal));
}
