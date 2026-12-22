using SmartNutrition.Data;
using SmartNutrition.Restaurants;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 9F: the database catalog merged with the file snapshot and Travel Eat overlays. Retired database
/// records are never offered from any source; database rows win over their snapshot copies (by id, external
/// reference, or restaurant + exact dish name, as the catalog import matches them).
/// </summary>
public class RestaurantCatalogSourceMergeTests
{
    private static readonly Guid DbRestaurantId = Guid.Parse("a9000001-0000-4000-8000-000000000001");
    private static readonly Guid DbDishId = Guid.Parse("a9000002-0000-4000-8000-000000000001");
    private static readonly IReadOnlyDictionary<Guid, HashSet<Guid>> NoAllergens = new Dictionary<Guid, HashSet<Guid>>();

    private static Restaurant DbRestaurant(Guid? id = null, string reference = "osm:node/1", string name = "Harbor Kitchen") => new()
    {
        RestaurantID = id ?? DbRestaurantId,
        Name = name,
        Location = "Hamra, Beirut",
        ExternalReference = reference,
    };

    private static RestaurantDish DbDish(Guid? id = null, Guid? restaurantId = null, string name = "Grilled Chicken Plate") => new()
    {
        DishID = id ?? DbDishId,
        RestaurantID = restaurantId ?? DbRestaurantId,
        Name = name,
        EstimatedCalories = 520m,
        ProteinG = 42m,
        LastUpdatedAt = DateTime.UtcNow,
    };

    private static RestaurantCatalogDishDocument FileDish(string name, Guid? id = null, params string[] allergens) => new()
    {
        DishId = id ?? Guid.NewGuid(),
        Name = name,
        EstimatedCalories = 400m,
        ProteinG = 20m,
        AllergenNames = [.. allergens],
    };

    private static RestaurantCatalogRestaurantDocument FileRestaurant(Guid id, string reference, string name, params RestaurantCatalogDishDocument[] dishes) => new()
    {
        RestaurantId = id,
        Name = name,
        Location = "Beirut",
        ExternalReference = reference,
        Dishes = [.. dishes],
    };

    private static RestaurantCatalogSnapshotDocument Snapshot(params RestaurantCatalogRestaurantDocument[] restaurants) => new()
    {
        Provider = "test-file",
        License = "ODbL-1.0",
        Attribution = "© OpenStreetMap contributors",
        Restaurants = [.. restaurants],
    };

    [Fact]
    public void Database_and_file_restaurants_and_dishes_are_merged()
    {
        var fileOnly = Guid.NewGuid();
        var merged = RestaurantCatalogMerger.Merge(
            [DbRestaurant()],
            [DbDish()],
            NoAllergens,
            Snapshot(FileRestaurant(fileOnly, "osm:node/2", "Abu Naim", FileDish("Manakish"))),
            exclusions: RestaurantCatalogExclusions.None);

        Assert.Equal(2, merged.Restaurants.Count);
        Assert.Contains(merged.Restaurants, item => item.RestaurantId == DbRestaurantId && item.Origin == "database" && item.HasMenu);
        Assert.Contains(merged.Restaurants, item => item.RestaurantId == fileOnly && item.HasMenu);
        Assert.Contains(merged.Dishes, item => item.DishId == DbDishId && item.Origin == "database");
        Assert.Contains(merged.Dishes, item => item.RestaurantId == fileOnly && item.Name == "Manakish");
    }

