using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Profile;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Profiles;
using Xunit;

namespace SmartNutrition.Tests;

// Saving a profile change to meals per day, budget or cuisines expires the active plan (FR-082
// history rules) so the user can generate a new one. Allergies, preferences and dislikes are applied
// in place (FR-037 / FR-038); goal-driven target changes expire on recalculation (FR-082).
public partial class MealPlanServiceTests
{
    private static readonly DateTimeOffset ProfileEditedAt = ClockNow.AddMinutes(5);

    private static ProfileService ProfilesAt(TestDatabase database, DateTimeOffset at) => new(database, new FixedTimeProvider(at));

    // The seeded profile's values (GoalRequest("LoseWeight")) with only the named fields changed.
    private static ProfileRequest Edit(
        short meals = 3,
        decimal? budget = null,
        string? currency = null,
        IReadOnlyList<Guid>? cuisines = null,
        IReadOnlyList<Guid>? allergens = null,
        IReadOnlyList<Guid>? preferences = null,
        string name = "Plan Tester")
    {
        var baseline = GoalRequest("LoseWeight");
        return new ProfileRequest
        {
            FullName = name,
            DateOfBirth = baseline.DateOfBirth,
            Gender = baseline.Gender,
            HeightCm = baseline.HeightCm,
            WeightKg = baseline.WeightKg,
            ActivityLevel = baseline.ActivityLevel,
            WorkoutType = baseline.WorkoutType,
            Goal = baseline.Goal,
            PreferredMealsPerDay = meals,
            DailyBudget = budget,
            BudgetCurrency = currency,
            TimeZone = baseline.TimeZone,
            AllergenIds = allergens ?? [],
            DietaryPreferenceIds = preferences ?? [],
            CuisineIds = cuisines ?? [],
            FoodDislikes = [],
            MedicalConditions = [],
        };
    }

    private static async Task<(TestDatabase Database, Guid PlanId)> PlanForProfileEditAsync()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var plan = await database.CreateService().GenerateAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, plan.Outcome);
        return (database, plan.Value!.PlanId);
    }

    private static async Task<string> StatusOfAsync(TestDatabase database, Guid planId)
    {
        await using var db = database.CreateContext();
        return (await db.MealPlans.AsNoTracking().SingleAsync(item => item.PlanID == planId)).Status;
    }

    [Fact]
    public async Task Changing_meals_per_day_expires_the_plan_keeps_history_and_the_new_plan_uses_it()
    {
        var (database, planId) = await PlanForProfileEditAsync();
        int days, slots, options;
        await using (var db = database.CreateContext())
        {
            days = await db.PlanDays.CountAsync(day => day.PlanID == planId);
            slots = await db.MealSlots.CountAsync();
            options = await db.MealOptions.CountAsync();
        }

        var request = Edit(meals: 4);
        Assert.Equal(ProfileOutcome.Success, (await ProfilesAt(database, ProfileEditedAt).SaveAsync(database.UserId, null, request, CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            var plan = await db.MealPlans.AsNoTracking().SingleAsync(item => item.PlanID == planId);
            Assert.Equal("Expired", plan.Status);
            Assert.Equal(plan.AssessmentID, plan.ExpiredByAssessmentID);
            Assert.Equal(days, await db.PlanDays.CountAsync(day => day.PlanID == planId));
            Assert.Equal(slots, await db.MealSlots.CountAsync());
            Assert.Equal(options, await db.MealOptions.CountAsync());
        }

        var assessments = new NutritionAssessmentService(database, new FixedTimeProvider(ProfileEditedAt), new NutritionCalculator());
        var readiness = (await assessments.GetReadinessAsync(database.UserId, CancellationToken.None)).Value!;
        Assert.Equal(planId, readiness.ExpiredPlan?.PlanId);
        Assert.Equal(MealPlanExpiry.ProfileChangedReason, readiness.ExpiredPlan!.Reason);

        var replacement = await database.CreateService(ProfileEditedAt).GenerateAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, replacement.Outcome);
        Assert.All(replacement.Value!.Days, day => Assert.Single(day.Slots, slot => slot.SlotType == "Snack"));
        Assert.Null((await assessments.GetReadinessAsync(database.UserId, CancellationToken.None)).Value!.ExpiredPlan);
        Assert.Equal("Expired", await StatusOfAsync(database, planId));
    }

    [Fact]
    public async Task Changing_the_budget_or_cuisines_expires_the_plan()
    {
        var (budgetDb, budgetPlan) = await PlanForProfileEditAsync();
        var budget = Edit(budget: 15m, currency: "USD");
        await ProfilesAt(budgetDb, ProfileEditedAt).SaveAsync(budgetDb.UserId, null, budget, CancellationToken.None);
        Assert.Equal("Expired", await StatusOfAsync(budgetDb, budgetPlan));

        var (cuisineDb, cuisinePlan) = await PlanForProfileEditAsync();
        Guid cuisineId;
        await using (var db = cuisineDb.CreateContext())
        {
            cuisineId = (await db.Cuisines.OrderBy(item => item.Name).FirstAsync()).CuisineID;
        }

        await ProfilesAt(cuisineDb, ProfileEditedAt).SaveAsync(cuisineDb.UserId, null, Edit(cuisines: [cuisineId]), CancellationToken.None);
        Assert.Equal("Expired", await StatusOfAsync(cuisineDb, cuisinePlan));
    }

    [Fact]
    public async Task Name_only_and_unchanged_saves_keep_the_plan_active()
    {
        var (database, planId) = await PlanForProfileEditAsync();
        var profiles = ProfilesAt(database, ProfileEditedAt);

        Assert.Equal(ProfileOutcome.Success, (await profiles.SaveAsync(database.UserId, null, Edit(), CancellationToken.None)).Outcome);
        Assert.Equal("Active", await StatusOfAsync(database, planId));

        await profiles.SaveAsync(database.UserId, null, Edit(name: "Renamed Tester"), CancellationToken.None);
        Assert.Equal("Active", await StatusOfAsync(database, planId));
    }

    [Fact]
    public async Task Allergy_and_preference_changes_keep_the_plan_for_the_in_place_refresh()
    {
        var (database, planId) = await PlanForProfileEditAsync();
        Guid eggs, preference;
        await using (var db = database.CreateContext())
        {
            eggs = (await db.Allergens.SingleAsync(item => item.Name == "Eggs")).AllergenID;
            preference = (await db.DietaryPreferences.OrderBy(item => item.Name).FirstAsync()).DietaryPreferenceID;
        }

        var request = Edit(allergens: [eggs], preferences: [preference]);
        Assert.Equal(ProfileOutcome.Success, (await ProfilesAt(database, ProfileEditedAt).SaveAsync(database.UserId, null, request, CancellationToken.None)).Outcome);

        // FR-037 / FR-038 correct today's and upcoming meals of the same plan in place.
        Assert.Equal("Active", await StatusOfAsync(database, planId));
    }

    [Fact]
    public async Task A_failed_profile_save_never_expires_the_plan()
    {
        var (database, planId) = await PlanForProfileEditAsync();
        var invalid = Edit(meals: 4, cuisines: [Guid.NewGuid()]);

        var result = await ProfilesAt(database, ProfileEditedAt).SaveAsync(database.UserId, null, invalid, CancellationToken.None);

        Assert.NotEqual(ProfileOutcome.Success, result.Outcome);
        Assert.Equal("Active", await StatusOfAsync(database, planId));
        await using var db = database.CreateContext();
        Assert.Equal((short)3, (await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId)).PreferredMealsPerDay);
    }
}
