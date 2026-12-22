using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Restaurants;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Restaurants;
using Xunit;

namespace SmartNutrition.Tests;

// FR-027 restaurant recommendations from catalog dishes + caller profile.
public partial class RestaurantRecommendationServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-18T10:00:00Z");
    private static readonly DateOnly BeirutToday = new(2026, 11, 18);

    [Fact]
    public async Task Free_access_is_Limited_and_Premium_is_Advanced()
    {
        var free = await TestDb.CreateAsync();
        var freeAccess = await free.CreateService(Now).GetAccessAsync(free.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, freeAccess.Outcome);
        Assert.Equal("Limited", freeAccess.Value!.AccessMode);
        Assert.False(freeAccess.Value.IsAdvanced);
        Assert.Null(freeAccess.Value.UsageLimit);

        var premium = await TestDb.CreateAsync();
        await premium.AddSubscriptionAsync("Premium");
        var premiumAccess = await premium.CreateService(Now).GetAccessAsync(premium.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, premiumAccess.Outcome);
        Assert.Equal("Advanced", premiumAccess.Value!.AccessMode);
        Assert.True(premiumAccess.Value.IsAdvanced);
    }

    [Fact]
    public async Task Expired_and_cancelled_subscriptions_revert_to_Limited()
    {
        var expired = await TestDb.CreateAsync();
        await expired.AddSubscriptionAsync("Premium");
        await expired.SetSubscriptionStatusAsync("Expired", BeirutToday.AddDays(-1));
        Assert.Equal(
            "Limited",
            (await expired.CreateService(Now).GetAccessAsync(expired.UserId, CancellationToken.None)).Value!.AccessMode);

        var cancelled = await TestDb.CreateAsync();
        await cancelled.AddSubscriptionAsync("Premium");
        await cancelled.SetSubscriptionStatusAsync("Cancelled", BeirutToday.AddDays(10));
        Assert.Equal(
            "Limited",
            (await cancelled.CreateService(Now).GetAccessAsync(cancelled.UserId, CancellationToken.None)).Value!.AccessMode);
    }

    [Fact]
    public async Task Free_recommend_returns_restaurants_not_ranked_dishes()
    {
        var database = await TestDb.CreateAsync();
        await SeedCatalogAsync(database);

        var result = await database.CreateService(Now).RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest(),
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal("Limited", result.Value!.Mode);
        Assert.NotEmpty(result.Value.Restaurants);
        Assert.NotEmpty(result.Value.Dishes);
        Assert.NotNull(result.Value.UpgradePrompt);
    }

    [Fact]
    public async Task Premium_recommend_returns_ranked_dishes()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await SeedCatalogAsync(database);

        var result = await database.CreateService(Now).RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest(),
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal("Advanced", result.Value!.Mode);
        Assert.NotEmpty(result.Value.Dishes);
        Assert.Null(result.Value.UpgradePrompt);
    }

    [Fact]
    public async Task Allergen_dishes_are_excluded()
    {
        var database = await TestDb.CreateAsync(allergen: "Milk");
        await SeedCatalogAsync(database, dairyDish: true);

        var result = await database.CreateService(Now).RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest(),
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.True(result.Value!.ExcludedAllergenDishCount >= 1);
        Assert.DoesNotContain(
            result.Value.Restaurants.SelectMany(item => item.SampleDishNames),
            name => name.Contains("Cheese", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Explicit_dislikes_exclude_matching_dish_names_only()
    {
        var database = await TestDb.CreateAsync();
        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.PlanningPreferences = "I dislike tomatoes, cucumbers, olives, and pickles.";
            await db.SaveChangesAsync();
        }

        await SeedCatalogAsync(database, tomatoDish: true, cucumberSalad: true, grilledChicken: true);

        var result = await database.CreateService(Now).RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest(),
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.True(result.Value!.ExcludedDislikeDishCount >= 2);
        var names = result.Value.Restaurants.SelectMany(item => item.SampleDishNames).ToList();
        Assert.DoesNotContain(names, name => name.Contains("Tomato", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, name => name.Contains("Cucumber", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(names, name => name.Contains("Chicken", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Location_query_filters_restaurant_location()
    {
        var database = await TestDb.CreateAsync();
        await SeedCatalogAsync(database);

        var beirut = await database.CreateService(Now).RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest { LocationQuery = "Beirut" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, beirut.Outcome);
        Assert.All(beirut.Value!.Restaurants, item => Assert.Contains("Beirut", item.Location ?? "", StringComparison.OrdinalIgnoreCase));

        var empty = await database.CreateService(Now).RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest { LocationQuery = "Nowhereville" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, empty.Outcome);
        Assert.Empty(empty.Value!.Restaurants);
        Assert.Contains(empty.Value.Notes, note => note.Contains("search", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Advanced_budget_flag_uses_recorded_price_only()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.DailyBudget = 15m;
            profile.BudgetCurrency = "USD";
            await db.SaveChangesAsync();
        }

        await SeedCatalogAsync(database, pricedDishes: true);

        var result = await database.CreateService(Now).RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest(),
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var cheap = Assert.Single(result.Value!.Dishes, item => item.DishName.Contains("Chicken", StringComparison.OrdinalIgnoreCase));
        Assert.True(cheap.BudgetCompatible);
        var expensive = Assert.Single(result.Value.Dishes, item => item.DishName.Contains("Steak", StringComparison.OrdinalIgnoreCase));
        Assert.False(expensive.BudgetCompatible);
    }

    [Fact]
    public async Task Advanced_preserves_LBP_USD_and_missing_prices_without_FX()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        var restaurantId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");
        var source = new StaticCatalogSource(new RestaurantCatalogSnapshotDocument
        {
            SchemaVersion = 1,
            Provider = "test",
            License = "ODbL-1.0",
            Attribution = "test",
            Restaurants =
            [
                new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = restaurantId,
                    Name = "Price Sample Kitchen",
                    Location = "Beirut, Lebanon",
                    ExternalReference = "osm:node/price-sample",
                    Dishes =
                    [
                        new RestaurantCatalogDishDocument
                        {
                            DishId = Guid.Parse("11111111-1111-4111-8111-111111111111"),
                            Name = "Beef Burger",
                            EstimatedCalories = 550m,
                            ProteinG = 30m,
                            // Mis-parsed thousands in stored numeric; PriceRaw is authoritative.
                            Price = 450m,
                            Currency = "LBP",
                            PriceRaw = "450,000 LBP",
                        },
                        new RestaurantCatalogDishDocument
                        {
                            DishId = Guid.Parse("22222222-2222-4222-8222-222222222222"),
                            Name = "Armenian Mante",
                            EstimatedCalories = 480m,
                            ProteinG = 22m,
                            Price = 18m,
                            Currency = "USD",
                            PriceRaw = "$18",
                        },
                        new RestaurantCatalogDishDocument
                        {
                            DishId = Guid.Parse("33333333-3333-4333-8333-333333333333"),
                            Name = "Chef Special",
                            EstimatedCalories = 500m,
                            ProteinG = 25m,
                            Price = null,
                            Currency = null,
                            PriceRaw = null,
                        },
                    ],
                },
            ],
        });

        var result = await database.CreateService(Now, source).RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest(),
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal("Advanced", result.Value!.Mode);

        var lbp = Assert.Single(result.Value.Dishes, item => item.DishName == "Beef Burger");
        Assert.Equal(450000m, lbp.Price);
        Assert.Equal("LBP", lbp.Currency);
        Assert.Equal("450,000 LBP", lbp.PriceRaw);
        Assert.Null(lbp.BudgetCompatible);

        var usd = Assert.Single(result.Value.Dishes, item => item.DishName == "Armenian Mante");
        Assert.Equal(18m, usd.Price);
        Assert.Equal("USD", usd.Currency);
        Assert.Equal("$18", usd.PriceRaw);

        var missing = Assert.Single(result.Value.Dishes, item => item.DishName == "Chef Special");
        Assert.Null(missing.Price);
        Assert.Null(missing.Currency);
        Assert.Null(missing.PriceRaw);
        Assert.Contains(missing.MissingDataNotes, note => note.Contains("price", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Empty_catalog_returns_transparent_note_not_fabricated_rows()
    {
        var database = await TestDb.CreateAsync();
        var result = await database.CreateService(Now).RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest(),
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Empty(result.Value!.Restaurants);
        Assert.Empty(result.Value.Dishes);
        Assert.Contains(result.Value.Notes, note => note.Contains("catalog is empty", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task One_users_premium_does_not_change_another_users_access()
    {
        var premium = await TestDb.CreateAsync();
        await premium.AddSubscriptionAsync("Premium");
        var free = await TestDb.CreateAsync();

        Assert.True((await premium.CreateService(Now).GetAccessAsync(premium.UserId, CancellationToken.None)).Value!.IsAdvanced);
        Assert.False((await free.CreateService(Now).GetAccessAsync(free.UserId, CancellationToken.None)).Value!.IsAdvanced);
    }

    [Fact]
    public async Task Missing_prices_are_not_labeled_budget_compatible()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.DailyBudget = 20m;
            profile.BudgetCurrency = "USD";
            await db.SaveChangesAsync();
        }

        await SeedCatalogAsync(database, grilledChicken: true);

        var result = await database.CreateService(Now).RecommendAsync(
            database.UserId,
            new RestaurantRecommendRequest(),
            CancellationToken.None);

        var dish = Assert.Single(result.Value!.Dishes);
        Assert.Null(dish.BudgetCompatible);
        Assert.Contains(dish.MissingDataNotes, note => note.Contains("price", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task SeedCatalogAsync(
        TestDb database,
        bool dairyDish = false,
        bool tomatoDish = false,
        bool cucumberSalad = false,
        bool grilledChicken = true,
        bool pricedDishes = false)
    {
        await using var db = database.CreateContext();
        var restaurantId = Guid.Parse("a1000001-0000-4000-8000-000000000001");
        if (!await db.Restaurants.AnyAsync(item => item.RestaurantID == restaurantId))
        {
            db.Restaurants.Add(new Restaurant
            {
                RestaurantID = restaurantId,
                Name = "Harbor Kitchen",
                Location = "Beirut, Lebanon",
                ExternalReference = "seed:harbor"
            });
        }

        if (grilledChicken)
        {
            db.RestaurantDishes.Add(new RestaurantDish
            {
                DishID = Guid.NewGuid(),
                RestaurantID = restaurantId,
                Name = "Grilled Chicken Plate",
                EstimatedCalories = 520m,
                ProteinG = 42m,
                CarbsG = 35m,
                FatG = 18m,
                Price = pricedDishes ? 12m : null,
                Currency = pricedDishes ? "USD" : null,
                LastUpdatedAt = Now.UtcDateTime
            });
        }

        if (pricedDishes)
        {
            db.RestaurantDishes.Add(new RestaurantDish
            {
                DishID = Guid.NewGuid(),
                RestaurantID = restaurantId,
                Name = "Ribeye Steak Platter",
                EstimatedCalories = 900m,
                ProteinG = 55m,
                CarbsG = 20m,
                FatG = 60m,
                Price = 45m,
                Currency = "USD",
                LastUpdatedAt = Now.UtcDateTime
            });
        }

        if (tomatoDish)
        {
            db.RestaurantDishes.Add(new RestaurantDish
            {
                DishID = Guid.NewGuid(),
                RestaurantID = restaurantId,
                Name = "Tomato Bruschetta",
                EstimatedCalories = 280m,
                LastUpdatedAt = Now.UtcDateTime
            });
        }

        if (cucumberSalad)
        {
            db.RestaurantDishes.Add(new RestaurantDish
            {
                DishID = Guid.NewGuid(),
                RestaurantID = restaurantId,
                Name = "Cucumber Salad",
                EstimatedCalories = 90m,
                LastUpdatedAt = Now.UtcDateTime
            });
        }

        if (dairyDish)
        {
            var dairyId = (await db.Allergens.SingleAsync(item => item.Name == "Milk")).AllergenID;
            var dishId = Guid.NewGuid();
            db.RestaurantDishes.Add(new RestaurantDish
            {
                DishID = dishId,
                RestaurantID = restaurantId,
                Name = "Cheese Pasta",
                EstimatedCalories = 700m,
                LastUpdatedAt = Now.UtcDateTime
            });
            db.DishAllergens.Add(new DishAllergen { DishID = dishId, AllergenID = dairyId });
        }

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

    internal sealed class TestDb : IUserDatabase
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
                    FullName = "Restaurant Tester",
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

        public RestaurantRecommendationService CreateService(DateTimeOffset now) =>
            new(this, new FixedTimeProvider(now), new EmptyRestaurantCatalogSource(), PassthroughPlanAccessLoader.Instance);

        public RestaurantRecommendationService CreateService(
            DateTimeOffset now,
            IRestaurantCatalogSource catalogSource) =>
            new(this, new FixedTimeProvider(now), catalogSource, PassthroughPlanAccessLoader.Instance);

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
