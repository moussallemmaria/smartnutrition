using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Professional;

/// <summary>
/// FR-068 / BR-052. An unpaid (PendingDeposit) appointment holds its slot for a fixed 30 minutes
/// after it was created, or until the appointment starts if that is sooner. After that the hold is
/// expired: it no longer blocks the slot, it cannot be paid, and it is cancelled.
///
/// The same formula is enforced by the database (Scripts/ApplyAppointmentHoldTimestamp.sql):
/// a PendingDeposit row cannot become Booked once
/// <c>clock_timestamp() &gt;= LEAST("CreatedAt" + interval '30 minutes', "StartsAt")</c>.
/// A row created before FR-068 has no CreatedAt; then only the start time applies (LEAST ignores NULL).
/// </summary>
public static class AppointmentHold
{
    public const string PendingDepositStatus = "PendingDeposit";
    public const string BookedStatus = "Booked";
    public const string CancelledStatus = "Cancelled";

    /// <summary>BR-052: fixed, not configurable, so the app and the database rule cannot disagree.</summary>
    public static readonly TimeSpan Duration = TimeSpan.FromMinutes(30);

    /// <summary>Message for a payment or booking attempt on an expired hold.</summary>
    public const string ExpiredMessage =
        "This reservation expired because the deposit was not paid within 30 minutes. Book the time again.";

    public static DateTime ExpiresAt(DateTime? createdAt, DateTime startsAt)
    {
        if (createdAt is DateTime created)
        {
            var holdEnd = created + Duration;
            return holdEnd < startsAt ? holdEnd : startsAt;
        }

        return startsAt;
    }

    public static bool IsPendingDeposit(Appointment row) =>
        string.Equals(row.Status, PendingDepositStatus, StringComparison.Ordinal);

    /// <summary>True for a PendingDeposit row whose hold has ended at <paramref name="nowUtc"/>.</summary>
    public static bool IsExpired(Appointment row, DateTime nowUtc) =>
        IsPendingDeposit(row) && nowUtc >= ExpiresAt(row.CreatedAt, row.StartsAt);

    /// <summary>
    /// Rows that occupy the dietitian's time: Booked, or a PendingDeposit hold that has not expired.
    /// Translatable by EF (PostgreSQL and the in-memory provider).
    /// </summary>
    public static Expression<Func<Appointment, bool>> Blocks(DateTime nowUtc)
    {
        var cutoff = nowUtc - Duration;
        return item => item.Status == BookedStatus
            || (item.Status == PendingDepositStatus
                && item.StartsAt > nowUtc
                && (item.CreatedAt == null || item.CreatedAt > cutoff));
    }

    /// <summary>PendingDeposit rows whose hold has ended. The exact complement of the hold part of <see cref="Blocks"/>.</summary>
    public static Expression<Func<Appointment, bool>> Expired(DateTime nowUtc)
    {
        var cutoff = nowUtc - Duration;
        return item => item.Status == PendingDepositStatus
            && (item.StartsAt <= nowUtc || (item.CreatedAt != null && item.CreatedAt <= cutoff));
    }

    /// <summary>
    /// Cancels expired holds. Optional filters narrow it to one dietitian's overlapping time or one user.
    /// On PostgreSQL this is a single conditional UPDATE: a row that a concurrent payment has already
    /// moved to Booked no longer matches (the WHERE is re-checked after the row lock), so a confirmed
    /// appointment is never cancelled. Only the status changes; price, currency and deposit are untouched.
    /// Returns the number of holds released.
    /// </summary>
    public static async Task<int> ReleaseExpiredAsync(
        ApplicationDbContext db,
        DateTime nowUtc,
        CancellationToken cancellationToken,
        Guid? dietitianId = null,
        DateTime? overlapStartsAt = null,
        DateTime? overlapEndsAt = null,
        Guid? userId = null)
    {
        var query = db.Appointments.Where(Expired(nowUtc));
        if (dietitianId is Guid dietitian)
        {
            query = query.Where(item => item.DietitianID == dietitian);
        }

        if (overlapStartsAt is DateTime from && overlapEndsAt is DateTime to)
        {
            query = query.Where(item => item.StartsAt < to && item.EndsAt > from);
        }

        if (userId is Guid user)
        {
            query = query.Where(item => item.UserID == user);
        }

        if (db.Database.IsRelational())
        {
            return await query.ExecuteUpdateAsync(
                setters => setters.SetProperty(item => item.Status, CancelledStatus),
                cancellationToken);
        }

        var rows = await query.ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            row.Status = CancelledStatus;
        }

        if (rows.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return rows.Count;
    }
}
