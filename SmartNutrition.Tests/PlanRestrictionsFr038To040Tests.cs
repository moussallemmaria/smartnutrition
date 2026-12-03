using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using Xunit;
using TestDb = SmartNutrition.Tests.RestaurantRecommendationServiceTests.TestDb;

namespace SmartNutrition.Tests;

// FR-037 allergies, FR-038 preferences/dislikes, FR-039 medical consideration on an existing plan.
public class PlanRestrictionsFr038To040Tests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-18T10:00:00Z");

    [Fact]
    public async Task New_allergy_replaces_unsafe_options_and_clears_an_unsafe_choice_without_a_meal_change()
    {
        var database = await TestDb.CreateAsync();
        var plans = CreatePlans(database, Now);
        await GenerateAsync(database, plans);
        var (slotId, mealId, allergenId) = await TodayOptionWithAllergenAsync(database);
        Assert.Equal(MealPlanOutcome.Success, (await plans.SelectAsync(database.UserId, slotId, mealId, CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            db.UserAllergies.Add(new UserAllergy { UserID = database.UserId, AllergenID = allergenId });
            await db.SaveChangesAsync();
        }

        var update = await plans.ApplyProfileRestrictionsAsync(database.UserId, CancellationToken.None);

        Assert.True(update.OptionsReplaced >= 1);
        Assert.Equal(1, update.SelectionsCleared);
        await using var check = database.CreateContext();
        var unsafeMeals = await (
            from ingredient in check.MealIngredients
            join link in check.FoodAllergens on ingredient.FoodID equals link.FoodID
            where link.AllergenID == allergenId
            select ingredient.MealID).Distinct().ToListAsync();
        var plan = (await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        var offered = plan.Days.SelectMany(day => day.Slots).SelectMany(slot => slot.Options).Select(option => option.MealId);
        Assert.DoesNotContain(offered, unsafeMeals.Contains);
        Assert.Null((await check.MealSlots.SingleAsync(item => item.SlotID == slotId)).SelectedMealID);
        Assert.Equal(0, await check.MealChanges.CountAsync());
        Assert.All(plan.Days.SelectMany(day => day.Slots), slot => Assert.True(slot.Options.Count <= MealPlanRules.OptionsPerSlot));
    }

    [Fact]
    public async Task New_dietary_preference_leaves_only_matching_meals()
    {
        var database = await TestDb.CreateAsync();
        var plans = CreatePlans(database, Now);
        await GenerateAsync(database, plans);
        Guid vegetarianId;
        await using (var db = database.CreateContext())
        {
            vegetarianId = (await db.DietaryPreferences.SingleAsync(item => item.Name == "Vegetarian")).DietaryPreferenceID;
            db.UserDietaryPreferences.Add(new UserDietaryPreference { UserID = database.UserId, DietaryPreferenceID = vegetarianId });
            await db.SaveChangesAsync();
        }

        await plans.ApplyProfileRestrictionsAsync(database.UserId, CancellationToken.None);

        await using var check = database.CreateContext();
        var vegetarianMeals = (await check.MealDietaryPreferences
            .Where(link => link.DietaryPreferenceID == vegetarianId)
            .Select(link => link.MealID)
            .ToListAsync()).ToHashSet();
        var plan = (await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        Assert.All(
            plan.Days.SelectMany(day => day.Slots).SelectMany(slot => slot.Options),
            option => Assert.Contains(option.MealId, vegetarianMeals));
    }

    [Fact]
    public async Task New_dislike_removes_options_that_contain_it()
    {
        var database = await TestDb.CreateAsync();
        var plans = CreatePlans(database, Now);
        await GenerateAsync(database, plans);
        var plan = (await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        var disliked = plan.Days[0].Slots[0].Options[0].Name;
        await using (var db = database.CreateContext())
        {
            db.UserFoodDislikes.Add(new UserFoodDislike { DislikeID = Guid.NewGuid(), UserID = database.UserId, CustomName = disliked });
            await db.SaveChangesAsync();
        }

        var update = await plans.ApplyProfileRestrictionsAsync(database.UserId, CancellationToken.None);

        Assert.True(update.OptionsReplaced >= 1);
        var after = (await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        Assert.DoesNotContain(after.Days.SelectMany(day => day.Slots).SelectMany(slot => slot.Options), option => option.Name == disliked);
    }

    [Fact]
    public async Task Past_days_and_restaurant_meals_are_left_alone()
    {
        var database = await TestDb.CreateAsync();
        var plans = CreatePlans(database, Now);
        await GenerateAsync(database, plans);
        var plan = (await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        var firstDay = plan.Days.OrderBy(day => day.Date).First();
        var firstDayOptions = await OptionsForDayAsync(database, firstDay.PlanDayId);
        var restaurantSlot = plan.Days.OrderBy(day => day.Date).Skip(1).First().Slots[0].SlotId;
        await plans.SetPreparationModeAsync(database.UserId, restaurantSlot, "Restaurant", CancellationToken.None);

        await using (var db = database.CreateContext())
        {
            foreach (var allergen in await db.Allergens.ToListAsync())
            {
                db.UserAllergies.Add(new UserAllergy { UserID = database.UserId, AllergenID = allergen.AllergenID });
            }

            await db.SaveChangesAsync();
        }

        // The next day: the first plan day is now in the past.
        await CreatePlans(database, Now.AddDays(1)).ApplyProfileRestrictionsAsync(database.UserId, CancellationToken.None);

        Assert.Equal(firstDayOptions, await OptionsForDayAsync(database, firstDay.PlanDayId));
        await using var check = database.CreateContext();
        Assert.Equal("Restaurant", (await check.MealSlots.SingleAsync(item => item.SlotID == restaurantSlot)).PreparationMode);
        Assert.Equal(0, await check.MealChanges.CountAsync());
    }

    [Fact]
    public async Task Without_a_current_plan_nothing_changes()
    {
        var database = await TestDb.CreateAsync();
        var update = await CreatePlans(database, Now).ApplyProfileRestrictionsAsync(database.UserId, CancellationToken.None);
        Assert.False(update.Changed);
    }

    [Fact]
    public async Task Pending_medical_condition_blocks_new_automatic_options_and_is_flagged_on_the_plan()
    {
        var database = await TestDb.CreateAsync();
        var plans = CreatePlans(database, Now);
        await GenerateAsync(database, plans);
        var plan = (await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        Assert.False(plan.RequiresDietitianConsultation);
        var slot = plan.Days.OrderBy(day => day.Date).First().Slots[0];

        await using (var db = database.CreateContext())
        {
            db.MedicalConditions.Add(new MedicalCondition
            {
                ConditionID = Guid.NewGuid(),
                UserID = database.UserId,
                ConditionName = "Hypertension",
                ReviewStatus = "Pending",
                AutomaticPlanningAllowed = false,
                RecordedAt = Now.UtcDateTime
            });
            await db.SaveChangesAsync();
        }

        var replace = await plans.ReplaceOptionsAsync(database.UserId, slot.SlotId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, replace.Outcome);
        Assert.Contains("dietitian", replace.Message, StringComparison.OrdinalIgnoreCase);

        // Choosing among the options already shown stays possible.
        Assert.Equal(
            MealPlanOutcome.Success,
            (await plans.SelectAsync(database.UserId, slot.SlotId, slot.Options[0].MealId, CancellationToken.None)).Outcome);
        Assert.True((await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!.RequiresDietitianConsultation);

        await using var check = database.CreateContext();
        Assert.Equal(0, await check.MealChanges.CountAsync());
    }

    [Fact]
    public async Task Cleared_medical_condition_allows_new_options_again()
    {
        var database = await TestDb.CreateAsync();
        var plans = CreatePlans(database, Now);
        await GenerateAsync(database, plans);
        var slot = (await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!.Days.OrderBy(day => day.Date).First().Slots[0];
        await using (var db = database.CreateContext())
        {
            db.MedicalConditions.Add(new MedicalCondition
            {
                ConditionID = Guid.NewGuid(),
                UserID = database.UserId,
                ConditionName = "Hypertension",
                ReviewStatus = "Reviewed",
                AutomaticPlanningAllowed = true,
                RecordedAt = Now.UtcDateTime
            });
            await db.SaveChangesAsync();
        }

        var replace = await plans.ReplaceOptionsAsync(database.UserId, slot.SlotId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, replace.Outcome);
    }

    private static MealPlanService CreatePlans(TestDb database, DateTimeOffset now)
    {
        var clock = new FixedTimeProvider(now);
        return new MealPlanService(
            database,
            new NutritionAssessmentService(database, clock, new NutritionCalculator()),
            clock,
            PassthroughPlanAccessLoader.Instance);
    }

    private static async Task GenerateAsync(TestDb database, MealPlanService plans) =>
        Assert.Equal(MealPlanOutcome.Success, (await plans.GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

    private static async Task<(Guid SlotId, Guid MealId, Guid AllergenId)> TodayOptionWithAllergenAsync(TestDb database)
    {
        await using var db = database.CreateContext();
        var candidates = await (
            from slot in db.MealSlots
            join day in db.PlanDays on slot.PlanDayID equals day.PlanDayID
            join option in db.MealOptions on slot.SlotID equals option.SlotID
            join ingredient in db.MealIngredients on option.MealID equals ingredient.MealID
            join link in db.FoodAllergens on ingredient.FoodID equals link.FoodID
            where day.PlanDate == DateOnly.FromDateTime(Now.UtcDateTime)
            select new { slot.SlotID, option.MealID, link.AllergenID }).ToListAsync();
        Assert.NotEmpty(candidates);
        var first = candidates.OrderBy(item => item.SlotID).ThenBy(item => item.MealID).First();
        return (first.SlotID, first.MealID, first.AllergenID);
    }

    private static async Task<List<Guid>> OptionsForDayAsync(TestDb database, Guid planDayId)
    {
        await using var db = database.CreateContext();
        return await (
            from option in db.MealOptions
            join slot in db.MealSlots on option.SlotID equals slot.SlotID
            where slot.PlanDayID == planDayId
            orderby option.SlotID, option.OptionRank
            select option.MealID).ToListAsync();
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
