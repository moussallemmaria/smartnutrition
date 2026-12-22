using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.PlatformFees;

namespace SmartNutrition.Admin;

/// <summary>
/// FR-077 System Administrator overview: platform-wide counts only. No names, emails, messages, amounts, payment
/// references, photos, health records or physical activity records are read into the response; every figure is a
/// COUNT. Read-only, so nothing is audited (BR-114 records changes, not reads).
/// </summary>
public sealed class AdminOverviewResponse
{
    public DateTime GeneratedAt { get; init; }
    public required CountBreakdown Users { get; init; }
    public required CountBreakdown Dietitians { get; init; }
    public int Clinics { get; init; }
    public required CountBreakdown Appointments { get; init; }
    public required CountBreakdown Payments { get; init; }
    public int PendingDietitianApplications { get; init; }

    /// <summary>By stored status (Due, Paid, Waived) plus Overdue: Due fees past their due date, also counted in Due.</summary>
    public required CountBreakdown ClinicPlatformFees { get; init; }

    public required NotificationCounts Notifications { get; init; }
}

public sealed class CountBreakdown
{
    public int Total { get; init; }

    /// <summary>Every known value is present (zero when none); keys are role or status names, never data.</summary>
    public required IReadOnlyDictionary<string, int> ByStatus { get; init; }
}

public sealed class NotificationCounts
{
    public int Total { get; init; }
    public int Sent { get; init; }
    public int NotSent { get; init; }
}

public sealed class AdminOverviewService
{
    public static class Messages
    {
        public const string Forbidden = "Only a System Administrator can view the platform overview.";
        public const string Unavailable = "The platform overview is unavailable. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;

    public AdminOverviewService(ITrustedDatabase trusted, TimeProvider clock)
    {
        _trusted = trusted;
        _clock = clock;
    }

    /// <param name="adminId">From the validated access token only; the stored role is checked here.</param>
    public async Task<ClinicManagementResult<AdminOverviewResponse>> GetAsync(Guid adminId, CancellationToken cancellationToken)
    {
        var zone = PlatformFeeCalendar.Zone;
        if (!_trusted.IsConfigured || zone is null)
        {
            return ClinicManagementResult<AdminOverviewResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            if (!await PlatformFeeService.IsSystemAdminAsync(db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return ClinicManagementResult<AdminOverviewResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            var nowUtc = _clock.GetUtcNow().UtcDateTime;
            var today = PlatformFeeCalendar.TodayOf(nowUtc, zone);

            var users = Breakdown(DomainRules.Roles.All,
                await db.Users.AsNoTracking().GroupBy(item => item.Role)
                    .Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(item => item.Key, item => item.Count, cancellationToken));
            var dietitians = Breakdown(DomainRules.VerificationStatuses.All,
                await db.Dietitians.AsNoTracking().GroupBy(item => item.VerificationStatus)
                    .Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(item => item.Key, item => item.Count, cancellationToken));
            var appointments = Breakdown(DomainRules.AppointmentStatuses.All,
                await db.Appointments.AsNoTracking().GroupBy(item => item.Status)
                    .Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(item => item.Key, item => item.Count, cancellationToken));
            var payments = Breakdown(DomainRules.PaymentStatuses.All,
                await db.Payments.AsNoTracking().GroupBy(item => item.Status)
                    .Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(item => item.Key, item => item.Count, cancellationToken));
            var feeCounts = await db.ClinicPlatformFees.AsNoTracking().GroupBy(item => item.Status)
                .Select(group => new { group.Key, Count = group.Count() }).ToDictionaryAsync(item => item.Key, item => item.Count, cancellationToken);
            var overdue = await db.ClinicPlatformFees.AsNoTracking()
                .CountAsync(item => item.Status == PlatformFeeCalendar.Due && item.DueDate < today, cancellationToken);
            var fees = Breakdown(DomainRules.ClinicFeeStatuses.All, feeCounts);
            var feeStatuses = new Dictionary<string, int>(fees.ByStatus, StringComparer.Ordinal) { [PlatformFeeCalendar.Overdue] = overdue };

            var notificationsTotal = await db.Notifications.AsNoTracking().CountAsync(cancellationToken);
            var notificationsSent = await db.Notifications.AsNoTracking().CountAsync(item => item.SentAt != null, cancellationToken);

            var response = new AdminOverviewResponse
            {
                GeneratedAt = nowUtc,
                Users = users,
                Dietitians = dietitians,
                Clinics = await db.Clinics.AsNoTracking().CountAsync(cancellationToken),
                Appointments = appointments,
                Payments = payments,
                PendingDietitianApplications = await db.DietitianApplications.AsNoTracking()
                    .CountAsync(item => item.Status == DomainRules.DietitianApplicationStatuses.Pending, cancellationToken),
                ClinicPlatformFees = new CountBreakdown { Total = fees.Total, ByStatus = feeStatuses },
                Notifications = new NotificationCounts
                {
                    Total = notificationsTotal,
                    Sent = notificationsSent,
                    NotSent = notificationsTotal - notificationsSent,
                },
            };
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminOverviewResponse>.Ok(response);
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException { InnerException: NpgsqlException })
        {
            return ClinicManagementResult<AdminOverviewResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    /// <summary>Known values first (zero-filled); any unexpected stored value is kept so the total always adds up.</summary>
    private static CountBreakdown Breakdown(IEnumerable<string> known, IReadOnlyDictionary<string, int> counts)
    {
        var byStatus = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var value in known)
        {
            byStatus[value] = counts.GetValueOrDefault(value);
        }

        foreach (var (value, count) in counts)
        {
            byStatus.TryAdd(value, count);
        }

        return new CountBreakdown { Total = counts.Values.Sum(), ByStatus = byStatus };
    }
}
