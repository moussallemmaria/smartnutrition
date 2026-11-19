using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Restaurants;
using Xunit;

namespace SmartNutrition.Tests;

public class TravelEatMenuProviderTests
{
    [Fact]
    public void Normalizer_skips_demo_and_diagnostic_rows()
    {
        var items = LoadFixture();
        var normalized = TravelEatMenuNormalizer.NormalizeDataset(items, "dataset-test", null, "en");
        Assert.Equal(2, normalized.Dishes.Count);
        Assert.DoesNotContain(normalized.Dishes, dish => dish.Name.Contains("Demo", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Normalizer_preserves_nutrition_ranges_and_arabic_display_names()
    {
        var items = LoadFixture();
        var normalized = TravelEatMenuNormalizer.NormalizeDataset(items, "dataset-test", null, "ar");
        var chicken = Assert.Single(normalized.Dishes, dish => dish.Name.Contains("Chicken", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("500-700 kcal", chicken.Calories?.Raw);
        Assert.Equal(500m, chicken.Calories?.Min);
        Assert.Equal(700m, chicken.Calories?.Max);
        Assert.Contains(chicken.Ingredients, item => item.DisplayName == "دجاج");
        Assert.Contains(chicken.AllergenEstimates, item => item.MappedCatalogAllergenName == "Milk" && item.Confidence == "high");
        Assert.Equal(1, chicken.AllergenEstimates.Count(item =>
            string.Equals(item.MappedCatalogAllergenName, "Milk", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(MenuDataProvenance.AiEstimated, chicken.Provenance);
    }

    [Fact]
    public void Normalizer_merges_dish_and_ingredient_allergens_keeping_strongest_confidence()
    {
        var item = new TravelEatRawItem
        {
            RecordType = "DISH",
            Name = "Beef Burger",
            Price = "450,000 LBP",
            Allergens = "Gluten, Eggs, gluten",
            Ingredients =
            [
                new TravelEatIngredient
                {
                    Name = "bun",
                    DisplayName = "Bun",
                    Allergens =
                    [
                        new TravelEatAllergenFlag { Name = "gluten", Confidence = "high" },
                        new TravelEatAllergenFlag { Name = "eggs", Confidence = "medium" },
                    ],
                },
                new TravelEatIngredient
                {
                    Name = "cheese",
                    DisplayName = "Cheese",
                    Allergens =
                    [
                        new TravelEatAllergenFlag { Name = "Milk", Confidence = "low" },
                        new TravelEatAllergenFlag { Name = "milk", Confidence = "high" },
                    ],
                },
            ],
        };

        var dish = Assert.Single(
            TravelEatMenuNormalizer.NormalizeDataset([item], "ds", null, "en").Dishes);

        Assert.Equal(450000m, dish.Price);
        Assert.Equal("LBP", dish.Currency);
        Assert.Equal("450,000 LBP", dish.PriceRaw);
        Assert.Equal(3, dish.AllergenEstimates.Count);
        Assert.Contains(dish.AllergenEstimates, a => a.MappedCatalogAllergenName == "Gluten" && a.Confidence == "high");
        Assert.Contains(dish.AllergenEstimates, a => a.MappedCatalogAllergenName == "Eggs" && a.Confidence == "medium");
        Assert.Contains(dish.AllergenEstimates, a => a.MappedCatalogAllergenName == "Milk" && a.Confidence == "high");
        Assert.DoesNotContain(dish.AllergenEstimates, a => a.Confidence == "low");

        // Ingredient-level associations remain on the ingredient for provenance.
        var bun = Assert.Single(dish.Ingredients, i => i.Name == "bun");
        Assert.Equal(2, bun.Allergens.Count);
        Assert.Contains(bun.Allergens, a => a.MappedCatalogAllergenName == "Gluten" && a.Confidence == "high");
    }

    [Fact]
    public void MergeAllergenDocuments_keeps_unknown_confidence_weaker_than_named_levels()
    {
        var merged = TravelEatMenuNormalizer.MergeAllergenDocuments(
        [
            new RestaurantCatalogAllergenDocument
            {
                Name = "wheat",
                MappedCatalogAllergenName = "Gluten",
                Confidence = null,
                Provenance = "AiEstimated",
            },
            new RestaurantCatalogAllergenDocument
            {
                Name = "Gluten",
                MappedCatalogAllergenName = "Gluten",
                Confidence = "low",
                Provenance = "AiEstimated",
            },
            new RestaurantCatalogAllergenDocument
            {
                Name = "Fish",
                MappedCatalogAllergenName = "Fish",
                Confidence = "medium",
                Provenance = "AiEstimated",
            },
            new RestaurantCatalogAllergenDocument
            {
                Name = "fish",
                MappedCatalogAllergenName = "Fish",
                Confidence = "HIGH",
                Provenance = "AiEstimated",
            },
        ]);

        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, a => a.MappedCatalogAllergenName == "Gluten" && a.Confidence == "low");
        Assert.Contains(merged, a => a.MappedCatalogAllergenName == "Fish" && a.Confidence == "HIGH");
    }

    [Fact]
    public void Merger_dedupes_allergen_estimates_without_dropping_allergen_ids()
    {
        var glutenId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var eggsId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var snapshot = new RestaurantCatalogSnapshotDocument
        {
            SchemaVersion = 1,
            Provider = "test",
            License = "ODbL-1.0",
            Attribution = "test",
            Restaurants =
            [
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee"),
                    Name = "Test",
                    Location = "Beirut",
                    ExternalReference = "osm:node/1",
                    Dishes =
                    [
                        new RestaurantCatalogDishDocument
                        {
                            DishId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"),
                            Name = "Burger",
                            AllergenEstimates =
                            [
                                new RestaurantCatalogAllergenDocument
                                {
                                    Name = "gluten",
                                    MappedCatalogAllergenName = "Gluten",
                                    Confidence = "medium",
                                },
                                new RestaurantCatalogAllergenDocument
                                {
                                    Name = "Gluten",
                                    MappedCatalogAllergenName = "Gluten",
                                    Confidence = "high",
                                },
                                new RestaurantCatalogAllergenDocument
                                {
                                    Name = "eggs",
                                    MappedCatalogAllergenName = "Eggs",
                                    Confidence = "medium",
                                },
                            ],
                            Ingredients =
                            [
                                new RestaurantCatalogIngredientDocument
                                {
                                    Name = "bun",
                                    Allergens =
                                    [
                                        new RestaurantCatalogAllergenDocument
                                        {
                                            Name = "gluten",
                                            MappedCatalogAllergenName = "Gluten",
                                            Confidence = "high",
                                        },
                                    ],
                                },
                            ],
                        },
                    ],
                },
            ],
        };

        var merged = RestaurantCatalogMerger.Merge(
            [],
            [],
            new Dictionary<Guid, HashSet<Guid>>(),
            snapshot,
            menuOverlays: null,
            allergenNameToId: new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase)
            {
                ["Gluten"] = glutenId,
                ["Eggs"] = eggsId,
            });

        var dish = Assert.Single(merged.Dishes);
        Assert.Equal(2, dish.AllergenEstimates.Count);
        Assert.Contains(dish.AllergenEstimates, a => a.MappedCatalogAllergenName == "Gluten" && a.Confidence == "high");
        Assert.Contains(dish.AllergenEstimates, a => a.MappedCatalogAllergenName == "Eggs" && a.Confidence == "medium");
        Assert.Equal(2, dish.AllergenIds.Count);
        Assert.Contains(glutenId, dish.AllergenIds);
        Assert.Contains(eggsId, dish.AllergenIds);
        Assert.Single(Assert.Single(dish.Ingredients).Allergens);
    }

    [Fact]
    public void ParsePrice_supports_usd_lbp_thousands_and_rejects_currency_less_amounts()
    {
        Assert.Equal((18m, "USD"), TravelEatMenuNormalizer.ParsePrice("18 USD"));
        Assert.Equal((18m, "USD"), TravelEatMenuNormalizer.ParsePrice("$18"));
        Assert.Equal((120000m, "LBP"), TravelEatMenuNormalizer.ParsePrice("120000 LBP"));
        Assert.Equal((450000m, "LBP"), TravelEatMenuNormalizer.ParsePrice("450,000 LBP"));
        Assert.Equal((500000m, "LBP"), TravelEatMenuNormalizer.ParsePrice("500,000 LBP"));
        Assert.Equal((11.49m, "EUR"), TravelEatMenuNormalizer.ParsePrice("11,49€"));
        Assert.Equal((null, null), TravelEatMenuNormalizer.ParsePrice("about twenty"));
        Assert.Equal((null, null), TravelEatMenuNormalizer.ParsePrice("450,000"));
    }

    [Fact]
    public void Merger_repares_price_from_PriceRaw_for_misparsed_thousands()
    {
        var snapshot = new RestaurantCatalogSnapshotDocument
        {
            SchemaVersion = 1,
            Provider = "test",
            License = "ODbL-1.0",
            Attribution = "test",
            Restaurants =
            [
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee"),
                    Name = "Barbar",
                    Location = "Beirut",
                    ExternalReference = "osm:node/1",
                    Dishes =
                    [
                        new RestaurantCatalogDishDocument
                        {
                            DishId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"),
                            Name = "Beef Burger",
                            // Simulate older overlay that stored 450 instead of 450000.
                            Price = 450m,
                            Currency = "LBP",
                            PriceRaw = "450,000 LBP",
                        },
                        new RestaurantCatalogDishDocument
                        {
                            DishId = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc"),
                            Name = "Armenian Mante",
                            Price = 18m,
                            Currency = "USD",
                            PriceRaw = "$18",
                        },
                        new RestaurantCatalogDishDocument
                        {
                            DishId = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd"),
                            Name = "Mystery Plate",
                            Price = null,
                            Currency = null,
                            PriceRaw = null,
                        },
                    ],
                },
            ],
        };

        var merged = RestaurantCatalogMerger.Merge(
            [],
            [],
            new Dictionary<Guid, HashSet<Guid>>(),
            snapshot);

        var burger = Assert.Single(merged.Dishes, dish => dish.Name == "Beef Burger");
        Assert.Equal(450000m, burger.Price);
        Assert.Equal("LBP", burger.Currency);
        Assert.Equal("450,000 LBP", burger.PriceRaw);

        var mante = Assert.Single(merged.Dishes, dish => dish.Name == "Armenian Mante");
        Assert.Equal(18m, mante.Price);
        Assert.Equal("USD", mante.Currency);
        Assert.Equal("$18", mante.PriceRaw);

        var mystery = Assert.Single(merged.Dishes, dish => dish.Name == "Mystery Plate");
        Assert.Null(mystery.Price);
        Assert.Null(mystery.Currency);
    }

    [Fact]
    public void Normalizer_flags_missing_resolved_place_url()
    {
        var items = LoadFixture().Where(item => item.Name == "Tomato Test Salad").ToList();
        var normalized = TravelEatMenuNormalizer.NormalizeDataset(items, "dataset-test", null, "en");
        Assert.Contains(normalized.ReviewFlags, flag => flag.Contains("resolvedPlaceUrl", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Deduplicate_keeps_single_external_dish_key()
    {
        var items = LoadFixture().Where(TravelEatMenuNormalizer.IsImportableDish).ToList();
        items.Add(items[0]);
        var normalized = TravelEatMenuNormalizer.NormalizeDataset(items, "dataset-test", null, "en");
        Assert.Equal(2, normalized.Dishes.Count);
    }

    [Fact]
    public async Task Provider_paginates_dataset_items()
    {
        var page1 = JsonSerializer.Serialize(new[] { new { recordType = "DISH", name = "A", price = "1 USD" } });
        var page2 = JsonSerializer.Serialize(new[] { new { recordType = "DISH", name = "B", price = "2 USD" } });
        var calls = 0;
        var handler = new StubHandler(request =>
        {
            calls++;
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            if (calls == 1)
            {
                response.Content = new StringContent(page1, Encoding.UTF8, "application/json");
                response.Headers.Add("X-Apify-Pagination-Total", "2");
                response.Headers.Add("X-Apify-Pagination-Count", "1");
            }
            else
            {
                response.Content = new StringContent(page2, Encoding.UTF8, "application/json");
                response.Headers.Add("X-Apify-Pagination-Total", "2");
                response.Headers.Add("X-Apify-Pagination-Count", "1");
            }

            return response;
        });

        var provider = CreateProvider(handler);
        var items = await provider.FetchDatasetItemsAsync("ds1", CancellationToken.None);
        Assert.Equal(2, items.Count);
        Assert.True(calls >= 2);
    }

    [Fact]
    public async Task Provider_rejects_corrupt_or_short_api_token_before_http()
    {
        var calls = 0;
        var provider = CreateProvider(
            new StubHandler(_ =>
            {
                calls++;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }),
            apiToken: "x");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.FetchDatasetItemsAsync("ds1", CancellationToken.None));
        Assert.Contains("not a valid Apify API token", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Provider_surfaces_apify_error_type_and_message_on_failure()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            ReasonPhrase = "Bad Request",
            Content = new StringContent(
                """{"error":{"type":"invalid-input","message":"Invalid query parameter: format."}}""",
                Encoding.UTF8,
                "application/json"),
        });

        var provider = CreateProvider(handler);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            provider.FetchDatasetItemsAsync("ds1", CancellationToken.None));
        Assert.Contains("error.type=invalid-input", ex.Message, StringComparison.Ordinal);
        Assert.Contains("error.message=Invalid query parameter: format.", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("apify_api_", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Provider_surfaces_empty_error_body_hint_on_failure()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            ReasonPhrase = "Bad Request",
            Content = new StringContent(string.Empty),
        });

        var provider = CreateProvider(handler);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            provider.FetchDatasetItemsAsync("ds1", CancellationToken.None));
        Assert.Contains("No Apify error body returned", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("400", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Provider_refuses_start_when_disabled()
    {
        var provider = CreateProvider(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)), allowStart: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.StartActorRunAsync(
                new TravelEatActorInput { PlaceUrls = ["https://maps.example.test"] },
                CancellationToken.None));
    }

    [Fact]
    public async Task Provider_failed_run_status_blocks_import()
    {
        var handler = new StubHandler(_ =>
        {
            var body = """{"data":{"id":"run1","status":"FAILED","defaultDatasetId":"ds1"}}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        });
        var provider = CreateProvider(handler);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.FetchRunItemsAsync("run1", CancellationToken.None));
    }

    [Fact]
    public async Task Menu_import_file_writes_overlay_without_database()
    {
        var root = Path.Combine(Path.GetTempPath(), "sn-menu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Data", "RestaurantCatalog", "menus"));
        var fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "TravelEat", "sample-dataset-items.json");
        if (!File.Exists(fixture))
        {
            fixture = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "Fixtures", "TravelEat", "sample-dataset-items.json"));
        }

        var osm = new RestaurantCatalogSnapshotDocument
        {
            SchemaVersion = 1,
            Provider = "openstreetmap-nominatim",
            License = "ODbL-1.0",
            Attribution = "© OpenStreetMap contributors",
            Restaurants =
            [
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee"),
                    Name = "Test Bistro",
                    Location = "Beirut",
                    ExternalReference = "osm:node/1",
                    Latitude = 33.8,
                    Longitude = 35.5,
                },
            ],
        };

        var source = new StaticSnapshotSource(osm);
        var provider = CreateProvider(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var service = new RestaurantMenuImportService(
            provider,
            source,
            new StubHost(root),
            Options.Create(new ApifyOptions { MenusDirectory = Path.Combine(root, "Data", "RestaurantCatalog", "menus") }),
            Options.Create(new RestaurantCatalogOptions { SnapshotPath = "missing.json" }),
            NullLogger<RestaurantMenuImportService>.Instance);

        var result = await service.ImportFileAsync(fixture, "Test Bistro", null, "en", CancellationToken.None);
        Assert.True(result.Succeeded, result.Message);
        Assert.True(result.DishesUpserted >= 1);
        var overlayPath = Directory.EnumerateFiles(Path.Combine(root, "Data", "RestaurantCatalog", "menus"), "*.json").Single();
        var overlay = JsonSerializer.Deserialize<RestaurantMenuOverlayDocument>(
            await File.ReadAllTextAsync(overlayPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.Equal("matched", overlay!.MatchStatus);
        Assert.Contains(overlay.Dishes, dish => dish.Name.Contains("Chicken", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Start_paid_run_requires_confirm_flag()
    {
        var service = new RestaurantMenuImportService(
            CreateProvider(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)), allowStart: true),
            new EmptyRestaurantCatalogSource(),
            new StubHost(Path.GetTempPath()),
            Options.Create(new ApifyOptions { AllowStartActorRun = true, ApiToken = "test-token" }),
            Options.Create(new RestaurantCatalogOptions()),
            NullLogger<RestaurantMenuImportService>.Instance);

        var refused = await service.StartPaidRunAsync("https://maps.example.test", "en", confirmPaidRun: false, CancellationToken.None);
        Assert.False(refused.Succeeded);
        Assert.Contains("confirm-paid-run", refused.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static List<TravelEatRawItem> LoadFixture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "TravelEat", "sample-dataset-items.json");
        if (!File.Exists(path))
        {
            path = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "Fixtures", "TravelEat", "sample-dataset-items.json"));
        }

        return JsonSerializer.Deserialize<List<TravelEatRawItem>>(
            File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    private static ApifyTravelEatMenuProvider CreateProvider(
        HttpMessageHandler handler,
        bool allowStart = true,
        string apiToken = "apify_api_test_token_not_real_000") =>
        new(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.apify.test") },
            Options.Create(new ApifyOptions
            {
                ApiToken = apiToken,
                ActorId = "traveleat/google-maps-menu-scraper-managed",
                BaseUrl = "https://api.apify.test/v2",
                DatasetPageSize = 1,
                AllowStartActorRun = allowStart,
            }),
            NullLogger<ApifyTravelEatMenuProvider>.Instance);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class StaticSnapshotSource(RestaurantCatalogSnapshotDocument snapshot) : IRestaurantCatalogSource
    {
        public string ProviderName => "test";
        public Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult<RestaurantCatalogSnapshotDocument?>(snapshot);
    }

    private sealed class StubHost(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
