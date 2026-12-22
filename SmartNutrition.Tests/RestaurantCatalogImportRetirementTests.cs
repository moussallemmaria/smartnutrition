using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Restaurants;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 9D: the restaurant catalog import adds no new dishes under a retired restaurant. Runs the import's
/// upsert step on an in-memory context (no database connection).
/// </summary>
public sealed class RestaurantCatalogImportRetirementTests
{
    private static readonly Guid RestaurantId = Guid.Parse("b2000002-0000-4000-8000-000000000002");
    private static readonly Guid ExistingDishId = Guid.Parse("b2000002-0000-4000-8000-0000000000d1");

    private static ApplicationDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name).Options);

    private static async Task<string> SeedAsync(string restaurantStatus)
    {
        var name = "fr077-import-" + Guid.NewGuid().ToString("N");
        await using var db = Context(name);
        db.Restaurants.Add(new Restaurant { RestaurantID = RestaurantId, Name = "Cedar Grill", ExternalReference = "osm:node/cedar", CatalogStatus = restaurantStatus });
        db.RestaurantDishes.Add(new RestaurantDish { DishID = ExistingDishId, RestaurantID = RestaurantId, Name = "Shish Taouk", EstimatedCalories = null, LastUpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) });
        await db.SaveChangesAsync();
        return name;
    }

    private static RestaurantCatalogSnapshotDocument Snapshot() => new()
    {
        SchemaVersion = 1,
        Provider = "test",
        License = "ODbL-1.0",
        Attribution = "test",
        Restaurants =
        [
            new RestaurantCatalogRestaurantDocument
            {
                RestaurantId = RestaurantId,
                Name = "Cedar Grill",
                ExternalReference = "osm:node/cedar",
                Dishes =
                [
                    new RestaurantCatalogDishDocument { DishId = ExistingDishId, Name = "Shish Taouk", EstimatedCalories = 610m },
                    new RestaurantCatalogDishDocument { DishId = Guid.NewGuid(), Name = "Kafta Plate", EstimatedCalories = 700m },
                ],
            },
        ],
    };

    [Fact]
    public async Task A_retired_restaurant_gets_no_new_dishes_and_keeps_its_status_and_existing_dishes()
    {
        var name = await SeedAsync(DomainRules.CatalogStatuses.Retired);
        await using (var db = Context(name))
        {
            var counts = await RestaurantCatalogImportService.UpsertAsync(db, Snapshot(), CancellationToken.None);
            await db.SaveChangesAsync();
            Assert.Equal(1, counts.DishesSkippedRetiredRestaurant);
        }

        await using var check = Context(name);
        var dishes = await check.RestaurantDishes.Where(d => d.RestaurantID == RestaurantId).ToListAsync();
        var existing = Assert.Single(dishes);
        Assert.Equal(ExistingDishId, existing.DishID);
        Assert.Equal(610m, existing.EstimatedCalories); // existing dishes are enriched exactly as before
        Assert.Equal(DomainRules.CatalogStatuses.Active, existing.CatalogStatus);
        Assert.Equal(DomainRules.CatalogStatuses.Retired, (await check.Restaurants.SingleAsync()).CatalogStatus);
    }

    [Fact]
    public async Task An_active_restaurant_still_gets_new_dishes()
    {
        var name = await SeedAsync(DomainRules.CatalogStatuses.Active);
        await using (var db = Context(name))
        {
            var counts = await RestaurantCatalogImportService.UpsertAsync(db, Snapshot(), CancellationToken.None);
            await db.SaveChangesAsync();
            Assert.Equal(0, counts.DishesSkippedRetiredRestaurant);
            Assert.Equal(2, counts.DishesUpserted);
        }

        await using var check = Context(name);
        Assert.Equal(["Kafta Plate", "Shish Taouk"], await check.RestaurantDishes.OrderBy(d => d.Name).Select(d => d.Name).ToListAsync());
    }

    [Fact]
    public async Task A_new_restaurant_in_the_snapshot_is_created_with_its_dishes()
    {
        var name = "fr077-import-" + Guid.NewGuid().ToString("N");
        await using (var db = Context(name))
        {
            var counts = await RestaurantCatalogImportService.UpsertAsync(db, Snapshot(), CancellationToken.None);
            await db.SaveChangesAsync();
            Assert.Equal(0, counts.DishesSkippedRetiredRestaurant);
        }

        await using var check = Context(name);
        Assert.Equal(DomainRules.CatalogStatuses.Active, (await check.Restaurants.SingleAsync()).CatalogStatus);
        Assert.Equal(2, await check.RestaurantDishes.CountAsync());
    }

    [Fact]
    public async Task A_retired_dish_may_be_filled_in_but_keeps_its_status_and_is_never_offered_or_duplicated()
    {
        var name = await SeedAsync(DomainRules.CatalogStatuses.Active);
        await using (var db = Context(name))
        {
            (await db.RestaurantDishes.SingleAsync(d => d.DishID == ExistingDishId)).CatalogStatus = DomainRules.CatalogStatuses.Retired;
            await db.SaveChangesAsync();
        }

        // Matched by id, and again by name under a new id: neither revives it nor adds a second active copy.
        var renamed = Snapshot();
        renamed.Restaurants[0].Dishes[0].DishId = Guid.NewGuid();
        foreach (var snapshot in new[] { Snapshot(), renamed })
        {
            await using var db = Context(name);
            await RestaurantCatalogImportService.UpsertAsync(db, snapshot, CancellationToken.None);
            await db.SaveChangesAsync();
        }

        await using var check = Context(name);
        var taouk = Assert.Single(await check.RestaurantDishes.Where(d => d.Name == "Shish Taouk").ToListAsync());
        Assert.Equal(ExistingDishId, taouk.DishID);
        Assert.Equal(610m, taouk.EstimatedCalories);
        Assert.Equal(DomainRules.CatalogStatuses.Retired, taouk.CatalogStatus);
        var offered = await CatalogAvailability.OfferableDishes(check).Select(d => d.Name).ToListAsync();
        Assert.Equal(["Kafta Plate"], offered);
    }
}
