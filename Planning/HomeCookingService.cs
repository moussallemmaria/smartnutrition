using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-032 Home Cooking. Recipes are catalog Meals with MealIngredients + usable preparation steps.
/// Ingredient grams stay structured for FR-033 grocery consolidation. No invented nutrition or times.
/// </summary>
public sealed class HomeCookingService
{
    private static readonly Regex LeadingStepNumber = new(@"^\d+[\.\)]\s*", RegexOptions.Compiled);
    private static readonly Regex MeasureGramsLine = new(
        @"^Measure .+:\s*\d+(?:\.\d+)?\s*g\.?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly IUserDatabase _database;

    public HomeCookingService(IUserDatabase database)
    {
        _database = database;
    }

    public async Task<MealPlanResult<HomeCookingEligibilityResponse>> GetEligibilityAsync(
        Guid userId,
        Guid mealId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<HomeCookingEligibilityResponse>.Fail(gate.Value);
        }

        if (mealId == Guid.Empty)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<HomeCookingEligibilityResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "A meal id is required.");
        }

        var meal = await scope.Db.Meals.AsNoTracking()
            .SingleOrDefaultAsync(item => item.MealID == mealId, cancellationToken);
        if (meal is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<HomeCookingEligibilityResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That meal is not available in the catalog.");
        }

        var ingredientCount = await scope.Db.MealIngredients.AsNoTracking()
            .CountAsync(item => item.MealID == mealId && item.QuantityGrams > 0, cancellationToken);
        var profile = await BuildRestrictionProfileAsync(scope.Db, userId, cancellationToken);
        var catalogMeal = await LoadPlannerMealAsync(scope.Db, mealId, cancellationToken);
        var allowed = catalogMeal is not null && MealPlanGenerator.IsAllowed(catalogMeal, profile);
        var steps = ResolveSteps(meal);
        var complete = HasCompleteRecipeData(meal, ingredientCount, steps);
        var eligible = complete && allowed;

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<HomeCookingEligibilityResponse>.Ok(new HomeCookingEligibilityResponse
        {
            MealId = mealId,
            HasRecipe = eligible,
            Reason = eligible
                ? null
                : !allowed
                    ? "This meal is not compatible with your recorded allergies, dislikes, or dietary preferences."
                    : DescribeIncompleteReason(meal, ingredientCount, steps)
        });
    }

    public async Task<MealPlanResult<HomeCookingRecipeResponse>> GetRecipeAsync(
        Guid userId,
        Guid mealId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<HomeCookingRecipeResponse>.Fail(gate.Value);
        }

        if (mealId == Guid.Empty)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<HomeCookingRecipeResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "A meal id is required.");
        }

        var meal = await db.Meals.AsNoTracking()
            .SingleOrDefaultAsync(item => item.MealID == mealId, cancellationToken);
        if (meal is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<HomeCookingRecipeResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That meal is not available in the catalog.");
        }

        var ingredients = await (
            from link in db.MealIngredients.AsNoTracking()
            join food in db.Foods.AsNoTracking() on link.FoodID equals food.FoodID
            where link.MealID == mealId && link.QuantityGrams > 0
            orderby food.Name
            select new { link.FoodID, food.Name, link.QuantityGrams })
            .ToListAsync(cancellationToken);

        var steps = ResolveSteps(meal);
        if (!HasCompleteRecipeData(meal, ingredients.Count, steps))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<HomeCookingRecipeResponse>.Fail(
                MealPlanOutcome.NotFound,
                DescribeIncompleteReason(meal, ingredients.Count, steps));
        }

        var profile = await BuildRestrictionProfileAsync(db, userId, cancellationToken);
        var catalogMeal = await LoadPlannerMealAsync(db, mealId, cancellationToken);
        if (catalogMeal is null || !MealPlanGenerator.IsAllowed(catalogMeal, profile))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<HomeCookingRecipeResponse>.Fail(
                MealPlanOutcome.Blocked,
                "This recipe is not available because it conflicts with your recorded allergies, dislikes, or dietary preferences.");
        }

        var cuisines = await (
            from link in db.MealCuisines.AsNoTracking()
            join cuisine in db.Cuisines.AsNoTracking() on link.CuisineID equals cuisine.CuisineID
            where link.MealID == mealId
            orderby cuisine.Name
            select cuisine.Name).ToListAsync(cancellationToken);

        var serving = meal.ServingSize!.Trim();
        var response = new HomeCookingRecipeResponse
        {
            MealId = meal.MealID,
            RecipeId = meal.MealID,
            Title = meal.Name,
            Description = $"Home-cooked {meal.MealType.ToLowerInvariant()} from the SmartNutrition meal catalog.",
            MealType = meal.MealType,
            ServingSize = serving,
            Servings = 1,
            PreparationTimeMinutes = null,
            CookingTimeMinutes = null,
            NutritionBasis = "one_serving",
            Nutrition = new HomeCookingNutrition
            {
                Calories = meal.Calories,
                ProteinG = meal.ProteinG,
                CarbsG = meal.CarbsG,
                FatG = meal.FatG,
                IsEstimate = true
            },
            Ingredients = ingredients.Select(item => new HomeCookingIngredient
            {
                FoodId = item.FoodID,
                Name = item.Name,
                Quantity = decimal.Round(item.QuantityGrams, 2, MidpointRounding.AwayFromZero),
                Unit = "g",
                PreparationNote = null,
                IsOptional = false
            }).ToList(),
            Steps = steps,
            Cuisines = cuisines,
            IsEligible = true,
            Completeness = "Complete",
            NutritionSourceNote =
                "Nutrition values are catalog estimates for one serving, computed from ingredient quantities. They are not laboratory measurements."
        };

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<HomeCookingRecipeResponse>.Ok(response);
    }

    /// <summary>Eligible meal ids among candidates: complete recipe data only (restrictions applied per user at read time).</summary>
    public static async Task<HashSet<Guid>> LoadEligibleMealIdsAsync(
        ApplicationDbContext db,
        IReadOnlyCollection<Guid> mealIds,
        CancellationToken cancellationToken)
    {
        if (mealIds.Count == 0)
        {
            return [];
        }

        var ingredientCounts = await db.MealIngredients.AsNoTracking()
            .Where(item => mealIds.Contains(item.MealID) && item.QuantityGrams > 0)
            .GroupBy(item => item.MealID)
            .Select(group => new { MealID = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.MealID, item => item.Count, cancellationToken);

        if (ingredientCounts.Count == 0)
        {
            return [];
        }

        var meals = await db.Meals.AsNoTracking()
            .Where(item => ingredientCounts.Keys.Contains(item.MealID))
            .ToListAsync(cancellationToken);

        return EligibleMealIds(meals, ingredientCounts);
    }

    /// <summary>Which of these meals have a complete recipe, from their ingredients with a quantity.</summary>
    public static HashSet<Guid> EligibleMealIds(IEnumerable<Meal> meals, IReadOnlyDictionary<Guid, int> ingredientCounts) =>
        meals
            .Where(meal => ingredientCounts.TryGetValue(meal.MealID, out var count)
                && HasCompleteRecipeData(meal, count, ResolveSteps(meal)))
            .Select(meal => meal.MealID)
            .ToHashSet();

    /// <summary>
    /// Prefer stored meal instructions when they are real cooking steps; otherwise use the MealID catalog.
    /// Never invent measure-and-combine placeholders.
    /// </summary>
    public static IReadOnlyList<HomeCookingStep> ResolveSteps(Meal meal)
    {
        var stored = ParseInstructions(meal.Instructions);
        if (stored.Count > 0 && !LooksLikeGenericMeasureFallback(stored))
        {
            return stored;
        }

        if (HomeCookingRecipeCatalog.TryGetSteps(meal.MealID, out var catalogLines))
        {
            return catalogLines
                .Select((instruction, index) => new HomeCookingStep
                {
                    StepNumber = index + 1,
                    Instruction = instruction
                })
                .ToList();
        }

        return [];
    }

    public static bool LooksLikeGenericMeasureFallback(IReadOnlyList<HomeCookingStep> steps)
    {
        if (steps.Count == 0)
        {
            return true;
        }

        var measureCount = steps.Count(step => MeasureGramsLine.IsMatch(step.Instruction.Trim()));
        var hasGather = steps.Any(step =>
            step.Instruction.Contains("Gather the ingredients", StringComparison.OrdinalIgnoreCase));
        var hasCombine = steps.Any(step =>
            step.Instruction.Contains("Prepare and combine", StringComparison.OrdinalIgnoreCase));
        return hasGather || hasCombine || measureCount >= 2;
    }

    public static bool HasCompleteRecipeData(
        Meal meal,
        int ingredientCount,
        IReadOnlyList<HomeCookingStep> steps) =>
        ingredientCount > 0
        && !string.IsNullOrWhiteSpace(meal.ServingSize)
        && HasNutrition(meal)
        && steps.Count > 0
        && !LooksLikeGenericMeasureFallback(steps);

    internal static IReadOnlyList<HomeCookingStep> ParseInstructions(string? instructions)
    {
        if (string.IsNullOrWhiteSpace(instructions))
        {
            return [];
        }

        var lines = instructions
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Length > 0)
            .ToList();
        var steps = new List<HomeCookingStep>();
        var index = 1;
        foreach (var line in lines)
        {
            var text = LeadingStepNumber.Replace(line, string.Empty).Trim();
            if (text.Length == 0)
            {
                continue;
            }

            steps.Add(new HomeCookingStep { StepNumber = index++, Instruction = text });
        }

        return steps;
    }

    private static bool HasNutrition(Meal meal) =>
        meal.Calories is not null
        || meal.ProteinG is not null
        || meal.CarbsG is not null
        || meal.FatG is not null;

    private static string DescribeIncompleteReason(
        Meal meal,
        int ingredientCount,
        IReadOnlyList<HomeCookingStep> steps)
    {
        if (ingredientCount <= 0)
        {
            return "This meal does not have enough recipe ingredient information for home cooking.";
        }

        if (string.IsNullOrWhiteSpace(meal.ServingSize))
        {
            return "This meal is missing a serving size, so a complete recipe cannot be shown.";
        }

        if (!HasNutrition(meal))
        {
            return "This meal is missing nutritional information, so a complete recipe cannot be shown.";
        }

        if (steps.Count == 0 || LooksLikeGenericMeasureFallback(steps))
        {
            return "Usable preparation instructions are not available for this meal.";
        }

        return "A complete home-cooking recipe is not available for this meal.";
    }

    private static async Task<PlannerMeal?> LoadPlannerMealAsync(
        ApplicationDbContext db,
        Guid mealId,
        CancellationToken cancellationToken)
    {
        var catalog = await MealPlanService.LoadCatalogAsync(db, cancellationToken);
        return catalog.FirstOrDefault(meal => meal.MealId == mealId);
    }

    private static async Task<PlannerProfile> BuildRestrictionProfileAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        return await MealPlanService.BuildPlannerProfileAsync(
            db,
            userId,
            calorieTarget: 0m,
            proteinTargetG: 0m,
            waterTargetMl: 0,
            mealsPerDay: 3,
            cancellationToken);
    }

    private static async Task<MealPlanOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            return MealPlanOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return MealPlanOutcome.NotRegularUser;
        }

        return null;
    }
}
