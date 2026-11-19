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
    private readonly IPlanAccessLoader _planAccess;

    public RestaurantRecommendationService(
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
        var feature = (await _planAccess.LoadAsync(db, userId, await TodayAsync(db, userId, cancellationToken), cancellationToken))
            .For(DomainRules.Features.RestaurantRecommendations);
        if (!feature.IsAvailable)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<RestaurantRecommendResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                "Restaurant recommendations are not available on your current plan.");
        }

        var locationQuery = NormalizeText(request.LocationQuery);
        var nameQuery = NormalizeText(request.NameQuery);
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
        var allergenNameToId = await db.Allergens.AsNoTracking()
            .ToDictionaryAsync(item => item.Name, item => item.AllergenID, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var dislikes = await LoadDislikesAsync(db, userId, cancellationToken);

        var dbRestaurants = await db.Restaurants.AsNoTracking().ToListAsync(cancellationToken);
        var dbDishes = await db.RestaurantDishes.AsNoTracking().ToListAsync(cancellationToken);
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
            allergenNameToId);
        var restaurants = catalog.Restaurants.ToList();
        if (locationQuery is not null)
        {
            restaurants = restaurants
                .Where(item => item.Location != null
                    && item.Location.Contains(locationQuery, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (nameQuery is not null)
        {
            restaurants = restaurants
                .Where(item => item.Name.Contains(nameQuery, StringComparison.OrdinalIgnoreCase))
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

            if (ConflictsWithUserAllergens(dish, allergenIds))
            {
                excludedAllergen++;
                continue;
            }

            if (ConflictsWithDislikes(dish, dislikes))
            {
                excludedDislike++;
                continue;
            }

            eligible.Add((restaurant, dish));
        }

        var notes = new List<string>
        {
            "Ingredients, allergens, and nutrition are AI-generated estimates and may not reflect the restaurant's actual preparation. Confirm allergen information directly with the restaurant.",
        };
        notes.AddRange(catalog.AttributionNotes);
        notes.AddRange(catalog.ProviderNotes);

        if (restaurants.Count == 0 && (locationQuery is not null || nameQuery is not null))
        {
            notes.Add("No restaurants in the catalog match that search.");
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
            // Free still sees compatible menu items (unranked) so imported menus are usable.
            dishDtos = eligible
                .Select(item => ToDishDto(
                    item.Restaurant,
                    item.Dish,
                    ["Listed because this dish passes your allergen and dislike filters."],
                    BuildLimitedMissingNotes(item.Dish),
                    budgetCompatible: null))
                .OrderBy(item => item.DishName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            notes.Add(
                "Limited mode lists compatible restaurants and menu items. Premium Advanced adds nutrition/budget ranking.");
        }

        // Honest menu-unavailable rows: OSM locations without Travel Eat / DB menus.
        var eligibleRestaurantIds = eligible.Select(item => item.Restaurant.RestaurantId).ToHashSet();
        var menuUnavailable = restaurants
            .Where(item => !item.HasMenu)
            .Where(item => !eligibleRestaurantIds.Contains(item.RestaurantId))
            .Select(ToMenuUnavailableRestaurant)
            .ToList();
        if (menuUnavailable.Count > 0)
        {
            restaurantDtos = restaurantDtos.Concat(menuUnavailable)
                .OrderByDescending(item => item.HasMenu)
                .ThenByDescending(item => item.CompatibleDishCount)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            notes.Add(
                $"{menuUnavailable.Count} restaurant(s) have no imported menu yet. They are listed for discovery only; this is not the same as zero compatible dishes.");
        }

        var restaurantsWithDishes = restaurants.Count(item => item.HasMenu);
        if (eligible.Count == 0 && restaurantsWithDishes > 0)
        {
            notes.Add("Menu data is available, but no dishes remain after applying your recorded allergens and food dislikes.");
        }

        var response = new RestaurantRecommendResponse
        {
            Access = access,
            Mode = advanced ? "Advanced" : "Limited",
            LocationQuery = locationQuery,
            NameQuery = nameQuery,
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
            OsmAttribution = "© OpenStreetMap contributors",
            OsmAttributionUrl = "https://www.openstreetmap.org/copyright",
            UpgradePrompt = advanced
                ? null
                : "Premium unlocks Advanced restaurant recommendations: ranked dishes with nutrition fit and budget compatibility when menu prices are recorded.",
        };

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<RestaurantRecommendResponse>.Ok(response);
    }

    public async Task<MealPlanResult<RestaurantDetailResponse>> GetRestaurantAsync(
        Guid userId,
        Guid restaurantId,
        CancellationToken cancellationToken)
    {
        // Detail always includes imported dishes (after allergen/dislike filters), even on Free.
        // Ranking remains Advanced-only via RecommendAsync.
        var recommend = await RecommendAsync(
            userId,
            new RestaurantRecommendRequest(),
            cancellationToken);
        if (recommend.Outcome != MealPlanOutcome.Success || recommend.Value is null)
        {
            return MealPlanResult<RestaurantDetailResponse>.Fail(
                recommend.Outcome,
                recommend.Message ?? "Restaurant details are unavailable.");
        }

        var restaurant = recommend.Value.Restaurants.FirstOrDefault(item => item.RestaurantId == restaurantId);
        if (restaurant is null)
        {
            return MealPlanResult<RestaurantDetailResponse>.Fail(
                MealPlanOutcome.NotFound,
                "Restaurant was not found in the catalog.");
        }

        var dishes = recommend.Value.Dishes
            .Where(item => item.RestaurantId == restaurantId)
            .ToList();
        if (dishes.Count == 0 && restaurant.HasMenu)
        {
            // Rebuild unranked dish cards for Free detail from sample names is insufficient;
            // re-run recommend path notes already explain filters. Leave empty when none eligible.
            dishes = [];
        }

        var notes = recommend.Value.Notes.ToList();
        if (restaurant.HasMenu && dishes.Count == 0 && recommend.Value.Mode == "Limited")
        {
            notes.Add(
                "This restaurant has an imported menu. Compatible dish cards appear here after filters; Premium Advanced adds ranking.");
        }

        return MealPlanResult<RestaurantDetailResponse>.Ok(new RestaurantDetailResponse
        {
            Restaurant = restaurant,
            Dishes = dishes,
            Notes = notes,
            OsmAttribution = recommend.Value.OsmAttribution,
            OsmAttributionUrl = recommend.Value.OsmAttributionUrl,
        });
    }

    private static RecommendedRestaurantDto ToMenuUnavailableRestaurant(RestaurantCatalogEntry restaurant) =>
        new()
        {
            RestaurantId = restaurant.RestaurantId,
            Name = restaurant.Name,
            Location = restaurant.Location,
            Latitude = restaurant.Latitude,
            Longitude = restaurant.Longitude,
            GoogleMapsUrl = restaurant.GoogleMapsUrl ?? BuildMapsUrl(restaurant),
            SourceUrl = restaurant.SourceUrl,
            HasMenu = false,
            MenuStatus = "unavailable",
            CompatibleDishCount = 0,
            CatalogDishCount = 0,
            SampleDishNames = [],
            Reasons =
            [
                "Restaurant name and location are present in the OpenStreetMap catalog.",
            ],
            MissingDataNotes =
            [
                "Menu has not been imported for this restaurant.",
                "This is not a zero-compatible-dish result; no menu rows exist to filter.",
                "Allergen, dislike, nutrition, and budget checks require imported dishes.",
            ],
        };

    private static bool ConflictsWithUserAllergens(
        RestaurantCatalogDishEntry dish,
        IReadOnlyList<Guid> userAllergenIds)
    {
        if (dish.AllergenIds.Any(userAllergenIds.Contains))
        {
            return true;
        }

        // Conservative: any AI estimate mapped to a user allergen excludes the dish.
        return false;
    }

    private static bool ConflictsWithDislikes(
        RestaurantCatalogDishEntry dish,
        IReadOnlyList<string> dislikes)
    {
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

    private static string? BuildMapsUrl(RestaurantCatalogEntry restaurant)
    {
        if (restaurant.Latitude is double lat && restaurant.Longitude is double lon)
        {
            return $"https://www.google.com/maps/search/?api=1&query={lat.ToString(System.Globalization.CultureInfo.InvariantCulture)},{lon.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        }

        if (!string.IsNullOrWhiteSpace(restaurant.Location))
        {
            return "https://www.google.com/maps/search/?api=1&query=" + Uri.EscapeDataString(restaurant.Name + ", " + restaurant.Location);
        }

        return null;
    }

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
                    if (item.Dish.CaloriesRange?.Raw is not null)
                    {
                        reasons.Add(
                            "Estimated calorie range midpoint is compared to your per-meal target; this is not a laboratory measurement.");
                    }
                    else
                    {
                        reasons.Add(
                            distance <= target * 0.25m
                                ? "Calories are near your per-meal target from your nutrition assessment."
                                : "Calories are recorded; farther from your per-meal target than closer options.");
                    }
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

            if (item.Dish.ProteinG is not null || item.Dish.CarbsG is not null || item.Dish.FatG is not null
                || item.Dish.ProteinRange is not null || item.Dish.CarbsRange is not null || item.Dish.FatRange is not null)
            {
                reasons.Add("Macronutrient estimates are present on the menu item.");
                score += 5m;
            }
            else
            {
                missing.Add("Macronutrients are not recorded for this dish.");
            }

            reasons.Add("Passes your recorded allergen and dislike filters (AI allergen estimates are treated conservatively).");
            if (string.Equals(item.Dish.Provenance, "AiEstimated", StringComparison.OrdinalIgnoreCase)
                || string.Equals(item.Dish.Origin, "traveleat-apify", StringComparison.OrdinalIgnoreCase))
            {
                missing.Add("Ingredients/allergens/nutrition are AI estimates, not restaurant-confirmed.");
            }

            return (Score: score, Dto: ToDishDto(item.Restaurant, item.Dish, reasons, missing, budgetCompatible));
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
                    Latitude = restaurant.Latitude,
                    Longitude = restaurant.Longitude,
                    GoogleMapsUrl = restaurant.GoogleMapsUrl ?? BuildMapsUrl(restaurant),
                    SourceUrl = restaurant.SourceUrl,
                    HasMenu = true,
                    MenuStatus = "available",
                    CompatibleDishCount = dishes.Count,
                    CatalogDishCount = dishes.Count,
                    SampleDishNames = dishes
                        .OrderBy(dish => dish.Name, StringComparer.OrdinalIgnoreCase)
                        .Select(dish => dish.DisplayName ?? dish.Name)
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

    private static RecommendedDishDto ToDishDto(
        RestaurantCatalogEntry restaurant,
        RestaurantCatalogDishEntry dish,
        IReadOnlyList<string> reasons,
        IReadOnlyList<string> missing,
        bool? budgetCompatible) =>
        new()
        {
            DishId = dish.DishId,
            RestaurantId = restaurant.RestaurantId,
            RestaurantName = restaurant.Name,
            RestaurantLocation = restaurant.Location,
            DishName = dish.Name,
            DisplayName = dish.DisplayName,
            Description = dish.Description,
            EstimatedCalories = dish.EstimatedCalories,
            CaloriesRange = dish.CaloriesRange?.Raw,
            ProteinG = dish.ProteinG,
            ProteinRange = dish.ProteinRange?.Raw,
            CarbsG = dish.CarbsG,
            CarbsRange = dish.CarbsRange?.Raw,
            FatG = dish.FatG,
            FatRange = dish.FatRange?.Raw,
            ServingSizeRange = dish.ServingSizeRange?.Raw,
            Price = dish.Price,
            Currency = dish.Currency,
            PriceRaw = dish.PriceRaw,
            DietaryType = dish.DietaryType,
            BudgetCompatible = budgetCompatible,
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

    private async Task<RestaurantAccessResponse> BuildAccessAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var today = await TodayAsync(db, userId, cancellationToken);
        var plan = await _planAccess.LoadAsync(db, userId, today, cancellationToken);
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

    private static string? NormalizeText(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    private static IReadOnlyList<string> BuildLimitedMissingNotes(RestaurantCatalogDishEntry dish)
    {
        var missing = new List<string>();
        if (dish.Price is null)
        {
            missing.Add("Dish price is not recorded.");
        }

        if (dish.CaloriesRange is null && dish.EstimatedCalories is null)
        {
            missing.Add("Dish calories are not recorded.");
        }
        else if (dish.CaloriesRange is not null)
        {
            missing.Add("Calorie values are AI-estimated ranges, not laboratory measurements.");
        }

        if (string.Equals(dish.Provenance, "AiEstimated", StringComparison.OrdinalIgnoreCase)
            || string.Equals(dish.Origin, "traveleat-apify", StringComparison.OrdinalIgnoreCase))
        {
            missing.Add("Ingredients/allergens/nutrition are AI estimates, not restaurant-confirmed.");
        }

        return missing;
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
