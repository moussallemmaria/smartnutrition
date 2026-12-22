using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Restaurants;
using SmartNutrition.Planning;
using SmartNutrition.Restaurants;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 9F: recommendations from the database catalog and the file snapshot together. Retired database records
/// are not brought back by the snapshot, copies are not duplicated, and allergy filtering is unchanged.
/// </summary>
public partial class RestaurantRecommendationServiceTests
{
    private static readonly Guid HarborId = Guid.Parse("a1000001-0000-4000-8000-000000000001");

    private static RestaurantCatalogSnapshotDocument Fr077Snapshot(Guid retiredRestaurant, Guid retiredDish, Guid fileOnly) => new()
    {
        Provider = "test-file",
        License = "ODbL-1.0",
        Attribution = "© OpenStreetMap contributors",
        Restaurants =
        [
            // The database restaurant again (same external reference, another id): a copy of its dish, a retired dish
            // under a new name but the same id, and one new dish.
            new RestaurantCatalogRestaurantDocument
            {
                RestaurantId = Guid.NewGuid(), Name = "Harbor Kitchen", Location = "Beirut, Lebanon", ExternalReference = "seed:harbor",
                Dishes =
                [
                    new RestaurantCatalogDishDocument { DishId = Guid.NewGuid(), Name = "Grilled Chicken Plate", EstimatedCalories = 500m, ProteinG = 40m },
                    new RestaurantCatalogDishDocument { DishId = retiredDish, Name = "Retired Special (file)", EstimatedCalories = 450m, ProteinG = 30m },
                    new RestaurantCatalogDishDocument { DishId = Guid.NewGuid(), Name = "Lentil Soup", EstimatedCalories = 300m, ProteinG = 18m },
                    new RestaurantCatalogDishDocument { DishId = Guid.NewGuid(), Name = "Cheese Manakish", EstimatedCalories = 450m, ProteinG = 16m, AllergenNames = ["Milk"] },
                ],
            },
            // A retired database restaurant still listed by the file.
            new RestaurantCatalogRestaurantDocument
            {
                RestaurantId = retiredRestaurant, Name = "Closed Grill", Location = "Beirut, Lebanon", ExternalReference = "seed:closed",
                Dishes = [new RestaurantCatalogDishDocument { DishId = Guid.NewGuid(), Name = "Closed Kebab", EstimatedCalories = 600m, ProteinG = 35m }],
            },
            new RestaurantCatalogRestaurantDocument
            {
                RestaurantId = fileOnly, Name = "Abu Naim", Location = "Hamra, Beirut, Lebanon", ExternalReference = "osm:node/77",
                Dishes = [new RestaurantCatalogDishDocument { DishId = Guid.NewGuid(), Name = "Chicken Shawarma", EstimatedCalories = 550m, ProteinG = 32m }],
            },
        ],
    };

    private static async Task<(Guid RetiredRestaurant, Guid RetiredDish)> SeedRetiredAsync(TestDb database)
    {
        await using var db = database.CreateContext();
        var retiredRestaurant = Guid.NewGuid();
        var retiredDish = Guid.NewGuid();
        db.Restaurants.Add(new Restaurant { RestaurantID = retiredRestaurant, Name = "Closed Grill", Location = "Beirut, Lebanon", ExternalReference = "seed:closed", CatalogStatus = DomainRules.CatalogStatuses.Retired });
        db.RestaurantDishes.Add(new RestaurantDish { DishID = Guid.NewGuid(), RestaurantID = retiredRestaurant, Name = "Closed Kebab", EstimatedCalories = 600m, ProteinG = 35m, LastUpdatedAt = Now.UtcDateTime });
        db.RestaurantDishes.Add(new RestaurantDish { DishID = retiredDish, RestaurantID = HarborId, Name = "Retired Special", EstimatedCalories = 450m, ProteinG = 30m, LastUpdatedAt = Now.UtcDateTime, CatalogStatus = DomainRules.CatalogStatuses.Retired });
        await db.SaveChangesAsync();
        return (retiredRestaurant, retiredDish);
    }

