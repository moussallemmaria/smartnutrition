using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Tracking;

namespace SmartNutrition.Tracking;

public enum WorkoutTrackingOutcome
{
    Success,
    NotFound,
    NotRegularUser,
    InvalidRequest
}

public sealed class WorkoutTrackingResult<T>
    where T : class
{
    private WorkoutTrackingResult(WorkoutTrackingOutcome outcome, T? value, string? message)
    {
        Outcome = outcome;
        Value = value;
        Message = message;
    }

    public WorkoutTrackingOutcome Outcome { get; }
    public T? Value { get; }
    public string? Message { get; }

    public static WorkoutTrackingResult<T> Ok(T value) => new(WorkoutTrackingOutcome.Success, value, null);
    public static WorkoutTrackingResult<T> Fail(WorkoutTrackingOutcome outcome, string? message = null) =>
        new(outcome, null, message);
}

/// <summary>
/// FR-048. Manually recorded workouts on ActivityLogs (Source = Manual).
/// Always inserts a new row on create — never upserts — so multiple workouts on one day stay independent.
/// FR-047 Steps rows are never created or modified here.
/// </summary>
public sealed class WorkoutTrackingService
{
    private static readonly string Disclaimer =
        "Workout tracking records manual workout days and types only. "
        + "It does not invent calories, distance, heart rate, or step totals. "
        + "Phone step tracking is separate.";

    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;

    public WorkoutTrackingService(IUserDatabase database, TimeProvider? clock = null)
    {
        _database = database;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<WorkoutTrackingResult<WorkoutHistoryResponse>> GetHistoryAsync(
        Guid userId,
        int days,
        CancellationToken cancellationToken)
    {
        var windowDays = Math.Clamp(days <= 0 ? 30 : days, 1, WorkoutTrackingRules.MaxLookbackDays);

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return WorkoutTrackingResult<WorkoutHistoryResponse>.Fail(access.Value);
        }

        var timeZone = await LoadTimeZoneAsync(scope.Db, userId, cancellationToken);
        var today = UserLocalCalendar.Today(_clock.GetUtcNow(), timeZone);
        var windowStart = today.AddDays(-(windowDays - 1));
        var cardio = DomainRules.WorkoutActivityTypes.Cardio;
        var legs = DomainRules.WorkoutActivityTypes.Legs;
        var upper = DomainRules.WorkoutActivityTypes.UpperBody;
        var full = DomainRules.WorkoutActivityTypes.FullBody;
        var manual = DomainRules.ActivitySources.Manual;

        var rows = await scope.Db.ActivityLogs.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.Source == manual
                && item.ActivityDate >= windowStart
                && item.ActivityDate <= today
                && (item.ActivityType == cardio
                    || item.ActivityType == legs
                    || item.ActivityType == upper
                    || item.ActivityType == full))
            .OrderByDescending(item => item.ActivityDate)
            .ThenByDescending(item => item.ActivityID)
            .ToListAsync(cancellationToken);

        await scope.CommitAsync(cancellationToken);

