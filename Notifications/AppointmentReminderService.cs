using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Notifications;

namespace SmartNutrition.Notifications;

public enum AppointmentReminderOutcome
{
    Success,
    NotFound,
    UnsupportedRole,
    InvalidRequest
}

public sealed class AppointmentReminderResult<T>
    where T : class
{
    private AppointmentReminderResult(AppointmentReminderOutcome outcome, T? value, string? message)
    {
        Outcome = outcome;
        Value = value;
        Message = message;
    }

    public AppointmentReminderOutcome Outcome { get; }
    public T? Value { get; }
    public string? Message { get; }

    public static AppointmentReminderResult<T> Ok(T value) => new(AppointmentReminderOutcome.Success, value, null);

    public static AppointmentReminderResult<T> Fail(AppointmentReminderOutcome outcome, string? message = null) =>
        new(outcome, null, message);
}

/// <summary>
/// FR-066 appointment reminder preferences for Regular Users and Dietitians.
/// Follows the FR-046 pattern without a schema change:
/// <list type="bullet">
/// <item>NotificationPreferences (UserID, "Appointment"): IsEnabled = at least one reminder is on.</item>
/// <item>One Notifications payload row (type Appointment, ScheduledAt/SentAt null) holding
/// <c>APPOINTMENT_REMINDER_SETTINGS_V1:{"leadMinutes":[1440,60]}</c>.</item>
/// </list>
/// No preference row means the approved default: both reminders on. Missing or malformed
/// stored configuration never fails a request. The device schedules the local notifications.
/// </summary>
public sealed class AppointmentReminderService
{
    public const string NotificationType = "Appointment";
    public const string SettingsPayloadPrefix = "APPOINTMENT_REMINDER_SETTINGS_V1:";
    public const int TwentyFourHoursMinutes = 24 * 60;
    public const int OneHourMinutes = 60;

    /// <summary>Approved lead times (BR-040), largest first.</summary>
    public static readonly IReadOnlyList<int> SupportedLeadMinutes = [TwentyFourHoursMinutes, OneHourMinutes];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const string Note =
        "Reminders are scheduled on this device for confirmed appointments. They need notification permission, "
        + "and changes made by the other person reach this device the next time the app syncs.";

    private readonly IUserDatabase _database;

    public AppointmentReminderService(IUserDatabase database)
    {
        _database = database;
    }

    public async Task<AppointmentReminderResult<AppointmentReminderPreferenceResponse>> GetAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureSupportedRoleAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return AppointmentReminderResult<AppointmentReminderPreferenceResponse>.Fail(access.Value);
        }

        var (remind24, remind1, isDefault) = await LoadAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return AppointmentReminderResult<AppointmentReminderPreferenceResponse>.Ok(
            ToResponse(remind24, remind1, isDefault));
    }

    public async Task<AppointmentReminderResult<AppointmentReminderPreferenceResponse>> SaveAsync(
        Guid userId,
        AppointmentReminderPreferenceRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Remind24Hours is null || request.Remind1Hour is null)
        {
            return AppointmentReminderResult<AppointmentReminderPreferenceResponse>.Fail(
                AppointmentReminderOutcome.InvalidRequest,
                "Choose on or off for both the 24-hour and the 1-hour reminder.");
        }

        var remind24 = request.Remind24Hours.Value;
        var remind1 = request.Remind1Hour.Value;

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureSupportedRoleAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return AppointmentReminderResult<AppointmentReminderPreferenceResponse>.Fail(access.Value);
        }

        var db = scope.Db;
        var row = await db.NotificationPreferences
            .SingleOrDefaultAsync(
                item => item.UserID == userId && item.NotificationType == NotificationType,
                cancellationToken);
        if (row is null)
        {
            row = new NotificationPreference { UserID = userId, NotificationType = NotificationType };
            db.NotificationPreferences.Add(row);
        }

        row.IsEnabled = remind24 || remind1;
        row.PreferredTime = null;

        var existingPayloads = await PayloadRows(db, userId).ToListAsync(cancellationToken);
        db.Notifications.RemoveRange(existingPayloads);
        db.Notifications.Add(new Notification
        {
            NotificationID = Guid.NewGuid(),
            UserID = userId,
            NotificationType = NotificationType,
            Message = SettingsPayloadPrefix + JsonSerializer.Serialize(
                new SettingsPayloadDto { LeadMinutes = LeadMinutes(remind24, remind1).ToList() },
                JsonOptions),
            ScheduledAt = null,
            SentAt = null
        });

        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return AppointmentReminderResult<AppointmentReminderPreferenceResponse>.Ok(
            ToResponse(remind24, remind1, isDefault: false));
    }

    /// <summary>
    /// No preference row → defaults (both on). Row disabled → both off. Row enabled →
    /// lead times from the payload; a missing, malformed, or empty payload falls back to both on.
    /// </summary>
    private static async Task<(bool Remind24, bool Remind1, bool IsDefault)> LoadAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var row = await db.NotificationPreferences.AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.UserID == userId && item.NotificationType == NotificationType,
                cancellationToken);
        if (row is null)
        {
            return (true, true, true);
        }

        if (!row.IsEnabled)
        {
            return (false, false, false);
        }

        var payload = await PayloadRows(db, userId).AsNoTracking()
            .OrderByDescending(item => item.NotificationID)
            .Select(item => item.Message)
            .FirstOrDefaultAsync(cancellationToken);
        var lead = ParseLeadMinutes(payload);
        if (lead is null || lead.Count == 0)
        {
            return (true, true, false);
        }

        return (lead.Contains(TwentyFourHoursMinutes), lead.Contains(OneHourMinutes), false);
    }

    private static IQueryable<Notification> PayloadRows(ApplicationDbContext db, Guid userId) =>
        db.Notifications.Where(item =>
            item.UserID == userId
            && item.NotificationType == NotificationType
            && item.ScheduledAt == null
            && item.SentAt == null
            && item.Message.StartsWith(SettingsPayloadPrefix));

    /// <summary>Only the approved lead times survive; anything else is ignored. Null when unreadable.</summary>
    public static IReadOnlyList<int>? ParseLeadMinutes(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)
            || !message.StartsWith(SettingsPayloadPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<SettingsPayloadDto>(
                message[SettingsPayloadPrefix.Length..],
                JsonOptions);
            return parsed?.LeadMinutes?
                .Where(minutes => SupportedLeadMinutes.Contains(minutes))
                .Distinct()
                .ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<int> LeadMinutes(bool remind24, bool remind1)
    {
        if (remind24)
        {
            yield return TwentyFourHoursMinutes;
        }

        if (remind1)
        {
            yield return OneHourMinutes;
        }
    }

    private static AppointmentReminderPreferenceResponse ToResponse(bool remind24, bool remind1, bool isDefault) =>
        new()
        {
            Remind24Hours = remind24,
            Remind1Hour = remind1,
            LeadMinutes = LeadMinutes(remind24, remind1).ToList(),
            IsDefault = isDefault,
            Note = Note,
        };

    private static async Task<AppointmentReminderOutcome?> EnsureSupportedRoleAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            return AppointmentReminderOutcome.NotFound;
        }

        return string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal)
               || string.Equals(user.Role, DomainRules.Roles.Dietitian, StringComparison.Ordinal)
            ? null
            : AppointmentReminderOutcome.UnsupportedRole;
    }

    private sealed class SettingsPayloadDto
    {
        public List<int>? LeadMinutes { get; set; }
    }
}
