using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Restaurants;
using Xunit;

namespace SmartNutrition.Tests;

// FR-028 (revised): budget-based restaurant meal recommendations from menu prices.
public partial class BudgetOptimizationServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-20T10:00:00Z");
    private static readonly DateOnly BeirutToday = new(2026, 11, 20);

    [Fact]
    public async Task Free_access_is_Basic_and_Premium_is_Advanced()
    {
        var free = await TestDb.CreateAsync();
        var freeAccess = await free.CreateBudgetService(Now).GetAccessAsync(free.UserId, CancellationToken.None);
        Assert.Equal("Basic", freeAccess.Value!.AccessMode);
        Assert.False(freeAccess.Value.IsAdvanced);

        var premium = await TestDb.CreateAsync();
        await premium.AddSubscriptionAsync("Premium");
        var premiumAccess = await premium.CreateBudgetService(Now).GetAccessAsync(premium.UserId, CancellationToken.None);
        Assert.Equal("Advanced", premiumAccess.Value!.AccessMode);
        Assert.True(premiumAccess.Value.IsAdvanced);
    }

    [Fact]
    public async Task Missing_budget_returns_explanatory_notes_without_dishes()
    {
        var database = await TestDb.CreateAsync();
        var result = await database.CreateBudgetService(Now, UsdCatalog()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Empty(result.Value!.Dishes);
        Assert.Contains(result.Value.Notes, note => note.Contains("budget", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task OneMeal_returns_only_dishes_at_or_below_daily_budget()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 20m, "USD");
        var result = await database.CreateBudgetService(Now, UsdCatalog()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal("OneMeal", result.Value!.Mode);
        Assert.NotEmpty(result.Value.Dishes);
        Assert.All(result.Value.Dishes, dish =>
        {
            Assert.True(dish.Price <= 20m);
            Assert.Equal("USD", dish.Currency);
        });
        Assert.DoesNotContain(result.Value.Dishes, dish => dish.DishName == "Expensive Steak");
    }

    [Fact]
    public async Task Currency_mismatch_excludes_LBP_dishes_from_USD_budget()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 500000m, "USD");
        var result = await database.CreateBudgetService(Now, MixedCurrencyCatalog()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.All(result.Value!.Dishes, dish => Assert.Equal("USD", dish.Currency));
        Assert.True(result.Value.ExcludedCurrencyMismatchDishCount >= 1);
    }

    [Fact]
    public async Task Missing_price_never_treated_as_zero_or_recommended()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 50m, "USD");
        var result = await database.CreateBudgetService(Now, CatalogWithUnpriced()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);

        Assert.DoesNotContain(result.Value!.Dishes, dish => dish.DishName == "Mystery Plate");
        Assert.True(result.Value.ExcludedMissingPriceDishCount >= 1);
    }

    [Fact]
    public async Task Allergy_and_dislike_filters_exclude_conflicting_dishes()
    {
        var database = await TestDb.CreateAsync(allergen: "Milk");
        await SetBudgetAsync(database, 50m, "USD");
        await AddDislikeAsync(database, "burger");
        var result = await database.CreateBudgetService(Now, UsdCatalogWithMilkAndBurger()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);

        Assert.DoesNotContain(result.Value!.Dishes, dish => dish.DishName.Contains("Cheese", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(result.Value.Dishes, dish => dish.DishName.Contains("Burger", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Value.Dishes, dish => dish.DishName == "Grilled Chicken");
    }

    [Fact]
    public async Task MultipleMeals_combinations_never_exceed_budget_and_avoid_duplicate_dishes()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 40m, "USD");
        var result = await database.CreateBudgetService(Now, UsdCatalog()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "MultipleMeals" },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal("MultipleMeals", result.Value!.Mode);
        Assert.NotEmpty(result.Value.Combinations);
        Assert.All(result.Value.Combinations, combo =>
        {
            Assert.True(combo.TotalPrice <= 40m);
            Assert.Equal(40m - combo.TotalPrice, combo.RemainingBudget);
            Assert.Equal("USD", combo.Currency);
            Assert.Equal(combo.Slots.Count, combo.Slots.Select(slot => slot.Dish.DishId).Distinct().Count());
            Assert.True(combo.Slots.Count >= 2);
        });
    }

    [Fact]
    public async Task MultipleMeals_with_insufficient_dishes_returns_empty_combinations()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 10m, "USD");
        var result = await database.CreateBudgetService(Now, SingleCheapDishCatalog()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "MultipleMeals" },
            CancellationToken.None);

        Assert.Empty(result.Value!.Combinations);
        Assert.Contains(result.Value.Notes, note => note.Contains("combination", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Invalid_mode_is_rejected()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 20m, "USD");
        var result = await database.CreateBudgetService(Now, UsdCatalog()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "SomethingElse" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, result.Outcome);
    }

    [Fact]
    public async Task Expired_Premium_falls_back_to_Basic()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.SetSubscriptionStatusAsync("Expired", BeirutToday.AddDays(-1));
        var access = await database.CreateBudgetService(Now).GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal("Basic", access.Value!.AccessMode);
    }

    [Fact]
    public async Task Unknown_user_is_NotFound()
    {
        var database = await TestDb.CreateAsync();
        var result = await database.CreateBudgetService(Now, UsdCatalog()).RecommendAsync(
            Guid.NewGuid(),
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task Premium_Advanced_returns_ranked_one_meal_results()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await SetBudgetAsync(database, 50m, "USD");
        var result = await database.CreateBudgetService(Now, UsdCatalog()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);

        Assert.True(result.Value!.Access.IsAdvanced);
        Assert.NotEmpty(result.Value.Dishes);
        Assert.Contains(result.Value.Dishes[0].Reasons, reason => reason.Contains("Advanced", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("budget", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task LBP_budget_matches_only_LBP_menu_prices()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 500000m, "LBP");
        var result = await database.CreateBudgetService(Now, MixedCurrencyCatalog()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.All(result.Value!.Dishes, dish => Assert.Equal("LBP", dish.Currency));
        Assert.Contains(result.Value.Dishes, dish => dish.DishName == "LBP Burger");
        Assert.DoesNotContain(result.Value.Dishes, dish => dish.DishName == "USD Salad");
    }

    [Fact]
    public async Task Missing_budget_currency_excludes_all_priced_dishes()
    {
        var database = await TestDb.CreateAsync();
        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.DailyBudget = 20m;
            profile.BudgetCurrency = null;
            await db.SaveChangesAsync();
        }

        var result = await database.CreateBudgetService(Now, UsdCatalog()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);

        Assert.Empty(result.Value!.Dishes);
        Assert.Contains(result.Value.Notes, note => note.Contains("currency", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Empty_catalog_returns_clear_notes_without_fabricated_dishes()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 20m, "USD");
        var result = await database.CreateBudgetService(Now).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);

        Assert.Empty(result.Value!.Dishes);
        Assert.Empty(result.Value.Combinations);
        Assert.Contains(result.Value.Notes, note => note.Contains("menu", StringComparison.OrdinalIgnoreCase)
            || note.Contains("restaurant", StringComparison.OrdinalIgnoreCase)
            || note.Contains("available", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Dish_without_nutrition_can_still_appear_with_missing_data_notes()
    {
        var database = await TestDb.CreateAsync();
        await SetBudgetAsync(database, 20m, "USD");
        var result = await database.CreateBudgetService(Now, CatalogWithPricedNoNutrition()).RecommendAsync(
            database.UserId,
            new BudgetRecommendRequest { Mode = "OneMeal" },
            CancellationToken.None);

        Assert.Contains(result.Value!.Dishes, dish => dish.DishName == "Priced Plain Plate");
        var dish = result.Value.Dishes.Single(item => item.DishName == "Priced Plain Plate");
        Assert.Null(dish.EstimatedCalories);
        Assert.NotEmpty(dish.MissingDataNotes);
    }

    private static RestaurantCatalogSnapshotDocument UsdCatalog() =>
        Snapshot(
            ("Harbor", "Beirut",
            [
                Dish("11111111-1111-4111-8111-111111111111", "Grilled Chicken", 12m, "USD", 450m, 40m),
                Dish("22222222-2222-4222-8222-222222222222", "Veggie Bowl", 9m, "USD", 380m, 18m),
                Dish("33333333-3333-4333-8333-333333333333", "Expensive Steak", 45m, "USD", 900m, 55m),
                Dish("44444444-4444-4444-8444-444444444444", "Fish Plate", 18m, "USD", 520m, 35m),
                Dish("55555555-5555-4555-8555-555555555555", "Lentil Soup", 7m, "USD", 250m, 12m),
            ]));

    private static RestaurantCatalogSnapshotDocument MixedCurrencyCatalog() =>
        Snapshot(
            ("Harbor", "Beirut",
            [
                Dish("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa", "USD Salad", 10m, "USD", 300m, 10m),
                Dish("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb", "LBP Burger", 450000m, "LBP", 550m, 30m),
            ]));

    private static RestaurantCatalogSnapshotDocument CatalogWithUnpriced() =>
        Snapshot(
            ("Harbor", "Beirut",
            [
                Dish("cccccccc-cccc-4ccc-8ccc-cccccccccccc", "Priced Salad", 8m, "USD", 280m, 8m),
                new RestaurantCatalogDishDocument
                {
                    DishId = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd"),
                    Name = "Mystery Plate",
                    EstimatedCalories = 400m,
                },
            ]));

    private static RestaurantCatalogSnapshotDocument SingleCheapDishCatalog() =>
        Snapshot(
            ("Harbor", "Beirut",
            [
                Dish("eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee", "Only Dish", 5m, "USD", 300m, 20m),
            ]));

    private static RestaurantCatalogSnapshotDocument CatalogWithPricedNoNutrition() =>
        Snapshot(
            ("Harbor", "Beirut",
            [
                new RestaurantCatalogDishDocument
                {
                    DishId = Guid.Parse("f1f1f1f1-f1f1-4f1f-8f1f-f1f1f1f1f1f1"),
                    Name = "Priced Plain Plate",
                    DisplayName = "Priced Plain Plate",
                    Price = 8m,
                    Currency = "USD",
                    PriceRaw = "8 USD",
                },
            ]));

    private static RestaurantCatalogSnapshotDocument UsdCatalogWithMilkAndBurger()
    {
        var milkId = Guid.Parse("a0000001-0000-4000-8000-000000000001"); // overwritten in test after EnsureCreated
        return Snapshot(
            ("Harbor", "Beirut",
            [
                new RestaurantCatalogDishDocument
                {
                    DishId = Guid.Parse("12121212-1212-4121-8121-121212121212"),
                    Name = "Cheese Pasta",
                    Price = 14m,
                    Currency = "USD",
                    EstimatedCalories = 700m,
                    AllergenEstimates =
                    [
                        new RestaurantCatalogAllergenDocument
                        {
                            Name = "Milk",
                            MappedCatalogAllergenName = "Milk",
                            Confidence = "high",
                        },
                    ],
                },
                new RestaurantCatalogDishDocument
                {
                    DishId = Guid.Parse("13131313-1313-4131-8131-131313131313"),
                    Name = "Beef Burger",
                    Price = 15m,
                    Currency = "USD",
                    EstimatedCalories = 650m,
                    Ingredients =
                    [
                        new RestaurantCatalogIngredientDocument { Name = "beef burger patty", DisplayName = "Burger" },
                    ],
                },
                Dish("14141414-1414-4141-8141-141414141414", "Grilled Chicken", 12m, "USD", 450m, 40m),
            ]));
    }

    private static RestaurantCatalogDishDocument Dish(
        string id,
        string name,
        decimal price,
        string currency,
        decimal calories,
        decimal protein) =>
        new()
        {
            DishId = Guid.Parse(id),
            Name = name,
            DisplayName = name,
            Price = price,
            Currency = currency,
            PriceRaw = $"{price} {currency}",
            EstimatedCalories = calories,
            ProteinG = protein,
        };

    private static RestaurantCatalogSnapshotDocument Snapshot(
        params (string Name, string Location, RestaurantCatalogDishDocument[] Dishes)[] restaurants) =>
        new()
        {
            SchemaVersion = 1,
            Provider = "test",
            License = "ODbL-1.0",
            Attribution = OsmAttribution(),
            AttributionUrl = "https://www.openstreetmap.org/copyright",
            Restaurants = restaurants.Select((restaurant, index) => new RestaurantCatalogRestaurantDocument
            {
                RestaurantId = Guid.Parse($"a100000{index + 1}-0000-4000-8000-00000000000{index + 1}"),
                Name = restaurant.Name,
                Location = restaurant.Location,
                ExternalReference = $"osm:node/{1000 + index}",
                Dishes = restaurant.Dishes.ToList(),
            }).ToList(),
        };

    private static string OsmAttribution() => "© OpenStreetMap contributors";

    private static async Task SetBudgetAsync(TestDb database, decimal dailyBudget, string currency)
    {
        await using var db = database.CreateContext();
        var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
        profile.DailyBudget = dailyBudget;
        profile.BudgetCurrency = currency;
        await db.SaveChangesAsync();
    }

    private static async Task AddDislikeAsync(TestDb database, string customName)
    {
        await using var db = database.CreateContext();
        db.UserFoodDislikes.Add(new UserFoodDislike
        {
            DislikeID = Guid.NewGuid(),
            UserID = database.UserId,
            CustomName = customName,
        });
        await db.SaveChangesAsync();
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StaticCatalogSource(RestaurantCatalogSnapshotDocument snapshot) : IRestaurantCatalogSource
    {
        public string ProviderName => snapshot.Provider;
        public Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult<RestaurantCatalogSnapshotDocument?>(snapshot);
    }

    private sealed class EmptyCatalogSource : IRestaurantCatalogSource
    {
        public string ProviderName => "empty";
        public Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult<RestaurantCatalogSnapshotDocument?>(null);
    }

    private sealed class TestDb : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<TestDb> CreateAsync(string? allergen = null)
        {
            var database = new TestDb();
            await using (var db = database.CreateContext())
            {
                await db.Database.EnsureCreatedAsync();
                db.Users.Add(new User
                {
                    UserID = database.UserId,
                    FullName = "Budget Tester",
                    Email = $"{database.UserId:N}@example.test",
                    Role = "User",
                    CreatedAt = Now.UtcDateTime
                });
                db.UserProfiles.Add(new UserProfile
                {
                    UserID = database.UserId,
                    DateOfBirth = new DateOnly(1996, 5, 1),
                    Gender = "Female",
                    HeightCm = 165m,
                    WeightKg = 65m,
                    ActivityLevel = "ModeratelyActive",
                    WorkoutType = "Mixed",
                    Goal = "LoseWeight",
                    PreferredMealsPerDay = 3,
                    TimeZone = "Asia/Beirut"
                });

                if (allergen is not null)
                {
                    var id = (await db.Allergens.SingleAsync(item => item.Name == allergen)).AllergenID;
                    db.UserAllergies.Add(new UserAllergy { UserID = database.UserId, AllergenID = id });
                }

                await db.SaveChangesAsync();
            }

            var assessments = new NutritionAssessmentService(database, new FixedTimeProvider(Now), new NutritionCalculator());
            Assert.Equal(
                NutritionAssessmentOutcome.Success,
                (await assessments.CalculateAndPersistAsync(database.UserId, CancellationToken.None)).Outcome);
            return database;
        }

        public BudgetOptimizationService CreateBudgetService(
            DateTimeOffset now,
            RestaurantCatalogSnapshotDocument? snapshot = null) =>
            new(
                this,
                new FixedTimeProvider(now),
                snapshot is null ? new EmptyCatalogSource() : new StaticCatalogSource(snapshot),
                PassthroughPlanAccessLoader.Instance);

        public async Task AddSubscriptionAsync(string planCode)
        {
            await using var db = CreateContext();
            var plan = await db.SubscriptionPlans.SingleAsync(item => item.Code == planCode);
            db.Subscriptions.Add(new Subscription
            {
                SubscriptionID = Guid.NewGuid(),
                UserID = UserId,
                SubscriptionPlanID = plan.SubscriptionPlanID,
                StartDate = BeirutToday.AddDays(-10),
                EndDate = BeirutToday.AddDays(30),
                Status = "Active"
            });
            await db.SaveChangesAsync();
        }

        public async Task SetSubscriptionStatusAsync(string status, DateOnly? endDate = null)
        {
            await using var db = CreateContext();
            var subscription = await db.Subscriptions.SingleAsync(item => item.UserID == UserId);
            subscription.Status = status;
            if (endDate is not null)
            {
                subscription.EndDate = endDate.Value;
            }

            await db.SaveChangesAsync();
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }
}