    [Fact]
    public void A_restaurant_in_both_sources_appears_once_and_a_dish_copy_is_not_duplicated()
    {
        // The file lists the database restaurant under another id but the same external reference, with a copy of the
        // database dish (another id, same name) and one new dish.
        var fileCopy = Guid.NewGuid();
        var merged = RestaurantCatalogMerger.Merge(
            [DbRestaurant(reference: "osm:node/1")],
            [DbDish()],
            NoAllergens,
            Snapshot(FileRestaurant(fileCopy, "OSM:NODE/1", "Harbor Kitchen (OSM)", FileDish("Grilled Chicken Plate"), FileDish("Fattoush"), FileDish("Hummus", DbDishId))),
            exclusions: RestaurantCatalogExclusions.None);

        var restaurant = Assert.Single(merged.Restaurants);
        Assert.Equal(DbRestaurantId, restaurant.RestaurantId);
        Assert.Equal("Harbor Kitchen", restaurant.Name); // the database row wins
        Assert.Equal(2, merged.Dishes.Count);
        var chicken = Assert.Single(merged.Dishes, item => item.Name == "Grilled Chicken Plate");
        Assert.Equal("database", chicken.Origin);
        Assert.Contains(merged.Dishes, item => item.Name == "Fattoush" && item.RestaurantId == DbRestaurantId);
        Assert.DoesNotContain(merged.Dishes, item => item.Name == "Hummus"); // same id as the database dish
    }

    [Fact]
    public void A_dish_name_match_is_exact_and_same_named_file_dishes_are_kept_as_before()
    {
        var merged = RestaurantCatalogMerger.Merge(
            [DbRestaurant()],
            [DbDish()],
            NoAllergens,
            Snapshot(FileRestaurant(DbRestaurantId, "osm:node/1", "Harbor Kitchen",
                FileDish("  Grilled Chicken Plate "), FileDish("grilled chicken plate"), FileDish("Soup"), FileDish("Soup"))),
            exclusions: RestaurantCatalogExclusions.None);

        Assert.Single(merged.Dishes, item => item.Name.Trim() == "Grilled Chicken Plate"); // trimmed copy dropped
        Assert.Single(merged.Dishes, item => item.Name == "grilled chicken plate"); // the import is case-sensitive
        Assert.Equal(2, merged.Dishes.Count(item => item.Name == "Soup")); // within one source: unchanged behaviour
    }

    [Fact]
    public void Retired_restaurants_never_come_back_from_the_file_by_id_or_external_reference()
    {
        var retiredById = Guid.NewGuid();
        var retiredByRef = Guid.NewGuid();
        var exclusions = new RestaurantCatalogExclusions([retiredById, retiredByRef], ["osm:node/9"], [], []);
        var merged = RestaurantCatalogMerger.Merge(
            [DbRestaurant()],
            [DbDish()],
            NoAllergens,
            Snapshot(
                FileRestaurant(retiredById, "osm:node/8", "Old Diner", FileDish("Fries")),
                FileRestaurant(Guid.NewGuid(), "OSM:node/9", "Closed Grill (file id)", FileDish("Kebab"))),
            exclusions: exclusions);

        var restaurant = Assert.Single(merged.Restaurants);
        Assert.Equal(DbRestaurantId, restaurant.RestaurantId);
        Assert.DoesNotContain(merged.Dishes, item => item.Name is "Fries" or "Kebab");
    }

    [Fact]
    public void Retired_dishes_and_dishes_of_retired_restaurants_never_come_back_from_the_file()
    {
        var retiredDish = Guid.NewGuid();
        var exclusions = new RestaurantCatalogExclusions([], [], [retiredDish], [(DbRestaurantId, "Old Special")]);
        var merged = RestaurantCatalogMerger.Merge(
            [DbRestaurant()],
            [DbDish()],
            NoAllergens,
            Snapshot(FileRestaurant(DbRestaurantId, "osm:node/1", "Harbor Kitchen",
                FileDish("Renamed copy", retiredDish), FileDish(" Old Special "), FileDish("Tabbouleh"))),
            exclusions: exclusions);

        Assert.Equal(["Grilled Chicken Plate", "Tabbouleh"], merged.Dishes.Select(item => item.Name).Order().ToArray());
        Assert.True(exclusions.ExcludesDish(Guid.NewGuid(), DbRestaurantId, "Old Special"));
        var underRetired = new RestaurantCatalogExclusions([DbRestaurantId], [], [], []);
        Assert.True(underRetired.ExcludesDish(Guid.NewGuid(), DbRestaurantId, "Anything"));
    }

