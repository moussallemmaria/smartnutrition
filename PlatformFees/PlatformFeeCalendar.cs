using System.Globalization;
using SmartNutrition.Data;

namespace SmartNutrition.PlatformFees;

/// <summary>
/// FR-075 calendar rules: billing periods are calendar months in Asia/Beirut (BR-080), due on the 10th (BR-082),
/// and Overdue is derived as Due and today after the due date (BR-085). Never falls back to another calendar.
/// </summary>
public static class PlatformFeeCalendar
{
    public const string TimeZoneId = "Asia/Beirut";
    public const int DueDay = 10;
    public const string Due = "Due";
    public const string Paid = "Paid";
    public const string Waived = "Waived";
    public const string Overdue = "Overdue";

    private static readonly Lazy<TimeZoneInfo?> Beirut = new(Resolve);

    /// <summary>Null on a server without the Asia/Beirut zone: the fee services then report unavailable.</summary>
    public static TimeZoneInfo? Zone => Beirut.Value;

    public static DateOnly TodayOf(DateTime utcNow, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone));

    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    public static DateOnly PeriodEndOf(DateOnly periodStart) => periodStart.AddMonths(1).AddDays(-1);

    public static DateOnly DueDateOf(DateOnly periodStart) => periodStart.AddDays(DueDay - 1);

    public static bool IsFirstOfMonth(DateOnly day) => day.Day == 1;

    public static bool IsOverdue(string status, DateOnly dueDate, DateOnly today) =>
        string.Equals(status, Due, StringComparison.Ordinal) && today > dueDate;

    public static string DisplayStatusOf(string status, DateOnly dueDate, DateOnly today) =>
        IsOverdue(status, dueDate, today) ? Overdue : status;

    public static string MonthLabel(DateOnly month) =>
        month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>yyyy-MM to the first day of that month; false for anything else.</summary>
    public static bool TryParseMonth(string? value, out DateOnly month)
    {
        month = default;
        var text = value?.Trim();
        if (text is null || text.Length != 7
            || !DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        month = parsed;
        return true;
    }

    public static string[] Statuses => DomainRules.ClinicFeeStatuses.All;

    private static TimeZoneInfo? Resolve()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }
}
