using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Restaurants;
using SmartNutrition.Planning;

namespace SmartNutrition.Restaurants;

/// <summary>
/// FR-027. Limited (Free) and Advanced (Premium) restaurant recommendations from the
/// caller's own profile, nutrition assessment, allergens, dislikes, and budget, scored
/// against catalog <c>Restaurants</c> / <c>RestaurantDishes</c> / <c>DishAllergens</c>
/// plus an optional licensed catalog overlay (file/provider). No invented restaurants,
/// prices, ratings, or numeric Free caps (UsageLimit stays null until the SRS defines one).
/// </summary>
public sealed class RestaurantRecommendationService
{
    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;
    private readonly IRestaurantCatalogSource _catalogSource;

    public RestaurantRecommendationService(
        IUserDatabase database,
        TimeProvider clock,
        IRestaurantCatalogSource catalogSource)
    {
        _database = database;
        _clock = clock;
        _catalogSource = catalogSource;
    }

    public async Task<MealPlanResult<RestaurantAccessResponse>> GetAccessAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<RestaurantAccessResponse>.Fail(gate.Value);
        }

        var access = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<RestaurantAccessResponse>.Ok(access);
    }

    public async Task<MealPlanResult<RestaurantRecommendResponse>> RecommendAsync(
        Guid userId,
        RestaurantRecommendRequest request,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<RestaurantRecommendResponse>.Fail(gate.Value);
        }

        var access = await BuildAccessAsync(db, userId, cancellationToken);
        var feature = (await PlanAccess.LoadAsync(db, userId, await TodayAsync(db, userId, cancellationToken), cancellationToken))
            .For(DomainRules.Features.RestaurantRecommendations);
        if (!feature.IsAvailable)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<RestaurantRecommendResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                "Restaurant recommendations are not available on your current plan.");
        }

        var locationQuery = NormalizeLocation(request.LocationQuery);
        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        var assessment = await db.NutritionAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.AssessedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var allergenIds = await db.UserAllergies.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.AllergenID)
            .ToListAsync(cancellationToken);
        var dislikes = await LoadDislikesAsync(db, userId, cancellationToken);

        var dbRestaurants = await db.Restaurants.AsNoTracking().ToListAsync(cancellationToken);
        var dbDishes = await db.RestaurantDishes.AsNoTracking().ToListAsync(cancellationToken);
        var dishAllergens = await db.DishAllergens.AsNoTracking().ToListAsync(cancellationToken);
        var allergensByDish = dishAllergens
            .GroupBy(item => item.DishID)
            .ToDictionary(group => group.Key, group => group.Select(item => item.AllergenID).ToHashSet());

        var snapshot = await _catalogSource.LoadSnapshotAsync(cancellationToken);
        var catalog = RestaurantCatalogMerger.Merge(dbRestaurants, dbDishes, allergensByDish, snapshot);
        var restaurants = catalog.Restaurants.ToList();
        if (locationQuery is not null)
        {
            restaurants = restaurants
                .Where(item => item.Location != null
                    && item.Location.Contains(locationQuery, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        var restaurantIds = restaurants.Select(item => item.RestaurantId).ToHashSet();
        var dishes = catalog.Dishes
            .Where(item => restaurantIds.Contains(item.RestaurantId))
            .ToList();

        var excludedAllergen = 0;
        var excludedDislike = 0;
        var eligible = new List<(RestaurantCatalogEntry Restaurant, RestaurantCatalogDishEntry Dish)>();
        var restaurantById = restaurants.ToDictionary(item => item.RestaurantId);
        var dishesByRestaurant = dishes
            .GroupBy(item => item.RestaurantId)
            .ToDictionary(group => group.Key, group => group.ToList());

        foreach (var dish in dishes)
        {
            if (!restaurantById.TryGetValue(dish.RestaurantId, out var restaurant))
            {
                continue;
            }

            if (dish.AllergenIds.Any(id => allergenIds.Contains(id)))
            {
                excludedAllergen++;
                continue;
            }

            if (dislikes.Any(dislike => FoodDislikeResolver.TermMatchesFood(dislike, dish.Name)))
            {
                excludedDislike++;
                continue;
            }

            eligible.Add((restaurant, dish));
        }

        var notes = new List<string>();
        notes.AddRange(catalog.AttributionNotes);
        notes.AddRange(catalog.ProviderNotes);

        if (restaurants.Count == 0 && locationQuery is not null)
        {
            notes.Add("No restaurants in the catalog match that search area.");
        }
        else if (catalog.Restaurants.Count == 0)
        {
            notes.Add(
                "The restaurant catalog is empty. Recommendations appear after restaurants and dishes are loaded into the database (or an external restaurant provider is configured).");
        }

        if (assessment is null)
        {
            notes.Add("No nutrition assessment is on file, so calorie and macronutrient fit cannot be scored yet.");
        }

        if (profile?.DailyBudget is null)
        {
            notes.Add("No daily food budget is on file. Budget compatibility is skipped until DailyBudget and BudgetCurrency are set.");
        }

        if (dislikes.Count == 0)
        {
            notes.Add("No explicit food dislikes were found on your profile or planning notes.");
        }

        decimal? perMealCalories = null;
        if (assessment is not null)
        {
            var mealsPerDay = profile?.PreferredMealsPerDay is > 0
                ? profile.PreferredMealsPerDay.Value
                : 3;
            perMealCalories = assessment.CalorieTarget / mealsPerDay;
        }

        var advanced = access.IsAdvanced;
        IReadOnlyList<RecommendedDishDto> dishDtos;
        IReadOnlyList<RecommendedRestaurantDto> restaurantDtos;

        if (advanced)
        {
            dishDtos = RankDishesAdvanced(
                eligible,
                perMealCalories,
                profile?.DailyBudget,
                profile?.BudgetCurrency);
            restaurantDtos = GroupRestaurants(eligible, includeAdvancedNotes: true);
            notes.Add("Advanced mode ranks dishes using recorded nutrition and budget data when present.");
        }
        else
        {
            restaurantDtos = GroupRestaurants(eligible, includeAdvancedNotes: false);
            dishDtos = [];
            notes.Add(
                "Limited mode lists compatible restaurants from the catalog. Premium Advanced adds ranked dishes with nutrition and budget scoring when data exists.");
        }

        // Honest menu-unknown rows: OSM/name-location overlays often have no dishes.
        var eligibleRestaurantIds = eligible.Select(item => item.Restaurant.RestaurantId).ToHashSet();
        var menuUnknown = restaurants
            .Where(item => !dishesByRestaurant.ContainsKey(item.RestaurantId)
                || dishesByRestaurant[item.RestaurantId].Count == 0)
            .Where(item => !eligibleRestaurantIds.Contains(item.RestaurantId))
            .Select(ToMenuUnknownRestaurant)
            .ToList();
        if (menuUnknown.Count > 0)
        {
            restaurantDtos = restaurantDtos.Concat(menuUnknown)
                .OrderByDescending(item => item.CompatibleDishCount)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            notes.Add(
                $"{menuUnknown.Count} restaurant(s) are listed with unknown menus. Allergen, dislike, nutrition, and budget filters cannot be applied until verified dish data is available.");
        }

        var restaurantsWithDishes = restaurants.Count(item =>
            dishesByRestaurant.TryGetValue(item.RestaurantId, out var list) && list.Count > 0);
        if (eligible.Count == 0 && restaurantsWithDishes > 0)
        {
            notes.Add("No catalog dishes remain after applying your recorded allergens and food dislikes.");
        }

        var response = new RestaurantRecommendResponse
        {
            Access = access,
            Mode = advanced ? "Advanced" : "Limited",
            LocationQuery = locationQuery,
            HasNutritionTargets = assessment is not null,
            CalorieTarget = assessment?.CalorieTarget,
            DailyBudget = profile?.DailyBudget,
            BudgetCurrency = profile?.BudgetCurrency,
            CatalogRestaurantCount = restaurants.Count,
            CatalogDishCount = dishes.Count,
            ExcludedAllergenDishCount = excludedAllergen,
            ExcludedDislikeDishCount = excludedDislike,
            Restaurants = restaurantDtos,
            Dishes = dishDtos,
            Notes = notes,
            UpgradePrompt = advanced
                ? null
                : "Premium unlocks Advanced restaurant recommendations: ranked dishes with nutrition fit and budget compatibility when menu prices are recorded.",
        };

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<RestaurantRecommendResponse>.Ok(response);
    }

    private static RecommendedRestaurantDto ToMenuUnknownRestaurant(RestaurantCatalogEntry restaurant) =>
        new()
        {
            RestaurantId = restaurant.RestaurantId,
            Name = restaurant.Name,
            Location = restaurant.Location,
            CompatibleDishCount = 0,
            SampleDishNames = [],
            Reasons =
            [
                "Restaurant name and location are present in the catalog.",
            ],
            MissingDataNotes =
            [
                "Menu is not available from the catalog source.",
                "Allergen and dislike filters could not be applied to dishes.",
                "Dish prices and nutrition values are unknown.",
            ],
        };

    private static IReadOnlyList<RecommendedDishDto> RankDishesAdvanced(
        IReadOnlyList<(RestaurantCatalogEntry Restaurant, RestaurantCatalogDishEntry Dish)> eligible,
        decimal? perMealCalories,
        decimal? dailyBudget,
        string? budgetCurrency)
    {
        var scored = eligible.Select(item =>
        {
            var reasons = new List<string>();
            var missing = new List<string>();
            var score = 0m;

            if (item.Dish.EstimatedCalories is decimal calories)
            {
                if (perMealCalories is decimal target && target > 0)
                {
                    var distance = Math.Abs(calories - target);
                    var closeness = Math.Max(0m, 1m - distance / target);
                    score += closeness * 100m;
                    reasons.Add(
                        distance <= target * 0.25m
                            ? "Calories are near your per-meal target from your nutrition assessment."
                            : "Calories are recorded; farther from your per-meal target than closer options.");
                }
                else
                {
                    missing.Add("Per-meal calorie target unavailable for scoring.");
                }
            }
            else
            {
                missing.Add("Dish calories are not recorded.");
            }

            bool? budgetCompatible = null;
            if (item.Dish.Price is decimal price && item.Dish.Currency is string currency)
            {
                if (dailyBudget is decimal budget && budgetCurrency is string userCurrency
                    && string.Equals(currency, userCurrency, StringComparison.OrdinalIgnoreCase))
                {
                    budgetCompatible = price <= budget;
                    if (budgetCompatible == true)
                    {
                        score += 25m;
                        reasons.Add("Recorded dish price is within your daily food budget.");
                    }
                    else
                    {
                        score -= 10m;
                        reasons.Add("Recorded dish price exceeds your daily food budget.");
                    }
                }
                else if (dailyBudget is null)
                {
                    missing.Add("Budget not set; price is shown without a compatibility flag.");
                }
                else
                {
                    missing.Add("Dish currency does not match your budget currency; price is not compared.");
                }
            }
            else
            {
                missing.Add("Dish price is not recorded.");
            }

            if (item.Dish.ProteinG is not null || item.Dish.CarbsG is not null || item.Dish.FatG is not null)
            {
                reasons.Add("Macronutrient values are recorded on the menu item.");
                score += 5m;
            }
            else
            {
                missing.Add("Macronutrients are not recorded for this dish.");
            }

            reasons.Add("Passes your recorded allergen and dislike filters.");

            return (Score: score, Dto: new RecommendedDishDto
            {
                DishId = item.Dish.DishId,
                RestaurantId = item.Restaurant.RestaurantId,
                RestaurantName = item.Restaurant.Name,
                RestaurantLocation = item.Restaurant.Location,
                DishName = item.Dish.Name,
                EstimatedCalories = item.Dish.EstimatedCalories,
                ProteinG = item.Dish.ProteinG,
                CarbsG = item.Dish.CarbsG,
                FatG = item.Dish.FatG,
                Price = item.Dish.Price,
                Currency = item.Dish.Currency,
                BudgetCompatible = budgetCompatible,
                Reasons = reasons,
                MissingDataNotes = missing,
            });
        })
        .OrderByDescending(item => item.Score)
        .ThenBy(item => item.Dto.DishName, StringComparer.OrdinalIgnoreCase)
        .Select(item => item.Dto)
        .ToList();

        return scored;
    }

    private static IReadOnlyList<RecommendedRestaurantDto> GroupRestaurants(
        IReadOnlyList<(RestaurantCatalogEntry Restaurant, RestaurantCatalogDishEntry Dish)> eligible,
        bool includeAdvancedNotes)
    {
        return eligible
            .GroupBy(item => item.Restaurant.RestaurantId)
            .Select(group =>
            {
                var restaurant = group.First().Restaurant;
                var dishes = group.Select(item => item.Dish).ToList();
                var reasons = new List<string>
                {
                    $"{dishes.Count} catalog dish(es) remain after allergen and dislike filters.",
                };
                var missing = new List<string>();
                if (dishes.All(dish => dish.EstimatedCalories is null))
                {
                    missing.Add("No dish calories are recorded for this restaurant.");
                }

                if (dishes.All(dish => dish.Price is null))
                {
                    missing.Add("No dish prices are recorded for this restaurant.");
                }

                if (includeAdvancedNotes)
                {
                    reasons.Add("Included because at least one dish qualifies for Advanced ranking.");
                }

                return new RecommendedRestaurantDto
                {
                    RestaurantId = restaurant.RestaurantId,
                    Name = restaurant.Name,
                    Location = restaurant.Location,
                    CompatibleDishCount = dishes.Count,
                    SampleDishNames = dishes
                        .OrderBy(dish => dish.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(dish => dish.Name)
                        .Take(5)
                        .ToList(),
                    Reasons = reasons,
                    MissingDataNotes = missing,
                };
            })
            .OrderByDescending(item => item.CompatibleDishCount)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<RestaurantAccessResponse> BuildAccessAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var today = await TodayAsync(db, userId, cancellationToken);
        var plan = await PlanAccess.LoadAsync(db, userId, today, cancellationToken);
        var feature = plan.For(DomainRules.Features.RestaurantRecommendations);
        var advanced = string.Equals(feature.AccessMode, DomainRules.AccessModes.Advanced, StringComparison.Ordinal)
            || string.Equals(feature.AccessMode, DomainRules.AccessModes.Included, StringComparison.Ordinal);

        string limitNote;
        if (advanced)
        {
            limitNote = "Advanced restaurant recommendations: ranked dishes with nutrition and budget scoring when menu data exists.";
        }
        else if (string.Equals(feature.AccessMode, DomainRules.AccessModes.Limited, StringComparison.Ordinal))
        {
            limitNote = feature.UsageLimit is int limit
                ? $"Limited restaurant recommendations (plan allowance {limit})."
                : "Limited restaurant recommendations. A numeric Free allowance is not defined in the SRS yet, so no usage cap is applied until PlanEntitlements.UsageLimit is set.";
        }
        else
        {
            limitNote = "Restaurant recommendations are not available on your current plan.";
        }

        return new RestaurantAccessResponse
        {
            PlanCode = plan.PlanCode,
            IsPremium = plan.IsPremium,
            AccessMode = feature.AccessMode,
            IsAdvanced = advanced,
            UsageLimit = feature.UsageLimit,
            LimitNote = limitNote,
        };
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

    private async Task<DateOnly> TodayAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(profile => profile.UserID == userId)
            .Select(profile => profile.TimeZone)
            .FirstOrDefaultAsync(cancellationToken);
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(
                string.IsNullOrWhiteSpace(timeZone) ? "Asia/Beirut" : timeZone);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), tz).DateTime);
        }
        catch (TimeZoneNotFoundException)
        {
            return DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        }
        catch (InvalidTimeZoneException)
        {
            return DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        }
    }

    private static string? NormalizeLocation(string? locationQuery)
    {
        var trimmed = locationQuery?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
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
