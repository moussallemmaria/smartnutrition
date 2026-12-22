using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Restaurants;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-028 (revised). Budget-based restaurant meal recommendations from catalog
/// menu prices. Free Basic / Premium Advanced via PlanAccess.BudgetOptimization.
/// No FoodPrices, no FX conversion, no invented prices.
/// </summary>
public sealed class BudgetOptimizationService
{
    private const int MaxOneMealResults = 25;
    private const int MaxCandidateDishesForCombinations = 40;
    private const int MaxCombinations = 15;
    private const string OsmAttribution = "© OpenStreetMap contributors";
    private const string OsmAttributionUrl = "https://www.openstreetmap.org/copyright";

    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;
    private readonly IRestaurantCatalogSource _catalogSource;
    private readonly IPlanAccessLoader _planAccess;

    public BudgetOptimizationService(
        IUserDatabase database,
        TimeProvider clock,
        IRestaurantCatalogSource catalogSource,
        IPlanAccessLoader planAccess)
    {
        _database = database;
        _clock = clock;
        _catalogSource = catalogSource;
        _planAccess = planAccess;
    }

    public async Task<MealPlanResult<BudgetAccessResponse>> GetAccessAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BudgetAccessResponse>.Fail(gate.Value);
        }

        var access = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<BudgetAccessResponse>.Ok(access);
    }

    public async Task<MealPlanResult<BudgetRecommendResponse>> RecommendAsync(
        Guid userId,
        BudgetRecommendRequest request,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BudgetRecommendResponse>.Fail(gate.Value);
        }

        var feature = (await _planAccess.LoadAsync(db, userId, await TodayAsync(db, userId, cancellationToken), cancellationToken))
            .For(DomainRules.Features.BudgetOptimization);
        if (!feature.IsAvailable)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BudgetRecommendResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                "Budget optimization is not available on your current plan.");
        }

        var mode = NormalizeMode(request.Mode);
        if (mode is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BudgetRecommendResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Mode must be OneMeal or MultipleMeals.");
        }

        var isAdvanced = string.Equals(feature.AccessMode, DomainRules.AccessModes.Advanced, StringComparison.Ordinal);
        var access = await BuildAccessAsync(db, userId, cancellationToken);

        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        var dailyBudget = profile?.DailyBudget;
        var budgetCurrency = string.IsNullOrWhiteSpace(profile?.BudgetCurrency)
            ? null
            : profile!.BudgetCurrency!.Trim().ToUpperInvariant();

        var notes = new List<string>();
        if (dailyBudget is null || budgetCurrency is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BudgetRecommendResponse>.Ok(EmptyResponse(
                access,
                mode,
                dailyBudget,
                budgetCurrency,
                hasMealPlan: false,
                mealCategories: [],
                calorieTarget: null,
                notes:
                [
                    "Set a daily food budget and currency on your profile before budget-based restaurant recommendations can run.",
                ],
                upgradePrompt: isAdvanced
                    ? null
                    : "Premium Advanced ranks affordable dishes and combinations by nutritional suitability."));
        }

        if (dailyBudget <= 0)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BudgetRecommendResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Daily budget must be greater than zero.");
        }

        var assessment = await db.NutritionAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.AssessedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var calorieTarget = assessment?.CalorieTarget;
        var mealsPerDay = profile?.PreferredMealsPerDay ?? MealPlanRules.DefaultMealsPerDay;
        var mealCategories = MealPlanRules.LayoutFor(mealsPerDay)
            .Select(slot => slot.SlotType)
            .Where(type => !string.Equals(type, "Drink", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var plan = await db.MealPlans.AsNoTracking()
            .Where(item => item.UserID == userId && item.Status == "Active")
            .OrderByDescending(item => item.StartDate)
            .FirstOrDefaultAsync(cancellationToken);
        var hasMealPlan = plan is not null;
        if (!hasMealPlan)
        {
            notes.Add("No active meal plan was found. Meal categories follow your preferred meals-per-day layout.");
        }
        else
        {
            notes.Add("Meal categories follow your meal-plan layout. Imported menus do not always label breakfast/lunch/dinner, so dishes are assigned by budget and nutrition ranking rather than invented menu categories.");
        }

        var allergenIds = await db.UserAllergies.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.AllergenID)
            .ToHashSetAsync(cancellationToken);
        var allergenNameToId = await db.Allergens.AsNoTracking()
            .ToDictionaryAsync(item => item.Name, item => item.AllergenID, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var dislikes = await LoadDislikesAsync(db, userId, cancellationToken);

        var dbRestaurants = await CatalogAvailability.ActiveRestaurants(db).ToListAsync(cancellationToken); // FR-077 Part 9D
        var dbDishes = await CatalogAvailability.OfferableDishes(db).ToListAsync(cancellationToken);
        var exclusions = await RestaurantCatalogExclusions.LoadAsync(db, cancellationToken); // FR-077 Part 9F
        var dishAllergens = await db.DishAllergens.AsNoTracking().ToListAsync(cancellationToken);
        var allergensByDish = dishAllergens
            .GroupBy(item => item.DishID)
            .ToDictionary(group => group.Key, group => group.Select(item => item.AllergenID).ToHashSet());

        var snapshot = await _catalogSource.LoadSnapshotAsync(cancellationToken);
        var catalog = RestaurantCatalogMerger.Merge(
            dbRestaurants,
            dbDishes,
            allergensByDish,
            snapshot,
            menuOverlays: null,
            allergenNameToId,
            exclusions);

        var restaurantsById = catalog.Restaurants.ToDictionary(item => item.RestaurantId);
        var allPairs = catalog.Dishes
            .Where(dish => restaurantsById.ContainsKey(dish.RestaurantId))
            .Select(dish => (Restaurant: restaurantsById[dish.RestaurantId], Dish: dish))
            .ToList();

        var excludedAllergen = 0;
        var excludedDislike = 0;
        var excludedOverBudget = 0;
        var excludedCurrency = 0;
        var excludedMissingPrice = 0;
        var eligible = new List<(RestaurantCatalogEntry Restaurant, RestaurantCatalogDishEntry Dish, decimal Score)>();

        foreach (var pair in allPairs)
        {
            if (ConflictsWithUserAllergens(pair.Dish, allergenIds))
            {
                excludedAllergen++;
                continue;
            }

            if (ConflictsWithDislikes(pair.Dish, dislikes))
            {
                excludedDislike++;
                continue;
            }

            if (pair.Dish.Price is not decimal price || string.IsNullOrWhiteSpace(pair.Dish.Currency))
            {
                excludedMissingPrice++;
                continue;
            }

            var currency = pair.Dish.Currency.Trim().ToUpperInvariant();
            if (!string.Equals(currency, budgetCurrency, StringComparison.OrdinalIgnoreCase))
            {
                excludedCurrency++;
                continue;
            }

            if (price > dailyBudget.Value)
            {
                excludedOverBudget++;
                continue;
            }

            var score = ScoreDish(pair.Dish, calorieTarget, mealCategories.Count, isAdvanced);
            eligible.Add((pair.Restaurant, pair.Dish, score));
        }

        notes.Add(
            $"Compared only {budgetCurrency} menu prices to your {dailyBudget:0.##} {budgetCurrency} daily budget. No currency conversion is applied.");
        notes.Add("Missing menu prices are never treated as zero and cannot appear in budget-confirmed results.");
        notes.Add("Ingredients, allergens, and nutrition from Travel Eat may be AI estimates — confirm with the restaurant.");

        if (eligible.Count == 0)
        {
            notes.Add("No restaurant dishes matched your budget, currency, allergen, and dislike filters with a recorded price.");
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BudgetRecommendResponse>.Ok(EmptyResponse(
                access,
                mode,
                dailyBudget,
                budgetCurrency,
                hasMealPlan,
                mealCategories,
                calorieTarget,
                notes,
                catalog.Restaurants.Count,
                catalog.Dishes.Count,
                excludedAllergen,
                excludedDislike,
                excludedOverBudget,
                excludedCurrency,
                excludedMissingPrice,
                isAdvanced
                    ? null
                    : "Premium Advanced ranks affordable dishes and combinations by nutritional suitability."));
        }

        IReadOnlyList<BudgetDishDto> dishes = [];
        IReadOnlyList<BudgetCombinationDto> combinations = [];

        if (mode == "OneMeal")
        {
            dishes = RankOneMeal(eligible, calorieTarget, isAdvanced, dailyBudget.Value, budgetCurrency);
            if (dishes.Count == 0)
            {
                notes.Add("No single dish is within your daily budget after filters.");
            }
            else
            {
                notes.Add($"Showing up to {dishes.Count} dish(es) priced at or below your full daily budget.");
            }
        }
        else
        {
            combinations = BuildCombinations(
                eligible,
                mealCategories,
                dailyBudget.Value,
                budgetCurrency,
                calorieTarget,
                isAdvanced);
            if (combinations.Count == 0)
            {
                notes.Add(
                    mealCategories.Count <= 1
                        ? "Not enough priced dishes to build a multiple-meal combination within budget."
                        : $"No complete {mealCategories.Count}-meal combination stayed within your daily budget after filters.");
            }
            else
            {
                notes.Add(
                    $"Combinations use your plan categories ({string.Join(", ", mealCategories)}) as slots. The budget is not split equally; totals never exceed your daily budget.");
            }
        }

        if (!isAdvanced)
        {
            notes.Add("Premium Advanced improves nutritional ranking of the same budget-valid options.");
        }

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<BudgetRecommendResponse>.Ok(new BudgetRecommendResponse
        {
            Access = access,
            Mode = mode,
            DailyBudget = dailyBudget,
            BudgetCurrency = budgetCurrency,
            HasMealPlan = hasMealPlan,
            MealCategories = mealCategories,
            CalorieTarget = calorieTarget,
            CatalogRestaurantCount = catalog.Restaurants.Count,
            CatalogDishCount = catalog.Dishes.Count,
            PricedEligibleDishCount = eligible.Count,
            ExcludedAllergenDishCount = excludedAllergen,
            ExcludedDislikeDishCount = excludedDislike,
            ExcludedOverBudgetDishCount = excludedOverBudget,
            ExcludedCurrencyMismatchDishCount = excludedCurrency,
            ExcludedMissingPriceDishCount = excludedMissingPrice,
            Dishes = dishes,
            Combinations = combinations,
            Notes = notes.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            OsmAttribution = OsmAttribution,
            OsmAttributionUrl = OsmAttributionUrl,
            UpgradePrompt = isAdvanced
                ? null
                : "Premium Advanced ranks affordable dishes and combinations by nutritional suitability for the price.",
        });
    }

    private static IReadOnlyList<BudgetDishDto> RankOneMeal(
        IReadOnlyList<(RestaurantCatalogEntry Restaurant, RestaurantCatalogDishEntry Dish, decimal Score)> eligible,
        decimal? calorieTarget,
        bool isAdvanced,
        decimal dailyBudget,
        string budgetCurrency)
    {
        var ordered = isAdvanced
            ? eligible.OrderByDescending(item => item.Score)
                .ThenBy(item => item.Dish.Price)
                .ThenBy(item => item.Dish.Name, StringComparer.OrdinalIgnoreCase)
            : eligible.OrderBy(item => item.Dish.Price)
                .ThenBy(item => item.Dish.Name, StringComparer.OrdinalIgnoreCase);

        return ordered
            .Take(MaxOneMealResults)
            .Select(item => ToDishDto(
                item.Restaurant,
                item.Dish,
                BuildOneMealReasons(item.Dish, calorieTarget, isAdvanced, dailyBudget, budgetCurrency, item.Score),
                BuildMissingNotes(item.Dish)))
            .ToList();
    }

    /// <summary>
    /// Bounded DFS over the top priced eligible dishes. Builds one dish per meal
    /// category slot with sum(prices) &lt;= budget. Caps candidates and results to
    /// avoid combinatorial explosion.
    /// </summary>
    private static IReadOnlyList<BudgetCombinationDto> BuildCombinations(
        IReadOnlyList<(RestaurantCatalogEntry Restaurant, RestaurantCatalogDishEntry Dish, decimal Score)> eligible,
        IReadOnlyList<string> mealCategories,
        decimal dailyBudget,
        string budgetCurrency,
        decimal? calorieTarget,
        bool isAdvanced)
    {
        var slotCount = Math.Max(2, mealCategories.Count);
        if (mealCategories.Count >= 2)
        {
            slotCount = mealCategories.Count;
        }

        var categories = mealCategories.Count >= 2
            ? mealCategories.ToList()
            : Enumerable.Range(1, slotCount).Select(i => $"Meal {i}").ToList();

        var candidates = (isAdvanced
                ? eligible.OrderByDescending(item => item.Score).ThenBy(item => item.Dish.Price)
                : eligible.OrderBy(item => item.Dish.Price).ThenByDescending(item => item.Score))
            .Take(MaxCandidateDishesForCombinations)
            .ToList();

        if (candidates.Count < categories.Count)
        {
            return [];
        }

        var results = new List<(decimal Total, decimal Score, List<(string Category, int Index)> Picks)>();
        var pick = new List<(string Category, int Index)>(categories.Count);
        var usedDishIds = new HashSet<Guid>();
        var usedNameKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Search(int slotIndex, decimal spent)
        {
            if (results.Count >= MaxCombinations * 3)
            {
                return;
            }

            if (slotIndex >= categories.Count)
            {
                var score = pick.Sum(item => candidates[item.Index].Score);
                results.Add((spent, score, pick.ToList()));
                return;
            }

            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                var price = candidate.Dish.Price!.Value;
                if (spent + price > dailyBudget)
                {
                    continue;
                }

                if (!usedDishIds.Add(candidate.Dish.DishId))
                {
                    continue;
                }

                var nameKey = NormalizeName(candidate.Dish.DisplayName ?? candidate.Dish.Name);
                if (!usedNameKeys.Add(nameKey))
                {
                    usedDishIds.Remove(candidate.Dish.DishId);
                    continue;
                }

                pick.Add((categories[slotIndex], i));
                Search(slotIndex + 1, spent + price);
                pick.RemoveAt(pick.Count - 1);
                usedDishIds.Remove(candidate.Dish.DishId);
                usedNameKeys.Remove(nameKey);
            }
        }

        Search(0, 0m);

        var ranked = (isAdvanced
                ? results.OrderByDescending(item => item.Score).ThenBy(item => item.Total)
                : results.OrderBy(item => item.Total).ThenByDescending(item => item.Score))
            .Take(MaxCombinations)
            .ToList();

        return ranked.Select(item =>
            {
                var slots = item.Picks.Select(pickItem =>
                {
                    var candidate = candidates[pickItem.Index];
                    return new BudgetCombinationSlotDto
                    {
                        MealCategory = pickItem.Category,
                        Dish = ToDishDto(
                            candidate.Restaurant,
                            candidate.Dish,
                            BuildOneMealReasons(
                                candidate.Dish,
                                calorieTarget,
                                isAdvanced,
                                dailyBudget,
                                budgetCurrency,
                                candidate.Score),
                            BuildMissingNotes(candidate.Dish)),
                    };
                }).ToList();

                var reasons = new List<string>
                {
                    $"Combined menu price {item.Total:0.##} {budgetCurrency} does not exceed your {dailyBudget:0.##} {budgetCurrency} daily budget.",
                    $"Slots follow your meal categories: {string.Join(", ", categories)}.",
                };
                if (isAdvanced)
                {
                    reasons.Add("Ranked using nutritional suitability for the price among budget-valid combinations.");
                }

                var missing = slots
                    .SelectMany(slot => slot.Dish.MissingDataNotes)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(6)
                    .ToList();

                return new BudgetCombinationDto
                {
                    Slots = slots,
                    TotalPrice = decimal.Round(item.Total, 2, MidpointRounding.AwayFromZero),
                    RemainingBudget = decimal.Round(dailyBudget - item.Total, 2, MidpointRounding.AwayFromZero),
                    Currency = budgetCurrency,
                    Reasons = reasons,
                    MissingDataNotes = missing,
                };
            })
            .ToList();
    }

    private static decimal ScoreDish(
        RestaurantCatalogDishEntry dish,
        decimal? calorieTarget,
        int mealCount,
        bool isAdvanced)
    {
        if (!isAdvanced)
        {
            // Free: cheaper first (inverse used only as soft tie-break when sorting by price).
            return dish.Price is decimal basicPrice ? 1000m - basicPrice : 0m;
        }

        var score = 0m;
        var perMeal = calorieTarget is decimal calories && mealCount > 0
            ? calories / mealCount
            : (decimal?)null;
        if (dish.EstimatedCalories is decimal dishCal && perMeal is decimal target && target > 0)
        {
            var distance = Math.Abs(dishCal - target);
            score += Math.Max(0m, 1m - distance / target) * 100m;
        }

        if (dish.ProteinG is not null || dish.CarbsG is not null || dish.FatG is not null
            || dish.ProteinRange is not null || dish.CarbsRange is not null || dish.FatRange is not null)
        {
            score += 10m;
        }

        if (dish.Price is decimal dishPrice && dishPrice > 0)
        {
            // Value: nutrition score relative to price (same currency only).
            score += Math.Min(40m, (score + 1m) / dishPrice * 5m);
        }

        return score;
    }

    private static IReadOnlyList<string> BuildOneMealReasons(
        RestaurantCatalogDishEntry dish,
        decimal? calorieTarget,
        bool isAdvanced,
        decimal dailyBudget,
        string budgetCurrency,
        decimal score)
    {
        var reasons = new List<string>
        {
            $"Recorded menu price is at or below your {dailyBudget:0.##} {budgetCurrency} daily budget.",
            "Passes your recorded allergen and dislike filters (AI allergen estimates are treated conservatively).",
        };
        if (dish.EstimatedCalories is decimal calories && calorieTarget is decimal target && target > 0)
        {
            reasons.Add(
                isAdvanced
                    ? $"Estimated calories ({calories:0.#}) are ranked against your daily nutrition target ({target:0.#})."
                    : $"Estimated calories ({calories:0.#}) are available for comparison to your plan.");
        }

        if (isAdvanced)
        {
            reasons.Add("Premium Advanced ranking considers nutritional suitability for the recorded price.");
        }

        return reasons;
    }

    private static IReadOnlyList<string> BuildMissingNotes(RestaurantCatalogDishEntry dish)
    {
        var missing = new List<string>();
        if (dish.EstimatedCalories is null && dish.CaloriesRange is null)
        {
            missing.Add("Calories are not recorded for this dish.");
        }

        if (dish.ProteinG is null && dish.CarbsG is null && dish.FatG is null
            && dish.ProteinRange is null && dish.CarbsRange is null && dish.FatRange is null)
        {
            missing.Add("Macronutrients are not recorded for this dish.");
        }

        if (string.Equals(dish.Provenance, "AiEstimated", StringComparison.OrdinalIgnoreCase)
            || string.Equals(dish.Origin, "traveleat-apify", StringComparison.OrdinalIgnoreCase))
        {
            missing.Add("Ingredients/allergens/nutrition are AI estimates, not restaurant-confirmed.");
        }

        return missing;
    }

    private static BudgetDishDto ToDishDto(
        RestaurantCatalogEntry restaurant,
        RestaurantCatalogDishEntry dish,
        IReadOnlyList<string> reasons,
        IReadOnlyList<string> missing) =>
        new()
        {
            DishId = dish.DishId,
            RestaurantId = restaurant.RestaurantId,
            RestaurantName = restaurant.Name,
            RestaurantLocation = restaurant.Location,
            GoogleMapsUrl = restaurant.GoogleMapsUrl ?? BuildMapsUrl(restaurant),
            DishName = dish.Name,
            DisplayName = dish.DisplayName,
            Description = dish.Description,
            MealCategory = null,
            Price = dish.Price!.Value,
            Currency = dish.Currency!.Trim().ToUpperInvariant(),
            PriceRaw = dish.PriceRaw,
            EstimatedCalories = dish.EstimatedCalories,
            CaloriesRange = dish.CaloriesRange?.Raw,
            ProteinG = dish.ProteinG,
            CarbsG = dish.CarbsG,
            FatG = dish.FatG,
            DietaryType = dish.DietaryType,
            Provenance = dish.Provenance,
            Language = dish.Language,
            IngredientNames = dish.Ingredients.Select(item => item.Name).ToList(),
            IngredientDisplayNames = dish.Ingredients
                .Select(item => item.DisplayName ?? item.Name)
                .ToList(),
            AllergenWarnings = TravelEatMenuNormalizer.MergeAllergenDocuments(dish.AllergenEstimates)
                .Select(item =>
                    $"{item.MappedCatalogAllergenName ?? item.Name}"
                    + (string.IsNullOrWhiteSpace(item.Confidence)
                        ? " (AI estimate)"
                        : $" (AI estimate, confidence {item.Confidence})"))
                .ToList(),
            MenuPhotoUrls = dish.MenuPhotoUrls.ToList(),
            Reasons = reasons,
            MissingDataNotes = missing,
        };

    private static string? BuildMapsUrl(RestaurantCatalogEntry restaurant)
    {
        if (restaurant.Latitude is double lat && restaurant.Longitude is double lon)
        {
            return $"https://www.google.com/maps/search/?api=1&query={lat.ToString(System.Globalization.CultureInfo.InvariantCulture)},{lon.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        }

        if (!string.IsNullOrWhiteSpace(restaurant.Location))
        {
            return "https://www.google.com/maps/search/?api=1&query="
                + Uri.EscapeDataString(restaurant.Name + ", " + restaurant.Location);
        }

        return null;
    }

    private static bool ConflictsWithUserAllergens(
        RestaurantCatalogDishEntry dish,
        IReadOnlySet<Guid> allergenIds) =>
        dish.AllergenIds.Any(allergenIds.Contains);

    private static bool ConflictsWithDislikes(
        RestaurantCatalogDishEntry dish,
        IReadOnlyList<string> dislikes)
    {
        if (dislikes.Count == 0)
        {
            return false;
        }

        if (dislikes.Any(dislike => FoodDislikeResolver.TermMatchesFood(dislike, dish.Name)))
        {
            return true;
        }

        if (dish.DisplayName is not null
            && dislikes.Any(dislike => FoodDislikeResolver.TermMatchesFood(dislike, dish.DisplayName)))
        {
            return true;
        }

        foreach (var ingredient in dish.Ingredients)
        {
            if (dislikes.Any(dislike => FoodDislikeResolver.TermMatchesFood(dislike, ingredient.Name)))
            {
                return true;
            }

            if (ingredient.DisplayName is not null
                && dislikes.Any(dislike => FoodDislikeResolver.TermMatchesFood(dislike, ingredient.DisplayName)))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<IReadOnlyList<string>> LoadDislikesAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var custom = await db.UserFoodDislikes.AsNoTracking()
            .Where(item => item.UserID == userId && item.CustomName != null)
            .Select(item => item.CustomName!)
            .ToListAsync(cancellationToken);
        var linkedFoods = await (
            from dislike in db.UserFoodDislikes.AsNoTracking()
            join food in db.Foods.AsNoTracking() on dislike.FoodID equals food.FoodID
            where dislike.UserID == userId
            select food.Name).ToListAsync(cancellationToken);
        var planningNotes = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.UserID == userId)
            .Select(profile => profile.PlanningPreferences)
            .FirstOrDefaultAsync(cancellationToken);
        var catalogFoodNames = await db.Foods.AsNoTracking()
            .Select(food => food.Name)
            .ToListAsync(cancellationToken);

        return FoodDislikeResolver.Resolve(
            [.. custom, .. linkedFoods],
            planningNotes,
            catalogFoodNames);
    }

    private async Task<BudgetAccessResponse> BuildAccessAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var planAccess = await _planAccess.LoadAsync(db, userId, await TodayAsync(db, userId, cancellationToken), cancellationToken);
        var feature = planAccess.For(DomainRules.Features.BudgetOptimization);
        return new BudgetAccessResponse
        {
            PlanCode = planAccess.PlanCode,
            IsPremium = planAccess.IsPremium,
            AccessMode = feature.AccessMode,
            IsAdvanced = string.Equals(feature.AccessMode, DomainRules.AccessModes.Advanced, StringComparison.Ordinal),
        };
    }

    private static BudgetRecommendResponse EmptyResponse(
        BudgetAccessResponse access,
        string mode,
        decimal? dailyBudget,
        string? budgetCurrency,
        bool hasMealPlan,
        IReadOnlyList<string> mealCategories,
        decimal? calorieTarget,
        IReadOnlyList<string> notes,
        int catalogRestaurants = 0,
        int catalogDishes = 0,
        int excludedAllergen = 0,
        int excludedDislike = 0,
        int excludedOverBudget = 0,
        int excludedCurrency = 0,
        int excludedMissingPrice = 0,
        string? upgradePrompt = null) =>
        new()
        {
            Access = access,
            Mode = mode,
            DailyBudget = dailyBudget,
            BudgetCurrency = budgetCurrency,
            HasMealPlan = hasMealPlan,
            MealCategories = mealCategories,
            CalorieTarget = calorieTarget,
            CatalogRestaurantCount = catalogRestaurants,
            CatalogDishCount = catalogDishes,
            PricedEligibleDishCount = 0,
            ExcludedAllergenDishCount = excludedAllergen,
            ExcludedDislikeDishCount = excludedDislike,
            ExcludedOverBudgetDishCount = excludedOverBudget,
            ExcludedCurrencyMismatchDishCount = excludedCurrency,
            ExcludedMissingPriceDishCount = excludedMissingPrice,
            Dishes = [],
            Combinations = [],
            Notes = notes.ToList(),
            OsmAttribution = OsmAttribution,
            OsmAttributionUrl = OsmAttributionUrl,
            UpgradePrompt = upgradePrompt,
        };

    private static string? NormalizeMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return "OneMeal";
        }

        if (string.Equals(mode, "OneMeal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mode, "one", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mode, "single", StringComparison.OrdinalIgnoreCase))
        {
            return "OneMeal";
        }

        if (string.Equals(mode, "MultipleMeals", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mode, "multiple", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mode, "combo", StringComparison.OrdinalIgnoreCase))
        {
            return "MultipleMeals";
        }

        return null;
    }

    private static string NormalizeName(string value) =>
        string.Join(' ', value.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private async Task<DateOnly> TodayAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        var timeZoneId = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.UserID == userId)
            .Select(profile => profile.TimeZone)
            .FirstOrDefaultAsync(cancellationToken);
        var zone = FindZone(timeZoneId);
        var localNow = TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), zone);
        return DateOnly.FromDateTime(localNow.DateTime);
    }

    private static TimeZoneInfo FindZone(string? timeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            }
            catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }

    private static async Task<MealPlanOutcome?> EnsureUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var role = await db.Users.AsNoTracking()
            .Where(user => user.UserID == userId)
            .Select(user => user.Role)
            .FirstOrDefaultAsync(cancellationToken);
        if (role is null)
        {
            return MealPlanOutcome.NotFound;
        }

        return string.Equals(role, "User", StringComparison.Ordinal)
            ? null
            : MealPlanOutcome.NotRegularUser;
    }
}
