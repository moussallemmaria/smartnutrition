using System.ComponentModel.DataAnnotations;
using SmartNutrition.Profiles;

namespace SmartNutrition.Models.Profile;

// There is no user id here on purpose: the profile always belongs to the token subject.
public sealed class ProfileRequest : IValidatableObject
{
    public string? FullName { get; init; }
    public DateOnly? DateOfBirth { get; init; }
    public string? Gender { get; init; }
    public decimal? HeightCm { get; init; }
    public decimal? WeightKg { get; init; }
    public string? ActivityLevel { get; init; }
    public string? WorkoutType { get; init; }
    public string? Goal { get; init; }
    public decimal? DailyBudget { get; init; }
    public string? BudgetCurrency { get; init; }
    public short? PreferredMealsPerDay { get; init; }
    public string? PlanningPreferences { get; init; }
    public string? TimeZone { get; init; }
    public IReadOnlyList<Guid>? AllergenIds { get; init; }
    public IReadOnlyList<Guid>? DietaryPreferenceIds { get; init; }
    public IReadOnlyList<Guid>? CuisineIds { get; init; }
    public IReadOnlyList<string>? FoodDislikes { get; init; }
    public IReadOnlyList<string>? MedicalConditions { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        ProfileRules.Validate(this, DateOnly.FromDateTime(DateTime.UtcNow))
            .Select(error => new ValidationResult(error.Message, [error.Field]));
}

public sealed record MedicalConditionResponse(string Name, string ReviewStatus);

public sealed class ProfileResponse
{
    public required string FullName { get; init; }
    public required string Email { get; init; }
    public DateOnly? DateOfBirth { get; init; }
    public int? Age { get; init; }
    public string? Gender { get; init; }
    public decimal? HeightCm { get; init; }
    public decimal? WeightKg { get; init; }
    public string? ActivityLevel { get; init; }
    public string? WorkoutType { get; init; }
    public string? Goal { get; init; }
    public decimal? DailyBudget { get; init; }
    public string? BudgetCurrency { get; init; }
    public short? PreferredMealsPerDay { get; init; }
    public string? PlanningPreferences { get; init; }
    public required string TimeZone { get; init; }
    public required IReadOnlyList<Guid> AllergenIds { get; init; }
    public required IReadOnlyList<Guid> DietaryPreferenceIds { get; init; }
    public required IReadOnlyList<Guid> CuisineIds { get; init; }
    public required IReadOnlyList<string> FoodDislikes { get; init; }
    public required IReadOnlyList<MedicalConditionResponse> MedicalConditions { get; init; }

    // FR-040: automatic plans pause until a dietitian reviews a recorded condition.
    public bool RequiresDietitianReview { get; init; }
}

public sealed record LookupOption(Guid Id, string Name);

public sealed class ProfileOptionsResponse
{
    public required IReadOnlyList<LookupOption> Allergens { get; init; }
    public required IReadOnlyList<LookupOption> DietaryPreferences { get; init; }
    public required IReadOnlyList<LookupOption> Cuisines { get; init; }
    public IReadOnlyList<ProfileChoice> Genders { get; init; } = ProfileValues.Genders;
    public IReadOnlyList<ProfileChoice> ActivityLevels { get; init; } = ProfileValues.ActivityLevels;
    public IReadOnlyList<ProfileChoice> WorkoutTypes { get; init; } = ProfileValues.WorkoutTypes;
    public IReadOnlyList<ProfileChoice> Goals { get; init; } = ProfileValues.Goals;
    public IReadOnlyList<ProfileChoice> Currencies { get; init; } = ProfileValues.Currencies;
    public short MinMealsPerDay { get; init; } = ProfileValues.MinMealsPerDay;
    public short MaxMealsPerDay { get; init; } = ProfileValues.MaxMealsPerDay;
}