    [Fact]
    public void Overlays_matched_to_a_retired_restaurant_are_dropped_without_naming_it()
    {
        var retired = Guid.NewGuid();
        var exclusions = new RestaurantCatalogExclusions([retired], ["osm:node/9"], [], []);
        var overlays = new List<RestaurantMenuOverlayDocument>
        {
            new() { MatchedRestaurantId = retired, MatchedRestaurantName = "Old Diner", MatchStatus = "matched", Dishes = [FileDish("Fries")] },
            new() { MatchedExternalReference = "osm:node/9", MatchedRestaurantName = "Harbor Kitchen", MatchStatus = "matched", Dishes = [FileDish("Kebab")] },
            new() { MatchedRestaurantId = DbRestaurantId, MatchStatus = "matched", Dishes = [FileDish("Fattoush"), FileDish("Grilled Chicken Plate")] },
        };

        var merged = RestaurantCatalogMerger.Merge([DbRestaurant()], [DbDish()], NoAllergens, snapshot: null, overlays, exclusions: exclusions);

        Assert.Equal(["Fattoush", "Grilled Chicken Plate"], merged.Dishes.Select(item => item.Name).Order().ToArray());
        Assert.DoesNotContain(merged.ProviderNotes, note => note.Contains("Old Diner", StringComparison.Ordinal));
    }

    [Fact]
    public void An_empty_database_catalog_keeps_file_recommendations_and_a_missing_file_keeps_the_database()
    {
        var fileOnly = Guid.NewGuid();
        var fileMerged = RestaurantCatalogMerger.Merge([], [], NoAllergens, Snapshot(FileRestaurant(fileOnly, "osm:node/2", "Abu Naim", FileDish("Manakish"))), exclusions: RestaurantCatalogExclusions.None);
        Assert.Equal(fileOnly, Assert.Single(fileMerged.Restaurants).RestaurantId);
        Assert.Single(fileMerged.Dishes);

        var databaseOnly = RestaurantCatalogMerger.Merge([DbRestaurant()], [DbDish()], NoAllergens, snapshot: null, exclusions: null);
        Assert.Single(databaseOnly.Restaurants);
        Assert.Single(databaseOnly.Dishes);
    }

    [Fact]
    public void File_dish_allergens_still_map_to_catalog_allergens()
    {
        var milk = Guid.NewGuid();
        var merged = RestaurantCatalogMerger.Merge(
            [DbRestaurant()],
            [],
            NoAllergens,
            Snapshot(FileRestaurant(DbRestaurantId, "osm:node/1", "Harbor Kitchen", FileDish("Cheese Manakish", null, "Milk"))),
            allergenNameToId: new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase) { ["Milk"] = milk },
            exclusions: RestaurantCatalogExclusions.None);

        Assert.Contains(milk, Assert.Single(merged.Dishes).AllergenIds);
    }

    [Fact]
    public void Recommendations_and_budget_optimization_apply_the_same_exclusions()
    {
        var root = FindRoot();
        foreach (var (file, calls) in new[] { (Path.Combine("Restaurants", "RestaurantRecommendationService.cs"), 2), (Path.Combine("Planning", "BudgetOptimizationService.cs"), 1) })
        {
            var source = File.ReadAllText(Path.Combine(root, file));
            Assert.Equal(calls, Count(source, "RestaurantCatalogMerger.Merge("));
            Assert.Equal(calls, Count(source, "var exclusions = await RestaurantCatalogExclusions.LoadAsync(db, cancellationToken);"));
            Assert.Equal(calls, Count(source, "allergenNameToId,\n            exclusions);".Replace("\n", source.Contains("\r\n") ? "\r\n" : "\n")));
        }

        // The import's own matching and retirement rules are not changed by Part 9F.
        var import = File.ReadAllText(Path.Combine(root, "Restaurants", "RestaurantCatalogImportService.cs"));
        Assert.DoesNotContain("RestaurantCatalogExclusions", import, StringComparison.Ordinal);
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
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
