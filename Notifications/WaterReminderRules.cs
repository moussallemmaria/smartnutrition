namespace SmartNutrition.Notifications;

/// <summary>
/// FR-046. Pure validation and schedule expansion for water reminders.
/// Local device notifications are scheduled by the Expo client; this rules module
/// is the shared contract for preference validation and reminder-time calculation.
/// </summary>
public static class WaterReminderRules
{
    public const string NotificationType = "Water";
    public const int DefaultIntervalMinutes = 120;
    public const int MinIntervalMinutes = 30;
    public const int MaxIntervalMinutes = 240;
    public static readonly TimeOnly DefaultStart = new(9, 0);
    public static readonly TimeOnly DefaultEnd = new(21, 0);

    public static readonly int[] SuggestedIntervals = [60, 90, 120, 180];

    public sealed record Preference(
        bool Enabled,
        TimeOnly StartTime,
        TimeOnly EndTime,
        int IntervalMinutes);

    public sealed record ValidationResult(bool Succeeded, string? Message, Preference? Value)
    {
        public static ValidationResult Ok(Preference value) => new(true, null, value);
        public static ValidationResult Fail(string message) => new(false, message, null);
    }

    public static Preference Defaults(bool enabled = false) =>
        new(enabled, DefaultStart, DefaultEnd, DefaultIntervalMinutes);

    public static ValidationResult Validate(
        bool enabled,
        TimeOnly? startTime,
        TimeOnly? endTime,
        int? intervalMinutes)
    {
        var start = startTime ?? DefaultStart;
        var end = endTime ?? DefaultEnd;
        var interval = intervalMinutes ?? DefaultIntervalMinutes;

        if (interval < MinIntervalMinutes || interval > MaxIntervalMinutes)
        {
            return ValidationResult.Fail(
                $"Choose a reminder interval between {MinIntervalMinutes} and {MaxIntervalMinutes} minutes.");
        }

        if (end <= start)
        {
            return ValidationResult.Fail("End time must be after start time on the same day.");
        }

        var spanMinutes = (int)(end - start).TotalMinutes;
        if (enabled && spanMinutes < interval)
        {
            return ValidationResult.Fail(
                "The reminder window must be at least as long as the chosen interval.");
        }

        return ValidationResult.Ok(new Preference(enabled, start, end, interval));
    }

    /// <summary>
    /// Reminder clock times within [start, end] stepping by interval.
    /// Includes start; includes end only when it lands exactly on a step.
    /// </summary>
    public static IReadOnlyList<TimeOnly> ReminderTimes(Preference preference)
    {
        if (!preference.Enabled)
        {
            return Array.Empty<TimeOnly>();
        }

        var times = new List<TimeOnly>();
        var cursor = preference.StartTime;
        while (cursor <= preference.EndTime)
        {
            times.Add(cursor);
            var next = cursor.AddMinutes(preference.IntervalMinutes);
            if (next <= cursor)
            {
                break;
            }

            cursor = next;
        }

        return times;
    }

    /// <summary>
    /// Absolute local DateTime offsets for scheduling, skipping times already past on
    /// <paramref name="localNow"/>'s calendar day. Always includes the next day's window
    /// so reminders continue after midnight without waiting for an app reopen.
    /// </summary>
    public static IReadOnlyList<DateTime> UpcomingLocalFireTimes(
        Preference preference,
        DateTime localNow,
        int daysAhead = 1)
    {
        if (!preference.Enabled || daysAhead < 0)
        {
            return Array.Empty<DateTime>();
        }

        var times = ReminderTimes(preference);
        if (times.Count == 0)
        {
            return Array.Empty<DateTime>();
        }

        var fires = new List<DateTime>();
        var today = DateOnly.FromDateTime(localNow);
        for (var dayOffset = 0; dayOffset <= daysAhead; dayOffset++)
        {
            var day = today.AddDays(dayOffset);
            foreach (var clock in times)
            {
                var fire = day.ToDateTime(clock);
                if (fire <= localNow)
                {
                    continue;
                }

                fires.Add(fire);
            }
        }

        return fires;
    }
}
