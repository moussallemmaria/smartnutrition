using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-031 Favorite Meals. Synthetic in-memory fixtures only; never touches shared Supabase.
public partial class FavoriteMealServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-21T12:00:00Z");

    [Fact]
    public async Task Add_list_status_and_remove_round_trip()
    {
        var database = await TestDb.CreateAsync();
        var mealId = await database.FirstCatalogMealIdAsync();
        var service = database.CreateService(Now);

        var added = await service.AddAsync(database.UserId, mealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, added.Outcome);
        Assert.True(added.Value!.IsFavorite);

        var status = await service.GetStatusAsync(database.UserId, mealId, CancellationToken.None);
        Assert.True(status.Value!.IsFavorite);

        var list = await service.ListAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, list.Outcome);
        Assert.Contains(list.Value!.Items, item => item.MealId == mealId && item.IsAvailable);

        var removed = await service.RemoveAsync(database.UserId, mealId, CancellationToken.None);
        Assert.False(removed.Value!.IsFavorite);
        Assert.Empty((await service.ListAsync(database.UserId, CancellationToken.None)).Value!.Items);
    }

    [Fact]
    public async Task Duplicate_add_and_repeated_remove_are_idempotent()
    {
        var database = await TestDb.CreateAsync();
        var mealId = await database.FirstCatalogMealIdAsync();
        var service = database.CreateService(Now);

        Assert.Equal(MealPlanOutcome.Success, (await service.AddAsync(database.UserId, mealId, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.Success, (await service.AddAsync(database.UserId, mealId, CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            Assert.Equal(1, await db.UserFavoriteMeals.CountAsync(item => item.UserID == database.UserId && item.MealID == mealId));
        }

        Assert.Equal(MealPlanOutcome.Success, (await service.RemoveAsync(database.UserId, mealId, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.Success, (await service.RemoveAsync(database.UserId, mealId, CancellationToken.None)).Outcome);
        Assert.False((await service.GetStatusAsync(database.UserId, mealId, CancellationToken.None)).Value!.IsFavorite);
    }

    [Fact]
    public async Task Invalid_and_missing_meal_references_fail_clearly()
    {
        var database = await TestDb.CreateAsync();
        var service = database.CreateService(Now);

        var empty = await service.AddAsync(database.UserId, Guid.Empty, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, empty.Outcome);

        var missing = await service.AddAsync(database.UserId, Guid.NewGuid(), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, missing.Outcome);
    }

    [Fact]
    public async Task Favorites_are_isolated_between_users()
    {
        var owner = await TestDb.CreateAsync();
        var other = await TestDb.CreateAsync();
        var mealId = await owner.FirstCatalogMealIdAsync();

        await owner.CreateService(Now).AddAsync(owner.UserId, mealId, CancellationToken.None);

        var otherList = await other.CreateService(Now).ListAsync(other.UserId, CancellationToken.None);
        Assert.Empty(otherList.Value!.Items);
        Assert.False((await other.CreateService(Now).GetStatusAsync(other.UserId, mealId, CancellationToken.None)).Value!.IsFavorite);

        var ownerList = await owner.CreateService(Now).ListAsync(owner.UserId, CancellationToken.None);
        Assert.Single(ownerList.Value!.Items);
    }

    [Fact]
    public async Task Unknown_user_is_NotFound()
    {
        var database = await TestDb.CreateAsync();
        var result = await database.CreateService(Now).ListAsync(Guid.NewGuid(), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task Unavailable_catalog_meal_is_listed_gracefully()
    {
        var database = await TestDb.CreateAsync();
        var orphanMealId = Guid.NewGuid();
        await using (var db = database.CreateContext())
        {
            // Persist a favorite pointing at a meal id that is not in Meals (orphan reference).
            db.UserFavoriteMeals.Add(new UserFavoriteMeal
            {
                UserID = database.UserId,
                MealID = orphanMealId,
                SavedAt = Now.UtcDateTime,
            });
            await db.SaveChangesAsync();
        }

        // InMemory may reject FK; if so seed a meal then detach it by deleting.
        await using (var db = database.CreateContext())
        {
            if (!await db.UserFavoriteMeals.AnyAsync(item => item.MealID == orphanMealId))
            {
                var meal = new Meal
                {
                    MealID = orphanMealId,
                    Name = "Temp orphan",
                    MealType = "Lunch",
                    Calories = 400m,
                    ProteinG = 20m,
                    CarbsG = 40m,
                    FatG = 10m,
                };
                db.Meals.Add(meal);
                db.UserFavoriteMeals.Add(new UserFavoriteMeal
                {
                    UserID = database.UserId,
                    MealID = orphanMealId,
                    SavedAt = Now.UtcDateTime,
                });
                await db.SaveChangesAsync();
                db.Meals.Remove(meal);
                await db.SaveChangesAsync();
            }
        }

        var list = await database.CreateService(Now).ListAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, list.Outcome);
        var item = Assert.Single(list.Value!.Items, favorite => favorite.MealId == orphanMealId);
        Assert.False(item.IsAvailable);
        Assert.Equal("Meal unavailable", item.Name);
    }

    [Fact]
    public async Task Future_plan_generation_includes_compatible_favorites_and_excludes_allergen_favorites()
    {
        var database = await TestDb.CreateAsync(withAssessment: true);
        var service = database.CreateMealPlanService(Now);
        Guid favoriteId;
        await using (var db = database.CreateContext())
        {
            var catalog = await MealPlanService.LoadCatalogAsync(db, CancellationToken.None);
            var openProfile = new PlannerProfile(
                1850m,
                120m,
                2275,
                3,
                new HashSet<Guid>(),
                new HashSet<Guid>(),
                new HashSet<Guid>(),
                [],
                new HashSet<Guid>());
            favoriteId = catalog.First(meal => meal.MealType == "Dinner" && MealPlanGenerator.IsAllowed(meal, openProfile)).MealId;
        }

        await database.CreateService(Now).AddAsync(database.UserId, favoriteId, CancellationToken.None);
        var generated = await service.GenerateAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, generated.Outcome);
        Assert.Contains(
            favoriteId,
            generated.Value!.Days.SelectMany(day => day.Slots).SelectMany(slot => slot.Options.Select(option => option.MealId)));
        Assert.Contains(
            generated.Value.Days.SelectMany(day => day.Slots).SelectMany(slot => slot.Options),
            option => option.MealId == favoriteId && option.IsFavorite);

        // Allergen conflict: favorite with Eggs must not appear after Eggs allergy is recorded.
        var allergic = await TestDb.CreateAsync(withAssessment: true, allergen: "Eggs");
        Guid eggFavorite;
        await using (var db = allergic.CreateContext())
        {
            var eggs = (await db.Allergens.SingleAsync(item => item.Name == "Eggs")).AllergenID;
            var catalog = await MealPlanService.LoadCatalogAsync(db, CancellationToken.None);
            eggFavorite = catalog.First(meal => meal.AllergenIds.Contains(eggs)).MealId;
        }

        await allergic.CreateService(Now).AddAsync(allergic.UserId, eggFavorite, CancellationToken.None);
        var allergicPlan = await allergic.CreateMealPlanService(Now).GenerateAsync(allergic.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, allergicPlan.Outcome);
        Assert.DoesNotContain(
            eggFavorite,
            allergicPlan.Value!.Days.SelectMany(day => day.Slots).SelectMany(slot => slot.Options.Select(option => option.MealId)));
    }

    [Fact]
    public async Task Free_and_Premium_can_both_save_favorites()
    {
        var free = await TestDb.CreateAsync();
        var premium = await TestDb.CreateAsync();
        await premium.AddSubscriptionAsync("Premium");
        var mealId = await free.FirstCatalogMealIdAsync();

        Assert.True((await free.CreateService(Now).AddAsync(free.UserId, mealId, CancellationToken.None)).Value!.IsFavorite);
        Assert.True((await premium.CreateService(Now).AddAsync(premium.UserId, mealId, CancellationToken.None)).Value!.IsFavorite);
    }

    private sealed class TestDb : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");

        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<TestDb> CreateAsync(bool withAssessment = false, string? allergen = null)
        {
            var database = new TestDb();
            await using (var db = database.CreateContext())
            {
                await db.Database.EnsureCreatedAsync();
                db.Users.Add(new User
                {
                    UserID = database.UserId,
                    FullName = "Favorite Tester",
                    Email = $"{database.UserId:N}@example.test",
                    Role = "User",
                    CreatedAt = Now.UtcDateTime,
                });
                db.UserProfiles.Add(new UserProfile
                {
                    UserID = database.UserId,
                    DateOfBirth = new DateOnly(1995, 4, 1),
                    Gender = "Female",
                    HeightCm = 165m,
                    WeightKg = 62m,
                    ActivityLevel = "ModeratelyActive",
                    WorkoutType = "Mixed",
                    Goal = "LoseWeight",
                    PreferredMealsPerDay = 3,
                    TimeZone = "Asia/Beirut",
                });
                if (allergen is not null)
                {
                    var id = (await db.Allergens.SingleAsync(item => item.Name == allergen)).AllergenID;
                    db.UserAllergies.Add(new UserAllergy { UserID = database.UserId, AllergenID = id });
                }

                await db.SaveChangesAsync();
            }

            if (withAssessment)
            {
                var assessments = new NutritionAssessmentService(
                    database,
                    new FixedTimeProvider(Now),
                    new NutritionCalculator());
                Assert.Equal(
                    NutritionAssessmentOutcome.Success,
                    (await assessments.CalculateAndPersistAsync(database.UserId, CancellationToken.None)).Outcome);
            }

            return database;
        }

        public FavoriteMealService CreateService(DateTimeOffset now) =>
            new(this, new FixedTimeProvider(now));

        public MealPlanService CreateMealPlanService(DateTimeOffset now)
        {
            var clock = new FixedTimeProvider(now);
            return new MealPlanService(
                this,
                new NutritionAssessmentService(this, clock, new NutritionCalculator()),
                clock,
                PassthroughPlanAccessLoader.Instance);
        }

        public async Task AddSubscriptionAsync(string planCode)
        {
            await using var db = CreateContext();
            var plan = await db.SubscriptionPlans.SingleAsync(item => item.Code == planCode);
            db.Subscriptions.Add(new Subscription
            {
                SubscriptionID = Guid.NewGuid(),
                UserID = UserId,
                SubscriptionPlanID = plan.SubscriptionPlanID,
                StartDate = new DateOnly(2026, 11, 1),
                EndDate = new DateOnly(2026, 12, 1),
                Status = "Active",
            });
            await db.SaveChangesAsync();
        }

        public async Task<Guid> FirstCatalogMealIdAsync()
        {
            await using var db = CreateContext();
            return await db.Meals.AsNoTracking().Select(meal => meal.MealID).FirstAsync();
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
