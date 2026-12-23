namespace SmartNutrition.Models.Notifications;

/// <summary>FR-066. Both switches are required so a partial body cannot silently change the other one.</summary>
public sealed class AppointmentReminderPreferenceRequest
{
    /// <summary>Reminder 24 hours before a Booked appointment.</summary>
    public bool? Remind24Hours { get; init; }

    /// <summary>Reminder 1 hour before a Booked appointment.</summary>
    public bool? Remind1Hour { get; init; }
}

public sealed class AppointmentReminderPreferenceResponse
{
    public required bool Remind24Hours { get; init; }
    public required bool Remind1Hour { get; init; }

    /// <summary>Enabled lead times in minutes before the start (1440 and/or 60), largest first.</summary>
    public required IReadOnlyList<int> LeadMinutes { get; init; }

    /// <summary>True when the user has never saved appointment reminder preferences.</summary>
    public required bool IsDefault { get; init; }

    public required string Note { get; init; }
}
