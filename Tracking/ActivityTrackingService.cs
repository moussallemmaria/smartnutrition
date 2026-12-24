using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Tracking;

namespace SmartNutrition.Tracking;

public enum ActivityTrackingOutcome
{
    Success,
    NotFound,
    NotRegularUser,
    InvalidRequest
}

public sealed class ActivityTrackingResult<T>
    where T : class
{
    private ActivityTrackingResult(ActivityTrackingOutcome outcome, T? value, string? message)
    {
        Outcome = outcome;
        Value = value;
        Message = message;
    }

    public ActivityTrackingOutcome Outcome { get; }
    public T? Value { get; }
    public string? Message { get; }

    public static ActivityTrackingResult<T> Ok(T value) => new(ActivityTrackingOutcome.Success, value, null);
    public static ActivityTrackingResult<T> Fail(ActivityTrackingOutcome outcome, string? message = null) =>
        new(outcome, null, message);
}

/// <summary>
/// FR-047. Persists supported daily step totals from phone/fitness sync into ActivityLogs
/// so progress analytics can display them. Never invents steps. FR-048 workouts are out of scope.
/// </summary>
public sealed class ActivityTrackingService
{
    public const string StepsActivityType = DomainRules.ActivityTypes.Steps;

    private static readonly string Disclaimer =
        "Activity tracking shows step totals obtained from your phone or a connected fitness service when available. "
        + "Missing permissions or unavailable sensors are not treated as zero steps. Workouts are tracked separately.";

    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;

    public ActivityTrackingService(IUserDatabase database, TimeProvider? clock = null)
    {
        _database = database;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<ActivityTrackingResult<ActivityTrackingSummaryResponse>> GetSummaryAsync(
        Guid userId,
        int days,
        CancellationToken cancellationToken)
    {
        var windowDays = Math.Clamp(days <= 0 ? 7 : days, 1, ActivityTrackingRules.MaxLookbackDays);

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return ActivityTrackingResult<ActivityTrackingSummaryResponse>.Fail(access.Value);
        }

        var timeZone = await LoadTimeZoneAsync(scope.Db, userId, cancellationToken);
        var today = UserLocalCalendar.Today(_clock.GetUtcNow(), timeZone);
        var windowStart = today.AddDays(-(windowDays - 1));

        var phone = DomainRules.ActivitySources.Phone;
        var fitness = DomainRules.ActivitySources.FitnessService;
        var rows = await scope.Db.ActivityLogs.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.ActivityType == StepsActivityType
                && item.ActivityDate >= windowStart
                && item.ActivityDate <= today
                && item.Steps != null
                && (item.Source == phone || item.Source == fitness))
            .OrderByDescending(item => item.ActivityDate)
            .ThenBy(item => item.Source)
            .ToListAsync(cancellationToken);

        await scope.CommitAsync(cancellationToken);

        // One row per day for display: prefer Phone over FitnessService when both exist.
        var byDay = rows
            .GroupBy(item => item.ActivityDate)
            .Select(group => PreferPhone(group))
            .OrderByDescending(item => item.ActivityDate)
            .ToList();

        var todayRow = byDay.FirstOrDefault(item => item.ActivityDate == today);
        var dtos = byDay.Select(ToDto).ToList();

        return ActivityTrackingResult<ActivityTrackingSummaryResponse>.Ok(new ActivityTrackingSummaryResponse
        {
            TimeZoneId = timeZone,
            Today = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TodaySteps = todayRow is null ? null : ToDto(todayRow),
            TotalStepsInWindow = byDay.Sum(item => item.Steps ?? 0),
            DayCountInWindow = byDay.Count,
            RecentDays = dtos,
            Disclaimer = Disclaimer
        });
    }

    public async Task<ActivityTrackingResult<ActivityDayDto>> SyncAsync(
        Guid userId,
        ActivityTrackingSyncRequest request,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        await UserWriteLock.AcquireAsync(scope.Db, userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return ActivityTrackingResult<ActivityDayDto>.Fail(access.Value);
        }

        var timeZone = await LoadTimeZoneAsync(scope.Db, userId, cancellationToken);
        var today = UserLocalCalendar.Today(_clock.GetUtcNow(), timeZone);
        var validated = ActivityTrackingRules.ValidateSync(
            request.ActivityDate,
            request.Steps,
            request.Source,
            today);
        if (!validated.Succeeded || validated.Value is null)
        {
            await scope.CommitAsync(cancellationToken);
            return ActivityTrackingResult<ActivityDayDto>.Fail(
                ActivityTrackingOutcome.InvalidRequest,
                validated.Error);
        }

        var payload = validated.Value.Value;
        var existing = await scope.Db.ActivityLogs
            .Where(item => item.UserID == userId
                && item.ActivityDate == payload.ActivityDate
                && item.ActivityType == StepsActivityType
                && item.Source == payload.Source)
            .OrderBy(item => item.ActivityID)
            .ToListAsync(cancellationToken);

        ActivityLog row;
        if (existing.Count == 0)
        {
            row = new ActivityLog
            {
                ActivityID = Guid.NewGuid(),
                UserID = userId,
                ActivityDate = payload.ActivityDate,
                ActivityType = StepsActivityType,
                Source = payload.Source,
                DurationMinutes = null,
                Steps = payload.Steps
            };
            scope.Db.ActivityLogs.Add(row);
        }
        else
        {
            row = existing[0];
            row.Steps = payload.Steps;
            // Collapse accidental duplicates for the same upsert key.
            if (existing.Count > 1)
            {
                scope.Db.ActivityLogs.RemoveRange(existing.Skip(1));
            }
        }

        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ActivityTrackingResult<ActivityDayDto>.Ok(ToDto(row));
    }

    private static ActivityLog PreferPhone(IEnumerable<ActivityLog> group)
    {
        var list = group.ToList();
        return list.FirstOrDefault(item => item.Source == DomainRules.ActivitySources.Phone)
            ?? list[0];
    }

    private static ActivityDayDto ToDto(ActivityLog row) =>
        new()
        {
            ActivityDate = row.ActivityDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ActivityType = row.ActivityType,
            Source = row.Source ?? string.Empty,
            Steps = row.Steps ?? 0
        };

    private static async Task<ActivityTrackingOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => new { item.Role })
            .FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return ActivityTrackingOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return ActivityTrackingOutcome.NotRegularUser;
        }

        return null;
    }

    private static async Task<string> LoadTimeZoneAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .FirstOrDefaultAsync(cancellationToken);
        return string.IsNullOrWhiteSpace(timeZone) ? "UTC" : timeZone;
    }
}