        return WorkoutTrackingResult<WorkoutHistoryResponse>.Ok(new WorkoutHistoryResponse
        {
            TimeZoneId = timeZone,
            Today = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            SupportedWorkoutTypes = DomainRules.WorkoutActivityTypes.All,
            Workouts = rows.Select(ToDto).ToList(),
            Disclaimer = Disclaimer
        });
    }

    public async Task<WorkoutTrackingResult<WorkoutRecordDto>> CreateAsync(
        Guid userId,
        WorkoutCreateRequest request,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return WorkoutTrackingResult<WorkoutRecordDto>.Fail(access.Value);
        }

        var timeZone = await LoadTimeZoneAsync(scope.Db, userId, cancellationToken);
        var today = UserLocalCalendar.Today(_clock.GetUtcNow(), timeZone);
        var validated = WorkoutTrackingRules.ValidateCreate(request.WorkoutDate, request.WorkoutType, today);
        if (!validated.Succeeded || validated.Value is null)
        {
            await scope.CommitAsync(cancellationToken);
            return WorkoutTrackingResult<WorkoutRecordDto>.Fail(
                WorkoutTrackingOutcome.InvalidRequest,
                validated.Error);
        }

        var payload = validated.Value.Value;
        var row = new ActivityLog
        {
            ActivityID = Guid.NewGuid(),
            UserID = userId,
            ActivityDate = payload.WorkoutDate,
            ActivityType = payload.WorkoutType,
            Source = DomainRules.ActivitySources.Manual,
            DurationMinutes = null,
            Steps = null
        };
        scope.Db.ActivityLogs.Add(row);
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return WorkoutTrackingResult<WorkoutRecordDto>.Ok(ToDto(row));
    }

    public async Task<WorkoutTrackingResult<WorkoutRecordDto>> UpdateAsync(
        Guid userId,
        Guid activityId,
        WorkoutUpdateRequest request,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return WorkoutTrackingResult<WorkoutRecordDto>.Fail(access.Value);
        }

        var row = await scope.Db.ActivityLogs
            .FirstOrDefaultAsync(
                item => item.ActivityID == activityId
                    && item.UserID == userId
                    && item.Source == DomainRules.ActivitySources.Manual,
                cancellationToken);
        if (row is null || !WorkoutTrackingRules.IsWorkoutActivityType(row.ActivityType))
        {
            await scope.CommitAsync(cancellationToken);
            return WorkoutTrackingResult<WorkoutRecordDto>.Fail(
                WorkoutTrackingOutcome.NotFound,
                "Workout was not found.");
        }

        var timeZone = await LoadTimeZoneAsync(scope.Db, userId, cancellationToken);
        var today = UserLocalCalendar.Today(_clock.GetUtcNow(), timeZone);
        var validated = WorkoutTrackingRules.ValidateCreate(
            request.WorkoutDate ?? row.ActivityDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            request.WorkoutType ?? row.ActivityType,
            today);
        if (!validated.Succeeded || validated.Value is null)
        {
            await scope.CommitAsync(cancellationToken);
            return WorkoutTrackingResult<WorkoutRecordDto>.Fail(
                WorkoutTrackingOutcome.InvalidRequest,
                validated.Error);
        }

        var payload = validated.Value.Value;
        row.ActivityDate = payload.WorkoutDate;
        row.ActivityType = payload.WorkoutType;
        row.Source = DomainRules.ActivitySources.Manual;
        row.Steps = null;
        // Duration stays null unless the user later supplies a real value via a future FR.

        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return WorkoutTrackingResult<WorkoutRecordDto>.Ok(ToDto(row));
    }

    public async Task<WorkoutTrackingResult<object>> DeleteAsync(
        Guid userId,
        Guid activityId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return WorkoutTrackingResult<object>.Fail(access.Value);
        }

        var row = await scope.Db.ActivityLogs
            .FirstOrDefaultAsync(
                item => item.ActivityID == activityId
                    && item.UserID == userId
                    && item.Source == DomainRules.ActivitySources.Manual,
                cancellationToken);
        if (row is null || !WorkoutTrackingRules.IsWorkoutActivityType(row.ActivityType))
        {
            await scope.CommitAsync(cancellationToken);
            return WorkoutTrackingResult<object>.Fail(
                WorkoutTrackingOutcome.NotFound,
                "Workout was not found.");
        }

        scope.Db.ActivityLogs.Remove(row);
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return WorkoutTrackingResult<object>.Ok(new { deleted = true, activityId });
    }

    private static WorkoutRecordDto ToDto(ActivityLog row) =>
        new()
        {
            ActivityId = row.ActivityID,
            WorkoutDate = row.ActivityDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            WorkoutType = row.ActivityType,
            WorkoutTypeLabel = DomainRules.WorkoutActivityTypes.DisplayLabel(row.ActivityType),
            Source = row.Source ?? DomainRules.ActivitySources.Manual
        };

    private static async Task<WorkoutTrackingOutcome?> EnsureUserAsync(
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
            return WorkoutTrackingOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return WorkoutTrackingOutcome.NotRegularUser;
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