    [Fact]
    public async Task Fr077_database_and_file_catalogs_merge_without_duplicates_or_retired_records()
    {
        var database = await TestDb.CreateAsync(allergen: "Milk");
        await database.AddSubscriptionAsync("Premium");
        await SeedCatalogAsync(database);
        var (retiredRestaurant, retiredDish) = await SeedRetiredAsync(database);
        var fileOnly = Guid.NewGuid();

        var result = await database.CreateService(Now, new StaticCatalogSource(Fr077Snapshot(retiredRestaurant, retiredDish, fileOnly)))
            .RecommendAsync(database.UserId, new RestaurantRecommendRequest(), CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var value = result.Value!;
        // Restaurants: Harbor once (database id) and the file-only one; never the retired restaurant.
        Assert.Equal(new[] { HarborId, fileOnly }.Order().ToArray(), value.Restaurants.Select(item => item.RestaurantId).Order().ToArray());
        Assert.Equal(2, value.CatalogRestaurantCount);
        Assert.DoesNotContain(value.Restaurants, item => item.Name == "Closed Grill");
        // Dishes: no retired dish (by id, under its file name), nothing from the retired restaurant, no duplicate copy.
        Assert.DoesNotContain(value.Dishes, dish => dish.DishId == retiredDish || dish.RestaurantId == retiredRestaurant);
        Assert.DoesNotContain(value.Dishes, dish => dish.DishName.Contains("Retired Special", StringComparison.Ordinal) || dish.DishName == "Closed Kebab");
        Assert.Single(value.Dishes, dish => dish.DishName == "Grilled Chicken Plate");
        Assert.Contains(value.Dishes, dish => dish.DishName == "Lentil Soup" && dish.RestaurantId == HarborId);
        Assert.Contains(value.Dishes, dish => dish.DishName == "Chicken Shawarma" && dish.RestaurantId == fileOnly);
        // Counts cover only offerable dishes: Harbor's chicken + soup + manakish, Abu Naim's shawarma.
        Assert.Equal(4, value.CatalogDishCount);
        // Allergy filtering is unchanged: the file dish declaring Milk is excluded for this user.
        Assert.True(value.ExcludedAllergenDishCount >= 1);
        Assert.DoesNotContain(value.Dishes, dish => dish.DishName == "Cheese Manakish");

        await using var check = database.CreateContext();
        Assert.Equal(DomainRules.CatalogStatuses.Retired, (await check.Restaurants.SingleAsync(item => item.RestaurantID == retiredRestaurant)).CatalogStatus);
        Assert.True(await check.RestaurantDishes.AnyAsync(item => item.DishID == retiredDish)); // nothing changed or deleted
    }

    [Fact]
    public async Task Fr077_retired_records_stay_hidden_when_the_external_source_is_unavailable()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await SeedCatalogAsync(database);
        var (retiredRestaurant, retiredDish) = await SeedRetiredAsync(database);

        // EmptyRestaurantCatalogSource returns no snapshot (the file or Apify source is unavailable).
        var result = await database.CreateService(Now).RecommendAsync(database.UserId, new RestaurantRecommendRequest(), CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal(HarborId, Assert.Single(result.Value!.Restaurants).RestaurantId);
        Assert.NotEmpty(result.Value.Dishes);
        Assert.DoesNotContain(result.Value.Dishes, dish => dish.DishId == retiredDish || dish.RestaurantId == retiredRestaurant);
    }

    [Fact]
    public async Task Fr077_an_empty_database_catalog_still_recommends_from_the_file()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        var fileOnly = Guid.NewGuid();

        var result = await database.CreateService(Now, new StaticCatalogSource(Fr077Snapshot(Guid.NewGuid(), Guid.NewGuid(), fileOnly)))
            .RecommendAsync(database.UserId, new RestaurantRecommendRequest(), CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Contains(result.Value!.Restaurants, item => item.RestaurantId == fileOnly);
        Assert.Contains(result.Value.Dishes, dish => dish.DishName == "Chicken Shawarma");
        // With no retired database records nothing is excluded: the file's "Closed Grill" is an ordinary file entry.
        Assert.Contains(result.Value.Restaurants, item => item.Name == "Closed Grill");
    }

    [Fact]
    public async Task Fr077_exclusions_load_only_retired_identities()
    {
        var database = await TestDb.CreateAsync();
        await SeedCatalogAsync(database);
        await using (var db = database.CreateContext())
        {
            Assert.Same(RestaurantCatalogExclusions.None, await RestaurantCatalogExclusions.LoadAsync(db, CancellationToken.None));
        }

        var (retiredRestaurant, retiredDish) = await SeedRetiredAsync(database);
        await using var check = database.CreateContext();
        var exclusions = await RestaurantCatalogExclusions.LoadAsync(check, CancellationToken.None);
        Assert.Equal([retiredRestaurant], exclusions.RestaurantIds.ToArray());
        Assert.Contains("SEED:CLOSED", exclusions.ExternalReferences);
        Assert.DoesNotContain("seed:harbor", exclusions.ExternalReferences);
        Assert.Contains(retiredDish, exclusions.DishIds);
        Assert.Equal(2, exclusions.DishIds.Count); // the retired dish and the dish of the retired restaurant
        Assert.False(exclusions.ExcludesDish(Guid.NewGuid(), HarborId, "Grilled Chicken Plate"));
    }
}
