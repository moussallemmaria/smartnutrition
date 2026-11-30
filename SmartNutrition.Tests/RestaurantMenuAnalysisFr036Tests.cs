using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Restaurants;
using SmartNutrition.Planning;
using SmartNutrition.Restaurants;
using Xunit;
using TestDb = SmartNutrition.Tests.RestaurantRecommendationServiceTests.TestDb;

namespace SmartNutrition.Tests;

// FR-036: menu items are analyzed and unsuitable dishes filtered by recorded restrictions,
// on the restaurants list and the restaurant detail, for Free and Premium.
public class RestaurantMenuAnalysisFr036Tests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-18T10:00:00Z");
    private static readonly Guid Kitchen = Guid.Parse("f3600000-0000-4000-8000-000000000001");

    [Fact]
    public async Task Vegetarian_users_do_not_see_meat_dishes_on_the_list_or_the_detail()
    {
        var database = await TestDb.CreateAsync();
        await AddPreferenceAsync(database, "Vegetarian");
        var service = database.CreateService(Now, Menu(
            Dish("Beef Shawarma", 600m, "Other"),
            Dish("Falafel Wrap", 550m, "Vegan"),
            Dish("Cheese Manakish", 500m, "Vegetarian"),
            Dish("Fish Plate", 520m, "Pescetarian")));

        var list = await service.RecommendAsync(database.UserId, new RestaurantRecommendRequest(), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, list.Outcome);
        Assert.Equal(2, list.Value!.ExcludedDietDishCount);
        Assert.Equal(["Cheese Manakish", "Falafel Wrap"], list.Value.Dishes.Select(dish => dish.DishName).ToArray());
        Assert.Contains(list.Value.Notes, note => note.Contains("Vegetarian", StringComparison.Ordinal));
        Assert.Equal(2, Assert.Single(list.Value.Restaurants).CompatibleDishCount);

        var detail = await service.GetRestaurantAsync(database.UserId, Kitchen, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, detail.Outcome);
        Assert.DoesNotContain(detail.Value!.Dishes, dish => dish.DishName is "Beef Shawarma" or "Fish Plate");
    }

    [Fact]
    public async Task Free_users_get_an_analysis_on_every_dish_without_ranking()
    {
        var database = await TestDb.CreateAsync();
        var service = database.CreateService(Now, Menu(
            Dish("Zaatar Plate", 500m, "Vegetarian", protein: 20m),
            Dish("Apple", null, "Vegan")));

        var result = await service.RecommendAsync(database.UserId, new RestaurantRecommendRequest(), CancellationToken.None);

        Assert.Equal("Limited", result.Value!.Mode);
        // Free stays alphabetical, not ranked by fit.
        Assert.Equal(["Apple", "Zaatar Plate"], result.Value.Dishes.Select(dish => dish.DishName).ToArray());
        Assert.All(result.Value.Dishes, dish => Assert.NotNull(dish.Analysis));

        var zaatar = result.Value.Dishes.Single(dish => dish.DishName == "Zaatar Plate").Analysis!;
        Assert.NotEqual(RestaurantDishAnalyzer.Fits.Unknown, zaatar.Fit);
        Assert.NotNull(zaatar.MealCalorieTarget);
        Assert.Contains("kcal vs about", zaatar.CaloriesNote, StringComparison.Ordinal);
        Assert.Contains("g protein vs about", zaatar.ProteinNote, StringComparison.Ordinal);
        Assert.Contains("carbohydrates", zaatar.MissingMacros);

        var apple = result.Value.Dishes.Single(dish => dish.DishName == "Apple").Analysis!;
        Assert.Equal(RestaurantDishAnalyzer.Fits.Unknown, apple.Fit);
        Assert.Null(apple.CaloriesNote);
    }

    [Fact]
    public async Task Premium_dishes_are_ranked_and_analyzed()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        var service = database.CreateService(Now, Menu(Dish("Plate", 500m, "Vegetarian")));

        var result = await service.RecommendAsync(database.UserId, new RestaurantRecommendRequest(), CancellationToken.None);

        Assert.Equal("Advanced", result.Value!.Mode);
        Assert.NotNull(Assert.Single(result.Value.Dishes).Analysis);
    }

    [Theory]
    [InlineData(500, 500, RestaurantDishAnalyzer.Fits.Good)]
    [InlineData(375, 500, RestaurantDishAnalyzer.Fits.Good)]
    [InlineData(625, 500, RestaurantDishAnalyzer.Fits.Good)]
    [InlineData(374, 500, RestaurantDishAnalyzer.Fits.Light)]
    [InlineData(626, 500, RestaurantDishAnalyzer.Fits.Heavy)]
    public void Fit_follows_the_25_percent_band(double calories, double target, string expected)
    {
        var analysis = RestaurantDishAnalyzer.Analyze(
            Entry((decimal)calories),
            new RestaurantMealScorer.MealTargets((decimal)target, null, null, null));
        Assert.Equal(expected, analysis.Fit);
    }

    [Fact]
    public void Without_a_meal_target_calories_are_reported_but_fit_is_unknown()
    {
        var analysis = RestaurantDishAnalyzer.Analyze(Entry(450m), new RestaurantMealScorer.MealTargets(null, null, null, null));
        Assert.Equal(RestaurantDishAnalyzer.Fits.Unknown, analysis.Fit);
        Assert.Contains("no meal target", analysis.CaloriesNote, StringComparison.Ordinal);
        Assert.False(analysis.IsEstimate);
    }

    private static RestaurantCatalogDishEntry Entry(decimal? calories) => new()
    {
        DishId = Guid.NewGuid(),
        RestaurantId = Kitchen,
        Name = "Dish",
        EstimatedCalories = calories,
        Origin = "database",
    };

    private static async Task AddPreferenceAsync(TestDb database, string name)
    {
        await using var db = database.CreateContext();
        var preference = await db.DietaryPreferences.SingleAsync(item => item.Name == name);
        db.UserDietaryPreferences.Add(new UserDietaryPreference
        {
            UserID = database.UserId,
            DietaryPreferenceID = preference.DietaryPreferenceID
        });
        await db.SaveChangesAsync();
    }

    private static StaticCatalogSource Menu(params RestaurantCatalogDishDocument[] dishes) =>
        new(new RestaurantCatalogSnapshotDocument
        {
            SchemaVersion = 1,
            Provider = "test",
            License = "ODbL-1.0",
            Attribution = "test",
            Restaurants =
            [
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = Kitchen,
                    Name = "Sample Kitchen",
                    Location = "Beirut, Lebanon",
                    ExternalReference = "test:fr036",
                    Dishes = dishes.ToList(),
                },
            ],
        });

    private static RestaurantCatalogDishDocument Dish(string name, decimal? calories, string dietaryType, decimal? protein = null) =>
        new()
        {
            DishId = Guid.NewGuid(),
            Name = name,
            EstimatedCalories = calories,
            ProteinG = protein,
            DietaryType = dietaryType,
        };

    private sealed class StaticCatalogSource(RestaurantCatalogSnapshotDocument snapshot) : IRestaurantCatalogSource
    {
        public string ProviderName => snapshot.Provider;

        public Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult<RestaurantCatalogSnapshotDocument?>(snapshot);
    }
}
