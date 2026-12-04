using SmartNutrition.Notifications;
using Xunit;

namespace SmartNutrition.Tests;

public class WaterReminderRulesTests
{
    [Fact]
    public void Valid_schedule_expands_deterministic_reminder_times()
    {
        var validated = WaterReminderRules.Validate(
            enabled: true,
            startTime: new TimeOnly(9, 0),
            endTime: new TimeOnly(13, 0),
            intervalMinutes: 120);
        Assert.True(validated.Succeeded);
        Assert.Equal(
            [new TimeOnly(9, 0), new TimeOnly(11, 0), new TimeOnly(13, 0)],
            WaterReminderRules.ReminderTimes(validated.Value!));
    }

    [Fact]
    public void End_before_or_equal_start_is_rejected()
    {
        var result = WaterReminderRules.Validate(true, new TimeOnly(18, 0), new TimeOnly(9, 0), 60);
        Assert.False(result.Succeeded);
        Assert.Contains("End time", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(300)]
    public void Interval_outside_bounds_is_rejected(int interval)
    {
        var result = WaterReminderRules.Validate(true, new TimeOnly(9, 0), new TimeOnly(21, 0), interval);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public void Upcoming_fire_times_skip_past_clocks_and_include_next_day()
    {
        var preference = WaterReminderRules.Defaults(enabled: true) with
        {
            StartTime = new TimeOnly(8, 0),
            EndTime = new TimeOnly(10, 0),
            IntervalMinutes = 60
        };
        var localNow = new DateTime(2026, 12, 4, 9, 30, 0);
        var fires = WaterReminderRules.UpcomingLocalFireTimes(preference, localNow, daysAhead: 1);
        Assert.Equal(
            [
                new DateTime(2026, 12, 4, 10, 0, 0),
                new DateTime(2026, 12, 5, 8, 0, 0),
                new DateTime(2026, 12, 5, 9, 0, 0),
                new DateTime(2026, 12, 5, 10, 0, 0)
            ],
            fires);
    }

    [Fact]
    public void Disabled_preference_produces_no_times()
    {
        Assert.Empty(WaterReminderRules.ReminderTimes(WaterReminderRules.Defaults(enabled: false)));
        Assert.Empty(WaterReminderRules.UpcomingLocalFireTimes(
            WaterReminderRules.Defaults(enabled: false),
            DateTime.Now));
    }
}
