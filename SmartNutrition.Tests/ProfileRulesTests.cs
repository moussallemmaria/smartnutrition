using SmartNutrition.Models.Profile;
using SmartNutrition.Profiles;
using Xunit;

namespace SmartNutrition.Tests;

public class ProfileRulesTests
{
    private static readonly DateOnly Today = new(2026, 10, 18);

    private static ProfileRequest Valid() => new()
    {
        FullName = "Sarah Haddad",
        DateOfBirth = new DateOnly(2000, 5, 1),
        Gender = "Female",
        HeightCm = 165m,
        WeightKg = 60m,
        ActivityLevel = "ModeratelyActive",
        Goal = "MaintainWeight"
    };

    private static string[] Fields(ProfileRequest request) =>
        ProfileRules.Validate(request, Today).Select(error => error.Field).ToArray();

    [Fact]
    public void Complete_request_is_valid()
    {
        Assert.Empty(Fields(Valid()));
    }

    [Fact]
    public void Assessment_fields_are_required()
    {
        var fields = Fields(new ProfileRequest());

        Assert.Equal(
            ["fullName", "dateOfBirth", "gender", "heightCm", "weightKg", "activityLevel", "goal"],
            fields);
    }

    [Fact]
    public void Under_eighteen_is_rejected_and_eighteenth_birthday_is_accepted()
    {
        Assert.Contains("dateOfBirth", Fields(Copy(Valid(), dateOfBirth: new DateOnly(2008, 10, 19))));
        Assert.Empty(Fields(Copy(Valid(), dateOfBirth: new DateOnly(2008, 10, 18))));
    }

    [Theory]
    [InlineData("male")]
    [InlineData("Other")]
    public void Values_outside_the_list_are_rejected(string gender)
    {
        Assert.Contains("gender", Fields(WithGender(gender)));
    }

    [Fact]
    public void Budget_requires_a_currency_and_currency_requires_a_budget()
    {
        Assert.Contains("budgetCurrency", Fields(WithBudget(10m, null)));
        Assert.Contains("dailyBudget", Fields(WithBudget(null, "USD")));
        Assert.Contains("budgetCurrency", Fields(WithBudget(10m, "EUR")));
        Assert.Empty(Fields(WithBudget(250000m, "LBP")));
    }

    [Theory]
    [InlineData((short)0)]
    [InlineData((short)7)]
    public void Meals_per_day_outside_range_are_rejected(short meals)
    {
        var request = Copy(Valid(), preferredMealsPerDay: meals);
        Assert.Contains("preferredMealsPerDay", Fields(request));
    }

    [Fact]
    public void Text_lists_are_trimmed_and_deduplicated()
    {
        var normalized = ProfileRules.NormalizeTexts(["  Olives ", "olives", "", "Liver"]);

        Assert.Equal(["Olives", "Liver"], normalized);
    }

    [Fact]
    public void Overlong_condition_is_rejected()
    {
        var request = Copy(Valid(), medicalConditions: [new string('x', 121)]);
        Assert.Contains("medicalConditions", Fields(request));
    }

    [Fact]
    public void Unknown_time_zone_is_rejected()
    {
        Assert.Contains("timeZone", Fields(Copy(Valid(), timeZone: "Mars/Olympus")));
        Assert.Empty(Fields(Copy(Valid(), timeZone: "Asia/Beirut")));
    }

    [Fact]
    public void Age_counts_completed_years()
    {
        Assert.Equal(17, ProfileRules.AgeOn(new DateOnly(2008, 10, 19), Today));
        Assert.Equal(18, ProfileRules.AgeOn(new DateOnly(2008, 10, 18), Today));
    }

    private static ProfileRequest WithGender(string gender) => Copy(Valid(), gender: gender);

    private static ProfileRequest WithBudget(decimal? budget, string? currency) =>
        Copy(Valid(), dailyBudget: budget, budgetCurrency: currency, setBudget: true);

    private static ProfileRequest Copy(
        ProfileRequest r,
        DateOnly? dateOfBirth = null,
        string? gender = null,
        decimal? dailyBudget = null,
        string? budgetCurrency = null,
        bool setBudget = false,
        short? preferredMealsPerDay = null,
        string? timeZone = null,
        IReadOnlyList<string>? medicalConditions = null) =>
        new()
        {
            FullName = r.FullName,
            DateOfBirth = dateOfBirth ?? r.DateOfBirth,
            Gender = gender ?? r.Gender,
            HeightCm = r.HeightCm,
            WeightKg = r.WeightKg,
            ActivityLevel = r.ActivityLevel,
            Goal = r.Goal,
            DailyBudget = setBudget ? dailyBudget : r.DailyBudget,
            BudgetCurrency = setBudget ? budgetCurrency : r.BudgetCurrency,
            PreferredMealsPerDay = preferredMealsPerDay ?? r.PreferredMealsPerDay,
            TimeZone = timeZone ?? r.TimeZone,
            MedicalConditions = medicalConditions ?? r.MedicalConditions
        };
}
