using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 9F: budget optimization merges the database catalog with the file snapshot under the same rules as
/// restaurant recommendations: retired database records never come back from the file, and a database dish is not
/// duplicated by its file copy. Budget and currency rules are unchanged.
/// </summary>
public partial class BudgetOptimizationServiceTests
{
    // UsdCatalog()'s first restaurant ("Harbor") and its Grilled Chicken / Veggie Bowl dishes.
    private static readonly Guid FileHarborId = Guid.Parse("a1000001-0000-4000-8000-000000000001");
    private static readonly Guid FileChickenId = Guid.Parse("11111111-1111-4111-8111-111111111111");

    private static async Task SeedDatabaseHarborAsync(TestDb database, string restaurantStatus = DomainRules.CatalogStatuses.Active)
    {
        await using var db = database.CreateContext();
        db.Restaurants.Add(new Restaurant { RestaurantID = FileHarborId, Name = "Harbor", Location = "Beirut", ExternalReference = "osm:node/1000", CatalogStatus = restaurantStatus });
        // Retired in the database; the file still lists it (same id).
        db.RestaurantDishes.Add(new RestaurantDish { DishID = FileChickenId, RestaurantID = FileHarborId, Name = "Grilled Chicken", Price = 12m, Currency = "USD", EstimatedCalories = 450m, ProteinG = 40m, LastUpdatedAt = Now.UtcDateTime, CatalogStatus = DomainRules.CatalogStatuses.Retired });
        // Active in the database under its own id; the file has a copy with another id.
        db.RestaurantDishes.Add(new RestaurantDish { DishID = Guid.NewGuid(), RestaurantID = FileHarborId, Name = "Veggie Bowl", Price = 9m, Currency = "USD", EstimatedCalories = 380m, ProteinG = 18m, LastUpdatedAt = Now.UtcDateTime });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Fr077_budget_skips_retired_dishes_listed_by_the_file_and_does_not_duplicate_database_dishes()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 20m, "USD");
        await SeedDatabaseHarborAsync(database);

        var result = await database.CreateBudgetService(Now, UsdCatalog()).RecommendAsync(database.UserId, new BudgetRecommendRequest { Mode = "OneMeal" }, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var dishes = result.Value!.Dishes;
        Assert.DoesNotContain(dishes, dish => dish.DishId == FileChickenId || dish.DishName == "Grilled Chicken");
        Assert.Single(dishes, dish => dish.DishName == "Veggie Bowl");
        Assert.Contains(dishes, dish => dish.DishName == "Fish Plate");
        // Budget rules unchanged: nothing above the daily budget or in another currency.
        Assert.All(dishes, dish => { Assert.True(dish.Price <= 20m); Assert.Equal("USD", dish.Currency); });
        Assert.DoesNotContain(dishes, dish => dish.DishName == "Expensive Steak");
    }

    [Fact]
    public async Task Fr077_budget_never_offers_a_retired_restaurant_listed_by_the_file()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 20m, "USD");
        await SeedDatabaseHarborAsync(database, DomainRules.CatalogStatuses.Retired);

        var result = await database.CreateBudgetService(Now, UsdCatalog()).RecommendAsync(database.UserId, new BudgetRecommendRequest { Mode = "OneMeal" }, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Empty(result.Value!.Dishes);
    }

    [Fact]
    public async Task Fr077_budget_keeps_file_recommendations_when_the_database_catalog_is_empty()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 20m, "USD");

        var result = await database.CreateBudgetService(Now, UsdCatalog()).RecommendAsync(database.UserId, new BudgetRecommendRequest { Mode = "OneMeal" }, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Contains(result.Value!.Dishes, dish => dish.DishName == "Grilled Chicken");
    }
}
