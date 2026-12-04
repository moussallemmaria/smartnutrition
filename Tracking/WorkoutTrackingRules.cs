using System.Globalization;
using SmartNutrition.Data;

namespace SmartNutrition.Tracking;

/// <summary>
/// FR-048. Pure validation for manually recorded workouts.
/// Does not invent duration, steps, calories, or FR-047 pedometer data.
/// </summary>
public static class WorkoutTrackingRules
{
    public const int MaxLookbackDays = 90;

    public readonly record struct CreatePayload(DateOnly WorkoutDate, string WorkoutType);

    public readonly record struct ValidationResult(bool Succeeded, CreatePayload? Value, string? Error)
    {
        public static ValidationResult Ok(CreatePayload value) => new(true, value, null);
        public static ValidationResult Fail(string error) => new(false, null, error);
    }

    public static ValidationResult ValidateCreate(
        string? workoutDateText,
        string? workoutType,
        DateOnly todayLocal)
    {
        if (string.IsNullOrWhiteSpace(workoutDateText)
            || !DateOnly.TryParseExact(
                workoutDateText.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var workoutDate))
        {
            return ValidationResult.Fail("Use a workoutDate in yyyy-MM-dd form.");
        }

        if (workoutDate > todayLocal)
        {
            return ValidationResult.Fail("Workout dates cannot be in the future for your profile timezone.");
        }

        if (workoutDate < todayLocal.AddDays(-MaxLookbackDays))
        {
            return ValidationResult.Fail($"Workout dates older than {MaxLookbackDays} days cannot be recorded.");
        }

        var normalizedType = (workoutType ?? string.Empty).Trim();
        if (!DomainRules.WorkoutActivityTypes.All.Contains(normalizedType, StringComparer.Ordinal))
        {
            return ValidationResult.Fail(
                "Workout type must be Cardio, Legs, UpperBody, or FullBody.");
        }

        return ValidationResult.Ok(new CreatePayload(workoutDate, normalizedType));
    }

    public static bool IsWorkoutActivityType(string? activityType) =>
        !string.IsNullOrWhiteSpace(activityType)
        && DomainRules.WorkoutActivityTypes.All.Contains(activityType.Trim(), StringComparer.Ordinal);
}
