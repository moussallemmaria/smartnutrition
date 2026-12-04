using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Notifications;

namespace SmartNutrition.Notifications;

public enum WaterReminderOutcome
{
    Success,
    NotFound,
    NotRegularUser,
    InvalidRequest
}

public sealed class WaterReminderResult<T>
    where T : class
{
    private WaterReminderResult(WaterReminderOutcome outcome, T? value, string? message)
    {
        Outcome = outcome;
        Value = value;
        Message = message;
    }

    public WaterReminderOutcome Outcome { get; }
    public T? Value { get; }
    public string? Message { get; }

    public static WaterReminderResult<T> Ok(T value) => new(WaterReminderOutcome.Success, value, null);
    public static WaterReminderResult<T> Fail(WaterReminderOutcome outcome, string? message = null) =>
        new(outcome, null, message);
}

/// <summary>
/// FR-046. Persists water-reminder preferences for the authenticated user using the
/// existing NotificationPreferences row (type Water) plus a schedule payload notification
/// so WindowEnd / IntervalMinutes do not require a schema migration.
/// Device-local expo-notifications perform the actual OS scheduling.
/// </summary>
public sealed class WaterReminderService
{
    public const string SchedulePayloadPrefix = "WATER_REMINDER_SCHEDULE_V1:";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly string Disclaimer =
        "Water reminders are optional planning prompts, not medical advice. They do not mark water as consumed.";

    private readonly IUserDatabase _database;

    public WaterReminderService(IUserDatabase database)
    {
        _database = database;
    }

