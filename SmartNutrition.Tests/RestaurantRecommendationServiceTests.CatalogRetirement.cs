using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Restaurants;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 9D: retired restaurants, their dishes and retired dishes are not recommended.</summary>
public partial class RestaurantRecommendationServiceTests
{
    [Fact]
    public async Task Fr077_recommendations_skip_retired_restaurants_and_dishes()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await SeedCatalogAsync(database, pricedDishes: true);
        var before = await database.CreateService(Now).RecommendAsync(database.UserId, new RestaurantRecommendRequest(), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, before.Outcome);
        Assert.True(before.Value!.Dishes.Count >= 2, "the seeded catalog recommends at least two dishes");
        var retiredDish = before.Value.Dishes[0].DishId;
        var restaurant = before.Value.Dishes[0].RestaurantId;
        await SetStatusAsync(database, dish: retiredDish);

        var withoutDish = await database.CreateService(Now).RecommendAsync(database.UserId, new RestaurantRecommendRequest(), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, withoutDish.Outcome);
        Assert.NotEmpty(withoutDish.Value!.Dishes);
        Assert.DoesNotContain(withoutDish.Value.Dishes, d => d.DishId == retiredDish);

        await SetStatusAsync(database, restaurant: restaurant);
        var withoutRestaurant = await database.CreateService(Now).RecommendAsync(database.UserId, new RestaurantRecommendRequest(), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, withoutRestaurant.Outcome);
        Assert.DoesNotContain(withoutRestaurant.Value!.Dishes, d => d.RestaurantId == restaurant);
        Assert.DoesNotContain(withoutRestaurant.Value.Restaurants, r => r.RestaurantId == restaurant);
        await using var check = database.CreateContext();
        Assert.True(await check.RestaurantDishes.AnyAsync(d => d.DishID == retiredDish)); // nothing deleted
        Assert.True(await check.Restaurants.AnyAsync(r => r.RestaurantID == restaurant));
    }

    private static async Task SetStatusAsync(TestDb database, Guid? dish = null, Guid? restaurant = null)
    {
        await using var db = database.CreateContext();
        if (dish is { } dishId) (await db.RestaurantDishes.SingleAsync(d => d.DishID == dishId)).CatalogStatus = DomainRules.CatalogStatuses.Retired;
        if (restaurant is { } restaurantId) (await db.Restaurants.SingleAsync(r => r.RestaurantID == restaurantId)).CatalogStatus = DomainRules.CatalogStatuses.Retired;
        await db.SaveChangesAsync();
    }

    [Fact]
    public void Fr077_offerable_dishes_require_an_active_dish_and_an_active_restaurant()
    {
        var code = File.ReadAllText(Path.Combine(FindRoot(), "Data", "CatalogAvailability.cs"));
        Assert.Contains("dish.CatalogStatus == DomainRules.CatalogStatuses.Active", code, StringComparison.Ordinal);
        Assert.Contains("restaurant.RestaurantID == dish.RestaurantID && restaurant.CatalogStatus == DomainRules.CatalogStatuses.Active", code, StringComparison.Ordinal);
        foreach (var file in new[] { Path.Combine("Restaurants", "RestaurantRecommendationService.cs"), Path.Combine("Planning", "BudgetOptimizationService.cs") })
        {
            var source = File.ReadAllText(Path.Combine(FindRoot(), file));
            Assert.DoesNotContain("db.RestaurantDishes.AsNoTracking().ToListAsync", source, StringComparison.Ordinal);
            Assert.DoesNotContain("db.Restaurants.AsNoTracking().ToListAsync", source, StringComparison.Ordinal);
        }
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "SmartNutrition.csproj")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("SmartNutrition.csproj");
    }
}
