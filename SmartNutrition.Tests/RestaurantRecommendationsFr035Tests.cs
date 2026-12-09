using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Restaurants;
using Xunit;
using TestDb = SmartNutrition.Tests.RestaurantRecommendationServiceTests.TestDb;

namespace SmartNutrition.Tests;

// FR-035: three suitable dishes per ordered meal, ranked by calorie and macro fit and
// cuisine preference; recorded allergens (including AI estimates) and over-budget dishes excluded.
public class RestaurantRecommendationsFr035Tests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-18T10:00:00Z");
    private static readonly Guid Kitchen = Guid.Parse("f3500000-0000-4000-8000-000000000001");
    private static readonly Guid Grill = Guid.Parse("f3500000-0000-4000-8000-000000000002");

    [Fact]
    public async Task Allergens_from_AI_estimates_and_ingredients_are_excluded()
    {
        var database = await TestDb.CreateAsync(allergen: "Milk");
        var slot = await OrderedSlotAsync(database);
        var source = Catalog(
            Restaurant(Kitchen, "Sample Kitchen", null,
                Dish("Cheese Plate", 500m, estimates: [Estimate("dairy", "Milk")]),
                Dish("Halloumi Wrap", 500m, ingredientAllergen: Estimate("halloumi cheese", "Milk")),
                Dish("Grilled Fish", 500m),
                Dish("Lentil Soup", 450m),
                Dish("Chicken Plate", 550m)));

        var result = await database.CreateService(Now, source).RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal(2, result.Value!.ExcludedAllergenDishCount);
        Assert.Equal(3, result.Value.Dishes.Count);
        Assert.DoesNotContain(result.Value.Dishes, dish => dish.DishName is "Cheese Plate" or "Halloumi Wrap");
    }

    [Fact]
    public async Task Dishes_above_the_daily_budget_are_excluded_for_free_users_without_currency_conversion()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 20m, "USD");
        var slot = await OrderedSlotAsync(database);
        var source = Catalog(
            Restaurant(Kitchen, "Sample Kitchen", null,
                Dish("Steak", 500m, price: 45m, currency: "USD"),
                Dish("Chicken Plate", 500m, price: 12m, currency: "USD"),
                Dish("Mezze", 500m, price: 900000m, currency: "LBP"),
                Dish("Soup", 500m)));

        var result = await database.CreateService(Now, source).RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);

        var value = result.Value!;
        Assert.Equal(1, value.ExcludedBudgetDishCount);
        Assert.DoesNotContain(value.Dishes, dish => dish.DishName == "Steak");
        Assert.Contains(value.Dishes, dish => dish.DishName == "Mezze");
        Assert.All(value.Dishes, dish => Assert.Null(dish.BudgetCompatible));
        Assert.Contains(
            value.Dishes.Single(dish => dish.DishName == "Mezze").MissingDataNotes,
            note => note.Contains("currency", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(value.Notes, note => note.Contains("not converted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Premium_marks_compared_prices_as_within_budget()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await SetBudgetAsync(database, 20m, "USD");
        var slot = await OrderedSlotAsync(database);
        var source = Catalog(Restaurant(Kitchen, "Sample Kitchen", null, Dish("Chicken Plate", 500m, price: 12m, currency: "USD")));

        var result = await database.CreateService(Now, source).RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);

        Assert.Equal("Advanced", result.Value!.Mode);
        Assert.True(Assert.Single(result.Value.Dishes).BudgetCompatible);
    }

    [Fact]
    public async Task Protein_close_to_the_meal_target_ranks_higher_at_equal_calories()
    {
        var database = await TestDb.CreateAsync();
        var slot = await OrderedSlotAsync(database);
        var probe = await database.CreateService(Now, Catalog(Restaurant(Kitchen, "Probe", null, Dish("Probe", 500m))))
            .RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);
        var calories = probe.Value!.MealCalorieTarget!.Value;
        var protein = probe.Value.MealProteinTargetG!.Value;

        var source = Catalog(
            Restaurant(Kitchen, "Sample Kitchen", null,
                Dish("Low Protein Pasta", calories, protein: protein * 0.2m),
                Dish("High Protein Bowl", calories, protein: protein)));
        var result = await database.CreateService(Now, source).RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);

        Assert.Equal("High Protein Bowl", result.Value!.Dishes[0].DishName);
        Assert.Contains(result.Value.Dishes[0].Reasons, reason => reason.Contains("Protein", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Preferred_cuisine_ranks_higher_at_equal_nutrition()
    {
        var database = await TestDb.CreateAsync();
        await using (var db = database.CreateContext())
        {
            var lebanese = await db.Cuisines.SingleAsync(item => item.Name == "Lebanese");
            db.UserCuisines.Add(new UserCuisine { UserID = database.UserId, CuisineID = lebanese.CuisineID });
            await db.SaveChangesAsync();
        }

        var slot = await OrderedSlotAsync(database);
        var source = Catalog(
            Restaurant(Kitchen, "Pizza Place", "pizza;italian", Dish("A Plate", 500m)),
            Restaurant(Grill, "Mezze House", "arab;lebanese;mediterranean", Dish("B Plate", 500m)));

        var result = await database.CreateService(Now, source).RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);

        Assert.Equal("B Plate", result.Value!.Dishes[0].DishName);
        Assert.Contains(result.Value.Dishes[0].Reasons, reason => reason.Contains("Lebanese", StringComparison.Ordinal));
        Assert.Equal(["Lebanese"], result.Value.CuisinePreferences);
    }

    [Fact]
    public async Task Fewer_than_three_suitable_dishes_are_shown_with_a_note()
    {
        var database = await TestDb.CreateAsync();
        var slot = await OrderedSlotAsync(database);
        var source = Catalog(Restaurant(Kitchen, "Sample Kitchen", null, Dish("Only Plate", 500m), Dish("Second Plate", 600m)));

        var result = await database.CreateService(Now, source).RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);

        Assert.Equal(2, result.Value!.Dishes.Count);
        Assert.Contains(result.Value.Notes, note => note.Contains("Only 2 dishes", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("lebanese;mediterranean", "Lebanese", "Lebanese")]
    [InlineData("arab;barbecue;kebab", "Middle Eastern", "Middle Eastern")]
    [InlineData("pizza;italian;burger", "Italian", "Italian")]
    [InlineData("pizza;italian;burger", "American", "American")]
    [InlineData("French; Coffee_Shop", "French", "French")]
    [InlineData("coffee_shop", "Italian", null)]
    [InlineData(null, "Lebanese", null)]
    [InlineData("korean", "Korean", "Korean")]
    public void Cuisine_tags_match_user_cuisine_names(string? tags, string preference, string? expected)
    {
        Assert.Equal(expected, RestaurantMealScorer.MatchCuisine(tags, [preference]));
    }

    [Fact]
    public void Closeness_is_one_at_target_and_zero_at_double()
    {
        Assert.Equal(1m, RestaurantMealScorer.Closeness(500m, 500m));
        Assert.Equal(0.5m, RestaurantMealScorer.Closeness(750m, 500m));
        Assert.Equal(0m, RestaurantMealScorer.Closeness(1000m, 500m));
        Assert.Equal(0m, RestaurantMealScorer.Closeness(1500m, 500m));
        Assert.Equal(0m, RestaurantMealScorer.Closeness(10m, 0m));
    }

    [Fact]
    public async Task A_main_meal_is_never_offered_desserts_drinks_or_sauces_even_when_their_calories_fit()
    {
        var database = await TestDb.CreateAsync();
        var slot = await OrderedSlotAsync(database);
        var probe = await database.CreateService(Now, Catalog(Restaurant(Kitchen, "Probe", null, Dish("Probe", 500m))))
            .RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);
        var target = probe.Value!.MealCalorieTarget!.Value;
        var source = Catalog(
            Restaurant(Kitchen, "Sample Kitchen", null,
                Dish("Rice Pudding", target),
                Dish("Chocolate Cake", target),
                Dish("Almaza", target),
                Dish("Garlic paste", target),
                Dish("Chich Taouk", target * 1.4m),
                Dish("Kafta", target * 1.5m),
                Dish("Salad Large", target * 0.6m)));

        var result = await database.CreateService(Now, source).RecommendForSlotAsync(database.UserId, slot, CancellationToken.None);

        var names = result.Value!.Dishes.Select(dish => dish.DishName).ToList();
        Assert.Equal(3, names.Count);
        Assert.DoesNotContain(names, name => name is "Rice Pudding" or "Chocolate Cake" or "Almaza" or "Garlic paste");
    }

    private static async Task<Guid> OrderedSlotAsync(TestDb database)
    {
        var clock = new FixedTimeProvider(Now);
        var plans = new MealPlanService(
            database,
            new NutritionAssessmentService(database, clock, new NutritionCalculator()),
            clock,
            PassthroughPlanAccessLoader.Instance);
        if ((await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Outcome != MealPlanOutcome.Success)
        {
            Assert.Equal(MealPlanOutcome.Success, (await plans.GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        }

        var plan = (await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        // Lunch: the sample dishes are midday plates, not breakfast dishes.
        var slotId = plan.Days.OrderBy(day => day.Date).First().Slots.First(item => item.SlotType == "Lunch").SlotId;
        Assert.Equal(
            MealPlanOutcome.Success,
            (await plans.SetPreparationModeAsync(database.UserId, slotId, "Restaurant", CancellationToken.None)).Outcome);
        return slotId;
    }

    private static async Task SetBudgetAsync(TestDb database, decimal amount, string currency)
    {
        await using var db = database.CreateContext();
        var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
        profile.DailyBudget = amount;
        profile.BudgetCurrency = currency;
        await db.SaveChangesAsync();
    }

    private static StaticCatalogSource Catalog(params RestaurantCatalogRestaurantDocument[] restaurants) =>
        new(new RestaurantCatalogSnapshotDocument
        {
            SchemaVersion = 1,
            Provider = "test",
            License = "ODbL-1.0",
            Attribution = "test",
            Restaurants = restaurants.ToList(),
        });

    private static RestaurantCatalogRestaurantDocument Restaurant(
        Guid id,
        string name,
        string? cuisine,
        params RestaurantCatalogDishDocument[] dishes) =>
        new()
        {
            RestaurantId = id,
            Name = name,
            Location = "Beirut, Lebanon",
            ExternalReference = $"test:{id:N}",
            Cuisine = cuisine,
            Dishes = dishes.ToList(),
        };

    private static RestaurantCatalogDishDocument Dish(
        string name,
        decimal calories,
        decimal? protein = null,
        decimal? price = null,
        string? currency = null,
        List<RestaurantCatalogAllergenDocument>? estimates = null,
        RestaurantCatalogAllergenDocument? ingredientAllergen = null) =>
        new()
        {
            DishId = Guid.NewGuid(),
            Name = name,
            EstimatedCalories = calories,
            ProteinG = protein,
            Price = price,
            Currency = currency,
            AllergenEstimates = estimates ?? [],
            Ingredients = ingredientAllergen is null
                ? []
                : [new RestaurantCatalogIngredientDocument { Name = "ingredient", Allergens = [ingredientAllergen] }],
        };

    private static RestaurantCatalogAllergenDocument Estimate(string name, string mapped) =>
        new() { Name = name, MappedCatalogAllergenName = mapped, Confidence = "low", Provenance = "AiEstimated" };

    private sealed class StaticCatalogSource(RestaurantCatalogSnapshotDocument snapshot) : IRestaurantCatalogSource
    {
        public string ProviderName => snapshot.Provider;

        public Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult<RestaurantCatalogSnapshotDocument?>(snapshot);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