    public async Task<WaterReminderResult<WaterReminderPreferenceResponse>> GetAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return WaterReminderResult<WaterReminderPreferenceResponse>.Fail(access.Value);
        }

        var preference = await LoadPreferenceAsync(scope.Db, userId, cancellationToken);
        var timeZone = await LoadTimeZoneAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return WaterReminderResult<WaterReminderPreferenceResponse>.Ok(ToResponse(preference, timeZone));
    }

    public async Task<WaterReminderResult<WaterReminderPreferenceResponse>> SaveAsync(
        Guid userId,
        WaterReminderPreferenceRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryParseTime(request.StartTime, out var start)
            || !TryParseTime(request.EndTime, out var end))
        {
            return WaterReminderResult<WaterReminderPreferenceResponse>.Fail(
                WaterReminderOutcome.InvalidRequest,
                "Use HH:mm times for the reminder window.");
        }

        var validated = WaterReminderRules.Validate(
            request.Enabled,
            start,
            end,
            request.IntervalMinutes);
        if (!validated.Succeeded || validated.Value is null)
        {
            return WaterReminderResult<WaterReminderPreferenceResponse>.Fail(
                WaterReminderOutcome.InvalidRequest,
                validated.Message);
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return WaterReminderResult<WaterReminderPreferenceResponse>.Fail(access.Value);
        }

        await UpsertPreferenceAsync(scope.Db, userId, validated.Value, cancellationToken);
        await scope.Db.SaveChangesAsync(cancellationToken);
        var timeZone = await LoadTimeZoneAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return WaterReminderResult<WaterReminderPreferenceResponse>.Ok(ToResponse(validated.Value, timeZone));
    }

    private static async Task<WaterReminderOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            return WaterReminderOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return WaterReminderOutcome.NotRegularUser;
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
            .SingleOrDefaultAsync(cancellationToken);
        return string.IsNullOrWhiteSpace(timeZone) ? "UTC" : timeZone;
    }

    private static async Task<WaterReminderRules.Preference> LoadPreferenceAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var row = await db.NotificationPreferences.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.UserID == userId && item.NotificationType == WaterReminderRules.NotificationType,
                cancellationToken);

        var payload = await db.Notifications.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.NotificationType == WaterReminderRules.NotificationType
                && item.ScheduledAt == null
                && item.SentAt == null
                && item.Message.StartsWith(SchedulePayloadPrefix))
            .OrderByDescending(item => item.NotificationID)
            .Select(item => item.Message)
            .FirstOrDefaultAsync(cancellationToken);

        var schedule = ParseSchedulePayload(payload);
        var start = row?.PreferredTime ?? schedule.StartTime ?? WaterReminderRules.DefaultStart;
        var end = schedule.EndTime ?? WaterReminderRules.DefaultEnd;
        var interval = schedule.IntervalMinutes ?? WaterReminderRules.DefaultIntervalMinutes;
        var enabled = row?.IsEnabled == true;

        var validated = WaterReminderRules.Validate(enabled, start, end, interval);
        return validated.Value ?? WaterReminderRules.Defaults(enabled);
    }

    private static async Task UpsertPreferenceAsync(
        ApplicationDbContext db,
        Guid userId,
        WaterReminderRules.Preference preference,
        CancellationToken cancellationToken)
    {
        var row = await db.NotificationPreferences
            .SingleOrDefaultAsync(
                item => item.UserID == userId && item.NotificationType == WaterReminderRules.NotificationType,
                cancellationToken);
        if (row is null)
        {
            row = new NotificationPreference
            {
                UserID = userId,
                NotificationType = WaterReminderRules.NotificationType
            };
            db.NotificationPreferences.Add(row);
        }

        row.IsEnabled = preference.Enabled;
        row.PreferredTime = preference.StartTime;

        var existingPayloads = await db.Notifications
            .Where(item => item.UserID == userId
                && item.NotificationType == WaterReminderRules.NotificationType
                && item.ScheduledAt == null
                && item.SentAt == null
                && item.Message.StartsWith(SchedulePayloadPrefix))
            .ToListAsync(cancellationToken);
        db.Notifications.RemoveRange(existingPayloads);

        db.Notifications.Add(new Notification
        {
            NotificationID = Guid.NewGuid(),
            UserID = userId,
            NotificationType = WaterReminderRules.NotificationType,
            Message = SchedulePayloadPrefix + JsonSerializer.Serialize(
                new SchedulePayloadDto
                {
                    Start = preference.StartTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    End = preference.EndTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    IntervalMinutes = preference.IntervalMinutes
                },
                JsonOptions),
            ScheduledAt = null,
            SentAt = null
        });
    }

    private static WaterReminderPreferenceResponse ToResponse(
        WaterReminderRules.Preference preference,
        string timeZoneId) =>
        new()
        {
            Enabled = preference.Enabled,
            StartTime = preference.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            EndTime = preference.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            IntervalMinutes = preference.IntervalMinutes,
            ReminderTimes = WaterReminderRules.ReminderTimes(preference)
                .Select(time => time.ToString("HH:mm", CultureInfo.InvariantCulture))
                .ToList(),
            TimeZoneId = timeZoneId,
            Disclaimer = Disclaimer
        };

    private static bool TryParseTime(string? value, out TimeOnly time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return TimeOnly.TryParseExact(
                   value.Trim(),
                   ["HH:mm", "H:mm", "HH:mm:ss", "H:mm:ss"],
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.None,
                   out time)
               || TimeOnly.TryParse(value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    private static SchedulePayloadDto ParseSchedulePayload(string? message)
    {
        if (string.IsNullOrWhiteSpace(message) || !message.StartsWith(SchedulePayloadPrefix, StringComparison.Ordinal))
        {
            return new SchedulePayloadDto();
        }

        try
        {
            var json = message[SchedulePayloadPrefix.Length..];
            var parsed = JsonSerializer.Deserialize<SchedulePayloadDto>(json, JsonOptions)
                ?? new SchedulePayloadDto();
            return parsed;
        }
        catch (JsonException)
        {
            return new SchedulePayloadDto();
        }
    }

    private sealed class SchedulePayloadDto
    {
        public string? Start { get; set; }
        public string? End { get; set; }
        public int? IntervalMinutes { get; set; }

        public TimeOnly? StartTime =>
            Start is not null
            && TimeOnly.TryParse(Start, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                ? time
                : null;

        public TimeOnly? EndTime =>
            End is not null
            && TimeOnly.TryParse(End, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                ? time
                : null;
    }
}
