using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Professional;

/// <summary>
/// Shared FR-060/062/063/064 rule: when an Open availability window is genuinely free to book.
/// Derived from blocking appointment overlaps (no Appointment→Availability FK).
/// Interval overlap uses half-open-safe boundary semantics:
/// <c>existing.Start &lt; candidate.End &amp;&amp; existing.End &gt; candidate.Start</c>
/// so touching endpoints do not conflict.
/// FR-068: a PendingDeposit hold blocks only until it expires (<see cref="AppointmentHold"/>),
/// so every loader takes the current time.
/// </summary>
public static class AvailabilityEligibility
{
    /// <summary>Statuses that can block. A PendingDeposit row blocks only while its hold is active.</summary>
    public static readonly string[] BlockingAppointmentStatuses = ["PendingDeposit", "Booked"];

    public static bool IntervalsOverlap(
        DateTime startsAt,
        DateTime endsAt,
        DateTime otherStartsAt,
        DateTime otherEndsAt) =>
        otherStartsAt < endsAt && otherEndsAt > startsAt;

    public static bool OverlapsAnyBlocking(
        DateTime startsAt,
        DateTime endsAt,
        IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)> blocking) =>
        blocking.Any(item => IntervalsOverlap(startsAt, endsAt, item.StartsAt, item.EndsAt));

    public static bool IsOpenStatus(string? status) =>
        string.Equals(status, "Open", StringComparison.Ordinal);

    public static bool WindowSupportsMode(string? windowMode, string? appointmentMode)
    {
        if (string.IsNullOrWhiteSpace(appointmentMode))
        {
            return true;
        }

        if (string.Equals(windowMode, "Either", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(windowMode, appointmentMode, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Eligible open window: Open status, not ended, mode compatible when requested,
    /// and no Booked or active-hold overlap for the same dietitian.
    /// </summary>
    public static bool IsEligibleOpenWindow(
        string status,
        DateTime startsAt,
        DateTime endsAt,
        DateTime nowUtc,
        IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)> blocking,
        string? windowMode = null,
        string? requestedAppointmentMode = null)
    {
        if (!IsOpenStatus(status))
        {
            return false;
        }

        if (endsAt <= nowUtc)
        {
            return false;
        }

        if (!WindowSupportsMode(windowMode, requestedAppointmentMode))
        {
            return false;
        }

        return !OverlapsAnyBlocking(startsAt, endsAt, blocking);
    }

    public static async Task<IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)>> LoadBlockingIntervalsAsync(
        ApplicationDbContext db,
        Guid dietitianId,
        DateTime nowUtc,
        CancellationToken cancellationToken,
        Guid? excludeAppointmentId = null)
    {
        var rows = await BlockingIntervals(db, dietitianId, nowUtc, excludeAppointmentId).ToListAsync(cancellationToken);
        return rows.Select(item => (item.StartsAt, item.EndsAt)).ToList();
    }

    public sealed record Interval(DateTime StartsAt, DateTime EndsAt);

    /// <summary>The blocking intervals as a query, so a caller can send it together with its other reads.</summary>
    public static IQueryable<Interval> BlockingIntervals(
        ApplicationDbContext db,
        Guid dietitianId,
        DateTime nowUtc,
        Guid? excludeAppointmentId = null) =>
        db.Appointments.AsNoTracking()
            .Where(AppointmentHold.Blocks(nowUtc))
            .Where(item =>
                item.DietitianID == dietitianId
                && (excludeAppointmentId == null || item.AppointmentID != excludeAppointmentId))
            .Select(item => new Interval(item.StartsAt, item.EndsAt));

    public static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)>>>
        LoadBlockingIntervalsByDietitianAsync(
            ApplicationDbContext db,
            IReadOnlyList<Guid> dietitianIds,
            DateTime nowUtc,
            CancellationToken cancellationToken)
    {
        if (dietitianIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<(DateTime, DateTime)>>();
        }

        var rows = await db.Appointments.AsNoTracking()
            .Where(AppointmentHold.Blocks(nowUtc))
            .Where(item => dietitianIds.Contains(item.DietitianID))
            .Select(item => new { item.DietitianID, item.StartsAt, item.EndsAt })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(item => item.DietitianID)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<(DateTime, DateTime)>)group
                    .Select(item => (item.StartsAt, item.EndsAt))
                    .ToList());
    }

    /// <summary>
    /// Cross-user blocking intervals. RLS on the user-scoped session only exposes the
    /// caller's own appointments, so PendingDeposit/Booked held by other clients are
    /// invisible there. When <see cref="ITrustedDatabase"/> is configured, read blockers
    /// through that login (BYPASSRLS SELECT only). Otherwise fall back to the provided
    /// user DbContext (in-memory tests / environments without TrustedConnection).
    /// </summary>
    public static async Task<IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)>>
        LoadBlockingIntervalsForEligibilityAsync(
            ITrustedDatabase? trusted,
            ApplicationDbContext userDb,
            Guid dietitianId,
            DateTime nowUtc,
            CancellationToken cancellationToken,
            Guid? excludeAppointmentId = null)
    {
        if (trusted is { IsConfigured: true })
        {
            await using var scope = await trusted.BeginAsync(cancellationToken);
            var rows = await LoadBlockingIntervalsAsync(
                scope.Db, dietitianId, nowUtc, cancellationToken, excludeAppointmentId);
            await scope.CommitAsync(cancellationToken);
            return rows;
        }

        return await LoadBlockingIntervalsAsync(userDb, dietitianId, nowUtc, cancellationToken, excludeAppointmentId);
    }

    public static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)>>>
        LoadBlockingIntervalsByDietitianForEligibilityAsync(
            ITrustedDatabase? trusted,
            ApplicationDbContext userDb,
            IReadOnlyList<Guid> dietitianIds,
            DateTime nowUtc,
            CancellationToken cancellationToken)
    {
        if (trusted is { IsConfigured: true })
        {
            await using var scope = await trusted.BeginAsync(cancellationToken);
            var rows = await LoadBlockingIntervalsByDietitianAsync(
                scope.Db, dietitianIds, nowUtc, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return rows;
        }

        return await LoadBlockingIntervalsByDietitianAsync(userDb, dietitianIds, nowUtc, cancellationToken);
    }

    /// <summary>
    /// NFR-002: the cross-user blocking intervals together with another read on the user session. The two run at the
    /// same time only when the intervals use the trusted login's own connection; one connection never runs two reads.
    /// </summary>
    public static async Task<(IReadOnlyDictionary<Guid, IReadOnlyList<(DateTime StartsAt, DateTime EndsAt)>> Blocking, T Other)>
        LoadBlockingWithAsync<T>(
            ITrustedDatabase? trusted,
            ApplicationDbContext userDb,
            IReadOnlyList<Guid> dietitianIds,
            DateTime nowUtc,
            Func<Task<T>> other,
            CancellationToken cancellationToken)
    {
        var blocking = LoadBlockingIntervalsByDietitianForEligibilityAsync(
            trusted, userDb, dietitianIds, nowUtc, cancellationToken);
        if (trusted is not { IsConfigured: true })
        {
            await blocking;
        }

        var otherRead = other();
        // Waits for both even when one fails, so nothing is still running when the caller closes its session.
        await Task.WhenAll(blocking, otherRead);
        return (await blocking, await otherRead);
    }
}
