using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Restaurants;
using Xunit;
using TestDb = SmartNutrition.Tests.RestaurantRecommendationServiceTests.TestDb;

namespace SmartNutrition.Tests;

// FR-034 Restaurant Mode: switching one meal between cooking and ordering, and
// suitable restaurant dishes for a meal that is set to ordering.
public class RestaurantModeTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-18T10:00:00Z");

    [Fact]
    public async Task Switching_to_restaurant_clears_the_home_choice_keeps_options_and_is_not_a_meal_change()
    {
        var database = await TestDb.CreateAsync();
        var plans = CreatePlans(database, Now);
        var slot = await FirstSlotWithChoiceAsync(database, plans);
        var optionsBefore = await OptionIdsAsync(database, slot);

        var toRestaurant = await plans.SetPreparationModeAsync(database.UserId, slot, "restaurant", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, toRestaurant.Outcome);
        Assert.Equal("Restaurant", toRestaurant.Value!.Slot.PreparationMode);
        Assert.Null(toRestaurant.Value.Slot.SelectedMealId);
        Assert.Equal(optionsBefore, toRestaurant.Value.Slot.Options.Select(option => option.MealId).ToList());
        Assert.True(toRestaurant.Value.SwapStatus.FreeSwapAvailable);

        var toHome = await plans.SetPreparationModeAsync(database.UserId, slot, "Home", CancellationToken.None);
        Assert.Equal("Home", toHome.Value!.Slot.PreparationMode);
        Assert.Equal(optionsBefore, toHome.Value.Slot.Options.Select(option => option.MealId).ToList());

        await using var db = database.CreateContext();
        Assert.Equal(0, await db.MealChanges.CountAsync());
        var stored = await db.MealSlots.SingleAsync(item => item.SlotID == slot);
        Assert.Equal("Home", stored.PreparationMode);
        Assert.Null(stored.SelectedDishID);

        var plan = await plans.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.All(plan.Value!.Days.SelectMany(day => day.Slots), item => Assert.Equal("Home", item.PreparationMode));
    }

    [Fact]
    public async Task Restaurant_meals_refuse_home_choices_and_new_home_options()
    {
        var database = await TestDb.CreateAsync();
        var plans = CreatePlans(database, Now);
        var slot = await FirstSlotWithChoiceAsync(database, plans);
        var option = (await OptionIdsAsync(database, slot))[0];
        await plans.SetPreparationModeAsync(database.UserId, slot, "Restaurant", CancellationToken.None);

        var select = await plans.SelectAsync(database.UserId, slot, option, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, select.Outcome);

        var replace = await plans.ReplaceOptionsAsync(database.UserId, slot, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, replace.Outcome);

        await using var db = database.CreateContext();
        Assert.Equal(0, await db.MealChanges.CountAsync());
        Assert.Null((await db.MealSlots.SingleAsync(item => item.SlotID == slot)).SelectedMealID);
    }

    [Fact]
    public async Task Invalid_mode_past_days_and_other_users_are_refused()
    {
        var database = await TestDb.CreateAsync();
        var plans = CreatePlans(database, Now);
        var slot = await FirstSlotWithChoiceAsync(database, plans);

        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await plans.SetPreparationModeAsync(database.UserId, slot, "Delivery", CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await plans.SetPreparationModeAsync(database.UserId, slot, null, CancellationToken.None)).Outcome);

        var later = CreatePlans(database, Now.AddDays(1));
        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await later.SetPreparationModeAsync(database.UserId, slot, "Restaurant", CancellationToken.None)).Outcome);

        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await plans.SetPreparationModeAsync(database.UserId, Guid.NewGuid(), "Restaurant", CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Restaurant_meal_gets_three_dishes_closest_to_its_calories_without_allergens()
    {
        var database = await TestDb.CreateAsync(allergen: "Milk");
        var plans = CreatePlans(database, Now);
        var slot = await FirstSlotWithChoiceAsync(database, plans);
        await SeedDishesAsync(database, [250m, 480m, 520m, 900m, 1400m], milkDishCalories: 500m);
        var restaurants = database.CreateService(Now);

        var home = await restaurants.RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, home.Outcome);

        await plans.SetPreparationModeAsync(database.UserId, slot, "Restaurant", CancellationToken.None);
        var result = await restaurants.RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var value = result.Value!;
        Assert.Equal(RestaurantRecommendationService.DishesPerMeal, value.Dishes.Count);
        Assert.Equal(1, value.ExcludedAllergenDishCount);
        Assert.DoesNotContain(value.Dishes, dish => dish.DishName.Contains("Cheese", StringComparison.Ordinal));
        Assert.NotNull(value.MealCalorieTarget);
        Assert.Equal("Limited", value.Mode);
        Assert.All(value.Dishes, dish => Assert.Null(dish.BudgetCompatible));

        var target = value.MealCalorieTarget!.Value;
        var expected = new[] { 250m, 480m, 520m, 900m, 1400m }
            .OrderBy(calories => Math.Abs(calories - target))
            .Take(3)
            .ToHashSet();
        Assert.Equal(expected, value.Dishes.Select(dish => dish.EstimatedCalories!.Value).ToHashSet());
    }

    [Fact]
    public async Task Vegetarian_preference_excludes_dishes_without_a_proven_dietary_type()
    {
        var database = await TestDb.CreateAsync();
        await using (var db = database.CreateContext())
        {
            var vegetarian = await db.DietaryPreferences.SingleAsync(item => item.Name == "Vegetarian");
            db.UserDietaryPreferences.Add(new UserDietaryPreference
            {
                UserID = database.UserId,
                DietaryPreferenceID = vegetarian.DietaryPreferenceID
            });
            await db.SaveChangesAsync();
        }

        var plans = CreatePlans(database, Now);
        var slot = await FirstSlotWithChoiceAsync(database, plans);
        await plans.SetPreparationModeAsync(database.UserId, slot, "Restaurant", CancellationToken.None);
        await SeedDishesAsync(database, [500m, 600m], milkDishCalories: null);

        var result = await database.CreateService(Now).RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);
        Assert.Empty(result.Value!.Dishes);
        Assert.Equal(2, result.Value.ExcludedDietDishCount);
        Assert.Contains(result.Value.Notes, note => note.Contains("Vegetarian", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Another_users_slot_is_not_found_for_dishes()
    {
        var owner = await TestDb.CreateAsync();
        var slot = await FirstSlotWithChoiceAsync(owner, CreatePlans(owner, Now));
        var other = await TestDb.CreateAsync();

        var result = await other.CreateService(Now).RecommendForSlotAsync(other.UserId, slot, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, result.Outcome);
    }

    [Theory]
    [InlineData("Vegan", new[] { "Vegan" }, true)]
    [InlineData("Vegetarian", new[] { "Vegan" }, false)]
    [InlineData("Vegan", new[] { "Vegetarian" }, true)]
    [InlineData("Vegetarian", new[] { "Vegetarian" }, true)]
    [InlineData("Pescetarian", new[] { "Pescatarian" }, true)]
    [InlineData("Pescetarian", new[] { "Vegetarian" }, false)]
    [InlineData("Other", new[] { "Vegetarian" }, false)]
    [InlineData(null, new[] { "Vegan" }, false)]
    [InlineData("Other", new string[0], true)]
    [InlineData(null, new[] { "Halal" }, true)]
    [InlineData("Vegetarian", new[] { "Vegetarian", "Vegan" }, false)]
    public void Diet_filter_applies_only_provable_preferences(string? dishType, string[] preferences, bool allowed)
    {
        var filterable = RestaurantDietFilter.FilterablePreferences(preferences);
        Assert.Equal(allowed, RestaurantDietFilter.Allows(dishType, filterable));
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

    // Generates a plan on first use, then confirms the top option of today's first meal.
    private static async Task<Guid> FirstSlotWithChoiceAsync(TestDb database, MealPlanService plans)
    {
        if ((await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Outcome != MealPlanOutcome.Success)
        {
            Assert.Equal(MealPlanOutcome.Success, (await plans.GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        }

        var plan = (await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        // Lunch: the sample dishes are midday plates, not breakfast dishes.
        var slot = plan.Days.OrderBy(day => day.Date).First().Slots.First(item => item.SlotType == "Lunch");
        var select = await plans.SelectAsync(database.UserId, slot.SlotId, slot.Options[0].MealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, select.Outcome);
        return slot.SlotId;
    }

    private static async Task<List<Guid>> OptionIdsAsync(TestDb database, Guid slotId)
    {
        await using var db = database.CreateContext();
        return await db.MealOptions.Where(option => option.SlotID == slotId)
            .OrderBy(option => option.OptionRank)
            .Select(option => option.MealID)
            .ToListAsync();
    }

    private static async Task SeedDishesAsync(TestDb database, decimal[] calories, decimal? milkDishCalories)
    {
        await using var db = database.CreateContext();
        var restaurantId = Guid.NewGuid();
        db.Restaurants.Add(new Restaurant { RestaurantID = restaurantId, Name = "Corner Grill", Location = "Beirut" });
        foreach (var value in calories)
        {
            db.RestaurantDishes.Add(new RestaurantDish
            {
                DishID = Guid.NewGuid(),
                RestaurantID = restaurantId,
                Name = $"Plate {value:0}",
                EstimatedCalories = value,
                LastUpdatedAt = Now.UtcDateTime
            });
        }

        if (milkDishCalories is decimal milkCalories)
        {
            var dishId = Guid.NewGuid();
            db.RestaurantDishes.Add(new RestaurantDish
            {
                DishID = dishId,
                RestaurantID = restaurantId,
                Name = "Cheese Pasta",
                EstimatedCalories = milkCalories,
                LastUpdatedAt = Now.UtcDateTime
            });
            var milk = await db.Allergens.SingleAsync(item => item.Name == "Milk");
            db.DishAllergens.Add(new DishAllergen { DishID = dishId, AllergenID = milk.AllergenID });
        }

        await db.SaveChangesAsync();
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
