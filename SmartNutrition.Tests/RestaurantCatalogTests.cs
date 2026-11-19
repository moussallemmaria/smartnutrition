using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Models.Restaurants;
using SmartNutrition.Planning;
using SmartNutrition.Restaurants;
using Xunit;

namespace SmartNutrition.Tests;

public class RestaurantCatalogTests
{
    [Fact]
    public void Validator_rejects_duplicate_external_references_and_price_without_currency()
    {
        var snapshot = new RestaurantCatalogSnapshotDocument
        {
            SchemaVersion = 1,
            Provider = "test",
            License = "ODbL-1.0",
            Attribution = "© OpenStreetMap contributors",
            Restaurants =
            [
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = Guid.NewGuid(),
                    Name = "One",
                    ExternalReference = "osm:node/1",
                    Dishes =
                    [
                        new RestaurantCatalogDishDocument
                        {
                            DishId = Guid.NewGuid(),
                            Name = "Mystery Plate",
                            Price = 10m,
                        },
                    ],
                },
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = Guid.NewGuid(),
                    Name = "Two",
                    ExternalReference = "osm:node/1",
                },
            ],
        };

        var result = RestaurantCatalogValidator.Validate(snapshot);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("Duplicate externalReference", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, error => error.Contains("price without currency", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Import_guard_refuses_shared_production_project()
    {
        var shared =
            "Host=aws-0-ap-south-1.pooler.supabase.com;Username=postgres.punnhqbwgvprdjrvtwpf;Password=x;Database=postgres";
        var decision = RestaurantCatalogImportGuard.Evaluate(shared, allowDatabaseImport: true);
        Assert.False(decision.Allowed);
        Assert.Equal(RestaurantCatalogImportGuard.ForbiddenSharedProjectRef, decision.ProjectRef);
        Assert.Contains("shared production", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Import_guard_refuses_when_flag_disabled_even_for_localhost()
    {
        var local = "Host=localhost;Username=postgres;Password=x;Database=smartnutrition_dev";
        var decision = RestaurantCatalogImportGuard.Evaluate(local, allowDatabaseImport: false);
        Assert.False(decision.Allowed);
        Assert.Contains("disabled", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Import_guard_allows_localhost_when_enabled()
    {
        var local = "Host=127.0.0.1;Username=postgres;Password=x;Database=smartnutrition_dev";
        var decision = RestaurantCatalogImportGuard.Evaluate(local, allowDatabaseImport: true);
        Assert.True(decision.Allowed);
    }

    [Fact]
    public void Merger_prefers_database_row_and_keeps_file_only_restaurants()
    {
        var dbId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");
        var fileOnlyId = Guid.Parse("ffffffff-1111-4222-8333-444444444444");
        var db = new List<Restaurant>
        {
            new()
            {
                RestaurantID = dbId,
                Name = "DB Harbor",
                Location = "Beirut, Lebanon",
                ExternalReference = "osm:node/9",
            },
        };
        var snapshot = new RestaurantCatalogSnapshotDocument
        {
            Provider = "openstreetmap-nominatim",
            License = "ODbL-1.0",
            Attribution = "© OpenStreetMap contributors",
            Notes = ["Menus are unknown."],
            Restaurants =
            [
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = Guid.NewGuid(),
                    Name = "OSM Harbor",
                    Location = "Shorter",
                    ExternalReference = "osm:node/9",
                },
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = fileOnlyId,
                    Name = "Abu Naim Restaurant",
                    Location = "Hamra, Beirut, Lebanon",
                    ExternalReference = "osm:node/2349777072",
                    Dishes = [],
                },
            ],
        };

        var merged = RestaurantCatalogMerger.Merge(db, [], new Dictionary<Guid, HashSet<Guid>>(), snapshot);
        Assert.Equal(2, merged.Restaurants.Count);
        Assert.Contains(merged.Restaurants, item => item.RestaurantId == dbId && item.Name == "DB Harbor");
        Assert.Contains(merged.Restaurants, item => item.RestaurantId == fileOnlyId);
        Assert.Contains(merged.AttributionNotes, note => note.Contains("OpenStreetMap", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task File_overlay_lists_menu_unknown_beirut_restaurants_for_Free()
    {
        var database = await RestaurantRecommendationServiceTests.TestDb.CreateAsync();
        var snapshot = MinimalBeirutSnapshot();
        var source = new StaticRestaurantCatalogSource(snapshot);
        var now = DateTimeOffset.Parse("2026-11-18T10:00:00Z");

        var result = await database.CreateService(now, source)
            .RecommendAsync(database.UserId, new RestaurantRecommendRequest { LocationQuery = "Beirut" }, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal("Limited", result.Value!.Mode);
        Assert.NotEmpty(result.Value.Restaurants);
        Assert.All(result.Value.Restaurants, item =>
        {
            Assert.Contains("Beirut", item.Location ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, item.CompatibleDishCount);
            Assert.False(item.HasMenu);
            Assert.Contains(item.MissingDataNotes, note => note.Contains("Menu has not been imported", StringComparison.OrdinalIgnoreCase));
        });
        Assert.Empty(result.Value.Dishes);
        Assert.Contains(result.Value.Notes, note => note.Contains("no imported menu", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Premium_with_menu_unknown_catalog_returns_empty_ranked_dishes()
    {
        var database = await RestaurantRecommendationServiceTests.TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        var source = new StaticRestaurantCatalogSource(MinimalBeirutSnapshot());
        var now = DateTimeOffset.Parse("2026-11-18T10:00:00Z");

        var result = await database.CreateService(now, source)
            .RecommendAsync(database.UserId, new RestaurantRecommendRequest(), CancellationToken.None);

        Assert.Equal("Advanced", result.Value!.Mode);
        Assert.NotEmpty(result.Value.Restaurants);
        Assert.Empty(result.Value.Dishes);
        Assert.Contains(result.Value.Notes, note => note.Contains("no imported menu", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task File_overlay_respects_location_filter_and_missing_area()
    {
        var database = await RestaurantRecommendationServiceTests.TestDb.CreateAsync();
        var source = new StaticRestaurantCatalogSource(MinimalBeirutSnapshot());
        var service = database.CreateService(DateTimeOffset.Parse("2026-11-18T10:00:00Z"), source);

        var beirut = await service.RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest { LocationQuery = "Hamra" },
            CancellationToken.None);
        Assert.NotEmpty(beirut.Value!.Restaurants);

        var missing = await service.RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest { LocationQuery = "Nowhereville" },
            CancellationToken.None);
        Assert.Empty(missing.Value!.Restaurants);
        Assert.Contains(missing.Value.Notes, note => note.Contains("search", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Nominatim_provider_maps_places_without_inventing_dishes()
    {
        var json = """
            [
              {
                "name": "Abu Naim Restaurant",
                "display_name": "Abu Naim Restaurant, Omar Ben Abdel Aziz, Ras Beirut, Beirut, Lebanon",
                "osm_id": 2349777072,
                "osm_type": "node",
                "lat": 33.8952358,
                "lon": 35.4834994,
                "address": {
                  "road": "Omar Ben Abdel Aziz",
                  "suburb": "Ras Beirut",
                  "city": "Beirut",
                  "state": "Beirut Governorate",
                  "country": "Lebanon"
                },
                "extratags": { "cuisine": "lebanese" }
              }
            ]
            """;
        var handler = new StubHttpHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://nominatim.test"),
        };
        var provider = new OsmNominatimRestaurantProvider(
            http,
            Options.Create(new RestaurantCatalogOptions
            {
                NominatimBaseUrl = "https://nominatim.test",
                NominatimRequestDelayMilliseconds = 0,
            }));

        var snapshot = await provider.FetchSnapshotAsync("Beirut", CancellationToken.None);
        var validation = RestaurantCatalogValidator.Validate(snapshot);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
        Assert.NotEmpty(snapshot.Restaurants);
        Assert.All(snapshot.Restaurants, item => Assert.Empty(item.Dishes));
        Assert.Contains(snapshot.Restaurants, item => item.Name == "Abu Naim Restaurant");
        Assert.Equal("ODbL-1.0", snapshot.License);
    }

    [Fact]
    public async Task Nominatim_provider_surfaces_timeouts()
    {
        var handler = new StubHttpHandler(_ => throw new TaskCanceledException("timeout"));
        var provider = new OsmNominatimRestaurantProvider(
            new HttpClient(handler),
            Options.Create(new RestaurantCatalogOptions
            {
                NominatimBaseUrl = "https://nominatim.test",
                NominatimRequestDelayMilliseconds = 0,
            }));

        await Assert.ThrowsAsync<TaskCanceledException>(() =>
            provider.FetchSnapshotAsync("Beirut", CancellationToken.None));
    }

    [Fact]
    public async Task File_source_returns_null_when_disabled()
    {
        var source = new FileRestaurantCatalogSource(
            Options.Create(new RestaurantCatalogOptions { UseFileSnapshot = false }),
            new StubHostEnvironment(),
            NullLogger<FileRestaurantCatalogSource>.Instance);
        Assert.Null(await source.LoadSnapshotAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Snapshot_file_on_disk_validates()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "Data",
            "RestaurantCatalog",
            "beirut-osm-snapshot.json"));
        Assert.True(File.Exists(path), $"Expected snapshot at {path}");
        await using var stream = File.OpenRead(path);
        var snapshot = await JsonSerializer.DeserializeAsync<RestaurantCatalogSnapshotDocument>(
            stream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var validation = RestaurantCatalogValidator.Validate(snapshot);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
        Assert.True(snapshot!.Restaurants.Count >= 10);
        Assert.All(snapshot.Restaurants, item => Assert.Empty(item.Dishes));
    }

    private static RestaurantCatalogSnapshotDocument MinimalBeirutSnapshot() =>
        new()
        {
            SchemaVersion = 1,
            Provider = "openstreetmap-nominatim",
            License = "ODbL-1.0",
            Attribution = "© OpenStreetMap contributors",
            AttributionUrl = "https://www.openstreetmap.org/copyright",
            SearchArea = "Beirut, Lebanon",
            Notes =
            [
                "Menus, ingredients, allergens, macronutrients, and prices are not provided by this source and remain unknown.",
            ],
            Restaurants =
            [
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = Guid.Parse("11111111-1111-4111-8111-111111111111"),
                    Name = "Abu Naim Restaurant",
                    Location = "Omar Ben Abdel Aziz, Ras Beirut, Beirut, Lebanon",
                    ExternalReference = "osm:node/2349777072",
                    SourceUrl = "https://www.openstreetmap.org/node/2349777072",
                    Dishes = [],
                },
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = Guid.Parse("22222222-2222-4222-8222-222222222222"),
                    Name = "Barbar",
                    Location = "Rue de Baalbek, El Hamra, Ras Beirut, Beirut, Lebanon",
                    ExternalReference = "osm:node/999",
                    Dishes = [],
                },
            ],
        };

    private sealed class StaticRestaurantCatalogSource(RestaurantCatalogSnapshotDocument snapshot) : IRestaurantCatalogSource
    {
        public string ProviderName => snapshot.Provider;
        public Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult<RestaurantCatalogSnapshotDocument?>(snapshot);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
