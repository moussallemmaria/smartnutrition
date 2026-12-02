using SmartNutrition.Billing;
using Xunit;

namespace SmartNutrition.Tests;

public class UserLocalCalendarTests
{
    [Fact]
    public void MonthUtcRange_uses_profile_timezone_calendar_month()
    {
        var now = new DateTimeOffset(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Beirut");
        var expectedStart = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 11, 1, 0, 0, 0), zone);
        var expectedEnd = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, 1, 0, 0, 0), zone);

        var (start, end) = UserLocalCalendar.MonthUtcRange(now, "Asia/Beirut");

        Assert.Equal(expectedStart, start);
        Assert.Equal(expectedEnd, end);
        Assert.Equal(new DateOnly(2026, 11, 15), UserLocalCalendar.Today(now, "Asia/Beirut"));
    }

    [Fact]
    public void MonthUtcRange_falls_back_to_utc_when_timezone_missing()
    {
        var now = new DateTimeOffset(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);
        var (start, end) = UserLocalCalendar.MonthUtcRange(now, null);

        Assert.Equal(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), end);
        Assert.Equal(new DateOnly(2026, 11, 15), UserLocalCalendar.Today(now, null));
    }

    [Fact]
    public void MonthUtcRange_falls_back_to_utc_when_timezone_invalid()
    {
        var now = new DateTimeOffset(2026, 12, 1, 0, 30, 0, TimeSpan.Zero);
        var (start, end) = UserLocalCalendar.MonthUtcRange(now, "Not/AZone");

        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), end);
    }
}
