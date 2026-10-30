using SmartNutrition.Models.Profile;

namespace SmartNutrition.Profiles;

public readonly record struct ProfileError(string Field, string Message);

public static class ProfileRules
{
    // The fields marked required are the inputs the nutrition assessment (FR-005) needs.
    public static IEnumerable<ProfileError> Validate(ProfileRequest request, DateOnly today)
    {
        var fullName = request.FullName?.Trim();
        if (string.IsNullOrEmpty(fullName) || fullName.Length < 2)
        {
            yield return new("fullName", "Enter your full name.");
        }
        else if (fullName.Length > ProfileValues.MaxFullNameLength)
        {
            yield return new("fullName", $"Full name must be {ProfileValues.MaxFullNameLength} characters or fewer.");
        }

        if (request.DateOfBirth is not { } dateOfBirth)
        {
            yield return new("dateOfBirth", "Enter your date of birth.");
        }
        else if (dateOfBirth > today || dateOfBirth < today.AddYears(-120))
        {
            yield return new("dateOfBirth", "Enter a valid date of birth.");
        }
        else if (AgeOn(dateOfBirth, today) < ProfileValues.MinimumAge)
        {
            yield return new("dateOfBirth", $"SmartNutrition is for adults aged {ProfileValues.MinimumAge} and over.");
        }

        if (!ProfileValues.IsOneOf(ProfileValues.Genders, request.Gender))
        {
            yield return new("gender", "Choose your gender.");
        }

        if (request.HeightCm is not { } height
            || height < ProfileValues.MinHeightCm
            || height > ProfileValues.MaxHeightCm)
        {
            yield return new("heightCm", $"Enter a height between {ProfileValues.MinHeightCm:0} and {ProfileValues.MaxHeightCm:0} cm.");
        }

        if (request.WeightKg is not { } weight
            || weight < ProfileValues.MinWeightKg
            || weight > ProfileValues.MaxWeightKg)
        {
            yield return new("weightKg", $"Enter a weight between {ProfileValues.MinWeightKg:0} and {ProfileValues.MaxWeightKg:0} kg.");
        }

        if (!ProfileValues.IsOneOf(ProfileValues.ActivityLevels, request.ActivityLevel))
        {
            yield return new("activityLevel", "Choose your activity level.");
        }

        if (request.WorkoutType is not null && !ProfileValues.IsOneOf(ProfileValues.WorkoutTypes, request.WorkoutType))
        {
            yield return new("workoutType", "Choose a workout type from the list.");
        }

        if (!ProfileValues.IsOneOf(ProfileValues.Goals, request.Goal))
        {
            yield return new("goal", "Choose your goal.");
        }

        if (request.DailyBudget is { } budget)
        {
            if (budget <= 0 || budget > ProfileValues.MaxDailyBudget)
            {
                yield return new("dailyBudget", "Enter a daily budget greater than zero.");
            }

            if (!ProfileValues.IsOneOf(ProfileValues.Currencies, request.BudgetCurrency))
            {
                yield return new("budgetCurrency", "Choose the budget currency.");
            }
        }
        else if (request.BudgetCurrency is not null)
        {
            yield return new("dailyBudget", "Enter a daily budget or clear the currency.");
        }

        if (request.PreferredMealsPerDay is { } meals
            && (meals < ProfileValues.MinMealsPerDay || meals > ProfileValues.MaxMealsPerDay))
        {
            yield return new("preferredMealsPerDay", $"Choose between {ProfileValues.MinMealsPerDay} and {ProfileValues.MaxMealsPerDay} meals a day.");
        }

        if (request.PlanningPreferences?.Trim().Length > ProfileValues.MaxPlanningPreferencesLength)
        {
            yield return new("planningPreferences", $"Planning notes must be {ProfileValues.MaxPlanningPreferencesLength} characters or fewer.");
        }

        if (request.TimeZone is not null && !IsKnownTimeZone(request.TimeZone))
        {
            yield return new("timeZone", "Choose a valid time zone.");
        }

        foreach (var (field, ids) in new[]
        {
            ("allergenIds", request.AllergenIds),
            ("dietaryPreferenceIds", request.DietaryPreferenceIds),
            ("cuisineIds", request.CuisineIds)
        })
        {
            if (ids is not null && (ids.Count > ProfileValues.MaxLookupSelections || ids.Contains(Guid.Empty)))
            {
                yield return new(field, "The selection is not valid.");
            }
        }

        foreach (var error in ValidateTexts(
            "foodDislikes",
            request.FoodDislikes,
            1,
            ProfileValues.MaxFoodDislikeLength,
            ProfileValues.MaxFoodDislikes,
            "food dislikes"))
        {
            yield return error;
        }

        foreach (var error in ValidateTexts(
            "medicalConditions",
            request.MedicalConditions,
            2,
            ProfileValues.MaxConditionNameLength,
            ProfileValues.MaxMedicalConditions,
            "medical conditions"))
        {
            yield return error;
        }
    }

    // Trims entries, drops blanks, and removes case-insensitive duplicates, keeping the first spelling.
    public static IReadOnlyList<string> NormalizeTexts(IEnumerable<string>? values) =>
        (values ?? [])
            .Select(value => value?.Trim() ?? string.Empty)
            .Where(value => value.Length > 0)
            .DistinctBy(value => value.ToUpperInvariant())
            .ToList();

    public static int AgeOn(DateOnly dateOfBirth, DateOnly today)
    {
        var age = today.Year - dateOfBirth.Year;
        return dateOfBirth > today.AddYears(-age) ? age - 1 : age;
    }

    public static bool IsKnownTimeZone(string timeZone) =>
        timeZone.Length is > 0 and <= 64
        && TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _);

    private static IEnumerable<ProfileError> ValidateTexts(
        string field,
        IReadOnlyList<string>? values,
        int minLength,
        int maxLength,
        int maxCount,
        string description)
    {
        var normalized = NormalizeTexts(values);
        if (normalized.Count > maxCount)
        {
            yield return new(field, $"Add at most {maxCount} {description}.");
        }

        if (normalized.Any(value => value.Length < minLength || value.Length > maxLength))
        {
            yield return new(field, $"Each entry must be between {minLength} and {maxLength} characters.");
        }
    }
}
