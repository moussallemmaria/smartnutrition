using System.Globalization;
using SmartNutrition.Data;

namespace SmartNutrition.Tracking;

/// <summary>
/// FR-047. Pure validation for device/service step sync payloads.
/// Does not invent steps or accept FR-048 workout types.
/// </summary>
public static class ActivityTrackingRules
{
    public const int MaxStepsPerDay = 200_000;
    public const int MaxLookbackDays = 30;

    public readonly record struct SyncPayload(
        DateOnly ActivityDate,
        int Steps,
        string Source);

    public readonly record struct ValidationResult(bool Succeeded, SyncPayload? Value, string? Error)
    {
        public static ValidationResult Ok(SyncPayload value) => new(true, value, null);
        public static ValidationResult Fail(string error) => new(false, null, error);
    }

    public static ValidationResult ValidateSync(
        string? activityDateText,
        int? steps,
        string? source,
        DateOnly todayLocal)
    {
        if (string.IsNullOrWhiteSpace(activityDateText)
            || !DateOnly.TryParseExact(
                activityDateText.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var activityDate))
        {
            return ValidationResult.Fail("Use an activityDate in yyyy-MM-dd form.");
        }

        if (activityDate > todayLocal)
        {
            return ValidationResult.Fail("Activity dates cannot be in the future for your profile timezone.");
        }

        if (activityDate < todayLocal.AddDays(-MaxLookbackDays))
        {
            return ValidationResult.Fail($"Activity dates older than {MaxLookbackDays} days cannot be synced.");
        }

        if (steps is null)
        {
            return ValidationResult.Fail("Steps are required.");
        }

        if (steps < 0 || steps > MaxStepsPerDay)
        {
            return ValidationResult.Fail($"Steps must be between 0 and {MaxStepsPerDay}.");
        }

        var normalizedSource = (source ?? string.Empty).Trim();
        if (!DomainRules.ActivitySources.DeviceOrService.Contains(normalizedSource, StringComparer.Ordinal))
        {
            return ValidationResult.Fail("Source must be Phone or FitnessService for activity tracking sync.");
        }

        return ValidationResult.Ok(new SyncPayload(activityDate, steps.Value, normalizedSource));
    }
}
