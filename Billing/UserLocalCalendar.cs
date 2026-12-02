namespace SmartNutrition.Billing;

/// <summary>
/// Calendar-day and calendar-month windows in the user's profile timezone,
/// with UTC fallback when the zone is missing or invalid.
/// </summary>
public static class UserLocalCalendar
{
    public static DateOnly Today(DateTimeOffset utcNow, string? timeZoneId)
    {
        var zone = ResolveZone(timeZoneId);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, zone).DateTime);
    }

    /// <summary>
    /// Inclusive start / exclusive end UTC bounds for the calendar month that contains
    /// <paramref name="utcNow"/> in the user's local timezone (UTC when unresolved).
    /// </summary>
    public static (DateTime StartUtc, DateTime EndUtcExclusive) MonthUtcRange(
        DateTimeOffset utcNow,
        string? timeZoneId)
    {
        var zone = ResolveZone(timeZoneId);
        var local = TimeZoneInfo.ConvertTime(utcNow, zone);
        var monthStartLocal = new DateTime(local.Year, local.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var nextMonthStartLocal = monthStartLocal.AddMonths(1);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(monthStartLocal, zone);
        var endUtcExclusive = TimeZoneInfo.ConvertTimeToUtc(nextMonthStartLocal, zone);
        return (startUtc, endUtcExclusive);
    }

    private static TimeZoneInfo ResolveZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            }
            catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // Fall through to UTC.
            }
        }

        return TimeZoneInfo.Utc;
    }
}
