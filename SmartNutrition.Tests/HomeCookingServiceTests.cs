using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-032 Home Cooking. Synthetic in-memory fixtures only.
public class HomeCookingServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-26T16:00:00Z");
    private static readonly Guid LabnehPitaId = Guid.Parse("e3000001-0000-4000-8000-000000000000");
    private static readonly Guid ZucchiniBeefId = Guid.Parse("e3000023-0000-4000-8000-000000000000");

    [Fact]
    public async Task GetRecipe_returns_complete_catalog_recipe_for_matching_meal()
    {
        var database = await TestDb.CreateAsync();
        var mealId = await database.FirstBreakfastMealIdAsync();
        var result = await database.CreateService().GetRecipeAsync(database.UserId, mealId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var recipe = result.Value!;
        Assert.Equal(mealId, recipe.MealId);
        Assert.Equal(mealId, recipe.RecipeId);
        Assert.False(string.IsNullOrWhiteSpace(recipe.Title));
        Assert.False(string.IsNullOrWhiteSpace(recipe.ServingSize));
        Assert.Equal(1, recipe.Servings);
        Assert.Equal("one_serving", recipe.NutritionBasis);
        Assert.True(recipe.Ingredients.Count > 0);
        Assert.All(recipe.Ingredients, item =>
        {
            Assert.NotEqual(Guid.Empty, item.FoodId);
            Assert.False(string.IsNullOrWhiteSpace(item.Name));
            Assert.True(item.Quantity > 0);
            Assert.Equal("g", item.Unit);
        });
        Assert.True(recipe.Steps.Count >= 2);
        Assert.Equal(Enumerable.Range(1, recipe.Steps.Count), recipe.Steps.Select(step => step.StepNumber));
        Assert.DoesNotContain(recipe.Steps, step => step.Instruction.StartsWith("Measure ", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(recipe.Steps, step => step.Instruction.Contains("Gather the ingredients", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(recipe.Steps, step => step.Instruction.Contains("Prepare and combine", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(recipe.Nutrition.Calories);
        Assert.True(recipe.Nutrition.IsEstimate);
        Assert.Contains("one serving", recipe.NutritionSourceNote, StringComparison.OrdinalIgnoreCase);
        Assert.Null(recipe.PreparationTimeMinutes);
        Assert.Null(recipe.CookingTimeMinutes);
    }

    [Fact]
    public async Task Recipe_steps_belong_to_the_requested_meal_only()
    {
        var database = await TestDb.CreateAsync();
        var labneh = await database.CreateService().GetRecipeAsync(database.UserId, LabnehPitaId, CancellationToken.None);
        var zucchini = await database.CreateService().GetRecipeAsync(database.UserId, ZucchiniBeefId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, labneh.Outcome);
        Assert.Equal(MealPlanOutcome.Success, zucchini.Outcome);
        Assert.Equal(LabnehPitaId, labneh.Value!.MealId);
        Assert.Equal(ZucchiniBeefId, zucchini.Value!.MealId);
        Assert.Contains(labneh.Value.Steps, step => step.Instruction.Contains("labneh", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(zucchini.Value.Steps, step => step.Instruction.Contains("zucchini", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(labneh.Value.Steps, step => step.Instruction.Contains("ground beef", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(zucchini.Value.Steps, step => step.Instruction.Contains("labneh", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Eligibility_is_true_only_for_complete_usable_recipes()
    {
        var database = await TestDb.CreateAsync();
        var mealId = await database.FirstBreakfastMealIdAsync();
        var result = await database.CreateService().GetEligibilityAsync(database.UserId, mealId, CancellationToken.None);
        Assert.True(result.Value!.HasRecipe);
    }

    [Fact]
    public async Task Missing_meal_and_empty_id_fail_clearly()
    {
        var database = await TestDb.CreateAsync();
        var service = database.CreateService();
        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await service.GetRecipeAsync(database.UserId, Guid.Empty, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await service.GetRecipeAsync(database.UserId, Guid.NewGuid(), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Allergy_conflict_blocks_recipe_even_when_ingredients_exist()
    {
        var database = await TestDb.CreateAsync(allergen: "Eggs");
        Guid eggMealId;
        await using (var db = database.CreateContext())
        {
            var eggs = (await db.Allergens.SingleAsync(item => item.Name == "Eggs")).AllergenID;
            var catalog = await MealPlanService.LoadCatalogAsync(db, CancellationToken.None);
            eggMealId = catalog.First(meal => meal.AllergenIds.Contains(eggs)).MealId;
        }

        var eligibility = await database.CreateService().GetEligibilityAsync(database.UserId, eggMealId, CancellationToken.None);
        Assert.False(eligibility.Value!.HasRecipe);

        var recipe = await database.CreateService().GetRecipeAsync(database.UserId, eggMealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Blocked, recipe.Outcome);
    }

    [Fact]
    public async Task Dislike_conflict_blocks_recipe()
    {
        var database = await TestDb.CreateAsync(dislike: "banana");
        Guid bananaMealId;
        await using (var db = database.CreateContext())
        {
            var catalog = await MealPlanService.LoadCatalogAsync(db, CancellationToken.None);
            bananaMealId = catalog.First(meal =>
                meal.Name.Contains("Banana", StringComparison.OrdinalIgnoreCase)
                || meal.IngredientNames.Any(name => name.Contains("Banana", StringComparison.OrdinalIgnoreCase))).MealId;
        }

        var recipe = await database.CreateService().GetRecipeAsync(database.UserId, bananaMealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Blocked, recipe.Outcome);
    }

    [Fact]
    public async Task Unknown_user_is_NotFound()
    {
        var database = await TestDb.CreateAsync();
        var result = await database.CreateService().GetRecipeAsync(Guid.NewGuid(), await database.FirstBreakfastMealIdAsync(), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public void ResolveSteps_uses_stored_real_instructions_in_order()
    {
        var meal = new Meal
        {
            MealID = Guid.NewGuid(),
            Name = "Test",
            MealType = "Lunch",
            Instructions = "1. Chop the herbs.\n2. Sear the fish.\n3. Plate and serve."
        };
        var steps = HomeCookingService.ResolveSteps(meal);
        Assert.Equal(3, steps.Count);
        Assert.Equal("Chop the herbs.", steps[0].Instruction);
        Assert.Equal("Sear the fish.", steps[1].Instruction);
        Assert.Equal("Plate and serve.", steps[2].Instruction);
    }

    [Fact]
    public void ResolveSteps_rejects_generic_measure_fallback_and_uses_catalog()
    {
        var meal = new Meal
        {
            MealID = LabnehPitaId,
            Name = "Labneh and cucumber pita",
            MealType = "Breakfast",
            Instructions =
                "1. Gather the ingredients listed for Labneh and cucumber pita.\n2. Measure Labneh: 50 g.\n3. Measure Cucumber: 60 g.\n4. Prepare and combine the measured ingredients.\n5. Serve as 1 serving."
        };
        var steps = HomeCookingService.ResolveSteps(meal);
        Assert.True(steps.Count >= 2);
        Assert.False(HomeCookingService.LooksLikeGenericMeasureFallback(steps));
        Assert.DoesNotContain(steps, step => step.Instruction.StartsWith("Measure ", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(steps, step => step.Instruction.Contains("labneh", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ResolveSteps_returns_empty_when_no_usable_instructions_exist()
    {
        var meal = new Meal
        {
            MealID = Guid.NewGuid(),
            Name = "Unknown bowl",
            MealType = "Lunch",
            Instructions = null
        };
        Assert.Empty(HomeCookingService.ResolveSteps(meal));
        meal.ServingSize = "1 serving";
        meal.Calories = 100m;
        Assert.False(HomeCookingService.HasCompleteRecipeData(meal, ingredientCount: 2, steps: []));
    }

    [Fact]
    public void LooksLikeGenericMeasureFallback_detects_measure_combine_placeholders()
    {
        var steps = new[]
        {
            new HomeCookingStep { StepNumber = 1, Instruction = "Gather the ingredients listed for Bowl." },
            new HomeCookingStep { StepNumber = 2, Instruction = "Measure Lean ground beef: 100 g." },
            new HomeCookingStep { StepNumber = 3, Instruction = "Measure Tomato: 100 g." },
            new HomeCookingStep { StepNumber = 4, Instruction = "Prepare and combine the measured ingredients into one dinner portion." },
        };
        Assert.True(HomeCookingService.LooksLikeGenericMeasureFallback(steps));
    }

    [Fact]
    public async Task Meal_without_usable_instructions_is_not_eligible()
    {
        var database = await TestDb.CreateAsync();
        Guid orphanId;
        await using (var db = database.CreateContext())
        {
            orphanId = Guid.NewGuid();
            db.Meals.Add(new Meal
            {
                MealID = orphanId,
                Name = "Incomplete custom meal",
                MealType = "Lunch",
                ServingSize = "1 serving",
                Calories = 200m,
                ProteinG = 10m,
                CarbsG = 20m,
                FatG = 5m,
                Instructions = null
            });
            var foodId = await db.Foods.Select(food => food.FoodID).FirstAsync();
            db.MealIngredients.Add(new MealIngredient
            {
                MealID = orphanId,
                FoodID = foodId,
                QuantityGrams = 50m
            });
            await db.SaveChangesAsync();
        }

        var eligibility = await database.CreateService().GetEligibilityAsync(database.UserId, orphanId, CancellationToken.None);
        Assert.False(eligibility.Value!.HasRecipe);
        Assert.Contains("preparation instructions", eligibility.Value.Reason, StringComparison.OrdinalIgnoreCase);

        var recipe = await database.CreateService().GetRecipeAsync(database.UserId, orphanId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, recipe.Outcome);
    }

    [Fact]
    public async Task Plan_options_flag_HasRecipe_for_catalog_meals_with_usable_instructions()
    {
        var database = await TestDb.CreateAsync(withAssessment: true);
        var plan = await database.CreateMealPlanService().GenerateAsync(database.UserId, 3, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, plan.Outcome);
        Assert.Contains(plan.Value!.Days.SelectMany(day => day.Slots).SelectMany(slot => slot.Options), option => option.HasRecipe);
    }

    private sealed class TestDb : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");

        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<TestDb> CreateAsync(
            bool withAssessment = false,
            string? allergen = null,
            string? dislike = null)
        {
            var database = new TestDb();
            await using (var db = database.CreateContext())
            {
                await db.Database.EnsureCreatedAsync();
                db.Users.Add(new User
                {
                    UserID = database.UserId,
                    FullName = "Recipe Tester",
                    Email = $"{database.UserId:N}@example.test",
                    Role = "User",
                    CreatedAt = Now.UtcDateTime,
                });
                db.UserProfiles.Add(new UserProfile
                {
                    UserID = database.UserId,
                    DateOfBirth = new DateOnly(1994, 3, 1),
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

                if (dislike is not null)
                {
                    db.UserFoodDislikes.Add(new UserFoodDislike
                    {
                        DislikeID = Guid.NewGuid(),
                        UserID = database.UserId,
                        CustomName = dislike,
                    });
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

        public HomeCookingService CreateService() => new(this);

        public MealPlanService CreateMealPlanService()
        {
            var clock = new FixedTimeProvider(Now);
            return new MealPlanService(
                this,
                new NutritionAssessmentService(this, clock, new NutritionCalculator()),
                clock,
                PassthroughPlanAccessLoader.Instance);
        }

        public async Task<Guid> FirstBreakfastMealIdAsync()
        {
            await using var db = CreateContext();
            return await db.Meals.AsNoTracking()
                .Where(meal => meal.MealType == "Breakfast")
                .Select(meal => meal.MealID)
                .FirstAsync();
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
