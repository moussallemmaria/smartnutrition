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
        var dietPreferences = await LoadDietPreferencesAsync(db, userId, cancellationToken);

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
        var excludedDiet = 0;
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

            // FR-036. Recorded dietary preferences filter the menu here as well.
            if (!RestaurantDietFilter.Allows(dish.DietaryType, dietPreferences))
            {
                excludedDiet++;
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
        var mealTargets = new RestaurantMealScorer.MealTargets(null, null, null, null);
        if (assessment is not null)
        {
            var mealsPerDay = profile?.PreferredMealsPerDay is > 0
                ? profile.PreferredMealsPerDay.Value
                : 3;
            perMealCalories = assessment.CalorieTarget / mealsPerDay;
            mealTargets = new RestaurantMealScorer.MealTargets(
                decimal.Round(perMealCalories.Value, 0, MidpointRounding.AwayFromZero),
                decimal.Round(assessment.ProteinTargetG / mealsPerDay, 1, MidpointRounding.AwayFromZero),
                decimal.Round(assessment.CarbTargetG / mealsPerDay, 1, MidpointRounding.AwayFromZero),
                decimal.Round(assessment.FatTargetG / mealsPerDay, 1, MidpointRounding.AwayFromZero));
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

        // FR-036. Every listed dish gets a nutrition analysis, on Free and Premium alike.
        var dishById = eligible.GroupBy(item => item.Dish.DishId).ToDictionary(group => group.Key, group => group.First().Dish);
        foreach (var dto in dishDtos)
        {
            if (dishById.TryGetValue(dto.DishId, out var analyzed))
            {
                dto.Analysis = RestaurantDishAnalyzer.Analyze(analyzed, mealTargets);
            }
        }

        if (dietPreferences.Count > 0)
        {
            notes.Add($"Only dishes the menu marks as fitting {string.Join(" and ", dietPreferences)} are shown.");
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
            ExcludedDietDishCount = excludedDiet,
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

    /// <summary>
    /// This meal's share of the daily targets, from the plan's own layout for that many meals
    /// (drinks excluded). Several snacks share the first snack's share. Unknown types split evenly.
    /// </summary>
    public static decimal SlotShare(string slotType, IReadOnlyList<string> slotTypesThatDay)
    {
        if (slotType == "Drink")
        {
            return 0m;
        }

        var meals = slotTypesThatDay.Count(type => type != "Drink");
        if (meals <= 0)
        {
            return 0m;
        }

        foreach (var (type, share) in MealPlanRules.LayoutFor(meals))
        {
            if (type == slotType)
            {
                return share;
            }
        }

        return 1m / meals;
    }

    private static string SlotKindLabel(string slotType) => slotType switch
    {
        "Drink" => "non-alcoholic drinks",
        "Snack" => "light sides or sweets",
        "Breakfast" => "breakfast dishes",
        "Lunch" => "lunch dishes",
        "Dinner" => "dinner dishes",
        _ => "main dishes",
    };

    /// <summary>
    /// FR-034 / FR-035. Up to <see cref="DishesPerMeal"/> suitable dishes for one meal of the
    /// caller's plan that is set to Restaurant. Offers only dishes of the right kind for the meal
    /// (<see cref="RestaurantDishCourse"/>) and ranks against that meal's own share of the day.
    /// Excludes recorded allergens (including AI
    /// estimates), dislikes, dietary types that conflict with Vegetarian/Vegan/Pescatarian
    /// preferences, and dishes whose recorded price is above the daily budget in the same
    /// currency (FR-028; never converted). Ranks by closeness to the meal's calorie and
    /// macronutrient share, with a bonus for preferred cuisines (<see cref="RestaurantMealScorer"/>).
    /// Advanced (Premium) also gets the budget-compatible flag. The chosen dish is not stored.
    /// </summary>
    public async Task<MealPlanResult<SlotRestaurantDishesResponse>> RecommendForSlotAsync(
        Guid userId,
        Guid slotId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SlotRestaurantDishesResponse>.Fail(gate.Value);
        }

        // Ownership: the slot's plan must belong to the caller (plus row-level security).
        var owned = await (
            from slot in db.MealSlots.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on slot.PlanDayID equals day.PlanDayID
            join plan in db.MealPlans.AsNoTracking() on day.PlanID equals plan.PlanID
            where slot.SlotID == slotId && plan.UserID == userId
            select new { Slot = slot, day.PlanDayID, plan.AssessmentID })
            .SingleOrDefaultAsync(cancellationToken);
        if (owned is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SlotRestaurantDishesResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That meal was not found in your plan.");
        }

        if (!string.Equals(owned.Slot.PreparationMode, "Restaurant", StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SlotRestaurantDishesResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Switch this meal to ordering from a restaurant to see restaurant dishes.");
        }

        var access = await BuildAccessAsync(db, userId, cancellationToken);
        var feature = (await _planAccess.LoadAsync(db, userId, await TodayAsync(db, userId, cancellationToken), cancellationToken))
            .For(DomainRules.Features.RestaurantRecommendations);
        if (!feature.IsAvailable)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<SlotRestaurantDishesResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                "Restaurant recommendations are not available on your current plan.");
        }

        var profile = await db.UserProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        var assessment = await db.NutritionAssessments.AsNoTracking()
            .SingleOrDefaultAsync(item => item.AssessmentID == owned.AssessmentID, cancellationToken);
        // This meal's share of the day, as the plan splits it (e.g. lunch 30%, a snack 10%,
        // the drink none), so a snack is not matched against a full meal's calories.
        var slotTypesThatDay = await db.MealSlots.AsNoTracking()
            .Where(item => item.PlanDayID == owned.PlanDayID)
            .Select(item => item.SlotType)
            .ToListAsync(cancellationToken);
        var slotShare = SlotShare(owned.Slot.SlotType, slotTypesThatDay);
        decimal? MealShare(decimal? daily, int digits) =>
            daily is decimal value && slotShare > 0
                ? decimal.Round(value * slotShare, digits, MidpointRounding.AwayFromZero)
                : null;
        var mealCalories = MealShare(assessment?.CalorieTarget, 0);
        var targets = new RestaurantMealScorer.MealTargets(
            mealCalories,
            MealShare(assessment?.ProteinTargetG, 1),
            MealShare(assessment?.CarbTargetG, 1),
            MealShare(assessment?.FatTargetG, 1));

        var allergenIds = await db.UserAllergies.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.AllergenID)
            .ToListAsync(cancellationToken);
        var allergenNameToId = await db.Allergens.AsNoTracking()
            .ToDictionaryAsync(item => item.Name, item => item.AllergenID, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var dislikes = await LoadDislikesAsync(db, userId, cancellationToken);
        var dietPreferences = await LoadDietPreferencesAsync(db, userId, cancellationToken);
        var cuisinePreferences = await (
            from link in db.UserCuisines.AsNoTracking()
            join cuisine in db.Cuisines.AsNoTracking() on link.CuisineID equals cuisine.CuisineID
            where link.UserID == userId
            orderby cuisine.Name
            select cuisine.Name).ToListAsync(cancellationToken);
        var dailyBudget = profile?.DailyBudget;
        var budgetCurrency = string.IsNullOrWhiteSpace(profile?.BudgetCurrency) ? null : profile!.BudgetCurrency!.Trim();

        var dbRestaurants = await CatalogAvailability.ActiveRestaurants(db).ToListAsync(cancellationToken); // FR-077 Part 9D
        var dbDishes = await CatalogAvailability.OfferableDishes(db).ToListAsync(cancellationToken);
        var exclusions = await RestaurantCatalogExclusions.LoadAsync(db, cancellationToken); // FR-077 Part 9F
        var allergensByDish = (await db.DishAllergens.AsNoTracking().ToListAsync(cancellationToken))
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
        await scope.CommitAsync(cancellationToken);

        var restaurantById = catalog.Restaurants.ToDictionary(item => item.RestaurantId);
        var excludedAllergen = 0;
        var excludedDislike = 0;
        var excludedDiet = 0;
        var excludedBudget = 0;
        var excludedCourse = 0;
        var eligible = new List<(RestaurantCatalogEntry Restaurant, RestaurantCatalogDishEntry Dish)>();
        foreach (var dish in catalog.Dishes)
        {
            if (!restaurantById.TryGetValue(dish.RestaurantId, out var restaurant))
            {
                continue;
            }

            // Only dishes of the right kind and time of day for this meal (breakfast dishes for
            // breakfast, no desserts for lunch, no beer for the drink).
            if (!RestaurantDishCourse.FitsMeal(dish.Name, dish.DisplayName, dish.Description, owned.Slot.SlotType)
                || RestaurantDishCourse.IsAlcoholic(dish.Name, dish.DisplayName))
            {
                excludedCourse++;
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

            if (!RestaurantDietFilter.Allows(dish.DietaryType, dietPreferences))
            {
                excludedDiet++;
                continue;
            }

            if (ExceedsBudget(dish, dailyBudget, budgetCurrency))
            {
                excludedBudget++;
                continue;
            }

            eligible.Add((restaurant, dish));
        }

        var advanced = access.IsAdvanced;
        var dishes = RestaurantMealScorer.Rank(eligible, targets, cuisinePreferences)
            .Take(DishesPerMeal)
            .Select(item =>
            {
                var reasons = item.Reasons.ToList();
                var missing = item.Missing.ToList();
                bool? budgetCompatible = null;
                if (SameCurrencyPrice(item.Dish, budgetCurrency) is decimal price && dailyBudget is decimal budget)
                {
                    // Over-budget dishes were excluded above, so a compared price is within budget.
                    if (advanced)
                    {
                        budgetCompatible = price <= budget;
                        reasons.Add("Recorded dish price is within your daily food budget.");
                    }
                }
                else if (item.Dish.Price is null)
                {
                    missing.Add("Dish price is not recorded.");
                }
                else if (dailyBudget is not null)
                {
                    missing.Add("Dish currency does not match your budget currency; price is not compared.");
                }

                reasons.Add("Passes your recorded allergen, dislike, and dietary filters (AI allergen estimates are treated conservatively).");
                var dto = ToDishDto(item.Restaurant, item.Dish, reasons, missing, budgetCompatible);
                dto.Analysis = RestaurantDishAnalyzer.Analyze(item.Dish, targets);
                return dto;
            })
            .ToList();

        var notes = new List<string>
        {
            "Ingredients, allergens, and nutrition are AI-generated estimates and may not reflect the restaurant's actual preparation. Confirm allergen information directly with the restaurant.",
            "Your dish choice is kept on this device only; order directly from the restaurant.",
        };
        notes.AddRange(catalog.AttributionNotes);
        if (catalog.Dishes.Count == 0)
        {
            notes.Add("No restaurant menus are loaded yet, so no dishes can be suggested.");
        }
        else if (dishes.Count == 0 && excludedCourse > 0 && excludedAllergen + excludedDislike + excludedDiet + excludedBudget == 0)
        {
            notes.Add($"The loaded menus have no {SlotKindLabel(owned.Slot.SlotType)} to suggest for this meal.");
        }
        else if (dishes.Count == 0)
        {
            notes.Add("Menus are loaded, but no dishes remain after your allergies, dislikes, and dietary preferences.");
        }

        if (mealCalories is null)
        {
            notes.Add("No calorie target is available for this meal, so dishes are not ranked by calories.");
        }

        if (dietPreferences.Count > 0)
        {
            notes.Add($"Only dishes the menu marks as fitting {string.Join(" and ", dietPreferences)} are shown.");
        }

        if (dailyBudget is not null && budgetCurrency is not null)
        {
            notes.Add($"Dishes priced above your daily budget ({dailyBudget:0.##} {budgetCurrency}) are left out. Prices in other currencies are not converted.");
        }
        else
        {
            notes.Add("No daily budget is on file, so dish prices are not compared.");
        }

        if (dishes.Count is > 0 and < DishesPerMeal)
        {
            notes.Add($"Only {dishes.Count} dish{(dishes.Count == 1 ? "" : "es")} fit all of your restrictions right now.");
        }

        if (!advanced)
        {
            notes.Add("Premium also marks which dishes fit your budget when menu prices and your budget use the same currency.");
        }

        return MealPlanResult<SlotRestaurantDishesResponse>.Ok(new SlotRestaurantDishesResponse
        {
            SlotId = owned.Slot.SlotID,
            SlotType = owned.Slot.SlotType,
            PreparationMode = owned.Slot.PreparationMode,
            Mode = advanced ? "Advanced" : "Limited",
            MealCalorieTarget = mealCalories,
            CatalogDishCount = catalog.Dishes.Count,
            ExcludedAllergenDishCount = excludedAllergen,
            ExcludedDislikeDishCount = excludedDislike,
            ExcludedDietDishCount = excludedDiet,
            ExcludedBudgetDishCount = excludedBudget,
            MealProteinTargetG = targets.ProteinG,
            CuisinePreferences = cuisinePreferences,
            Dishes = dishes,
            Notes = notes,
            OsmAttribution = "© OpenStreetMap contributors",
            OsmAttributionUrl = "https://www.openstreetmap.org/copyright",
        });
    }

    // FR-034 / FR-036. Vegetarian / Vegan / Pescatarian preferences the menu can prove.
    private static async Task<IReadOnlyList<string>> LoadDietPreferencesAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var names = await (
            from link in db.UserDietaryPreferences.AsNoTracking()
            join preference in db.DietaryPreferences.AsNoTracking()
                on link.DietaryPreferenceID equals preference.DietaryPreferenceID
            where link.UserID == userId
            select preference.Name).ToListAsync(cancellationToken);
        return RestaurantDietFilter.FilterablePreferences(names);
    }

    // FR-034 / FR-035: three suitable dishes per meal.
    public const int DishesPerMeal = 3;

    // FR-028. Only an exact currency match is compared; nothing is converted or assumed.
    private static decimal? SameCurrencyPrice(RestaurantCatalogDishEntry dish, string? budgetCurrency) =>
        dish.Price is decimal price
            && budgetCurrency is not null
            && string.Equals(dish.Currency?.Trim(), budgetCurrency, StringComparison.OrdinalIgnoreCase)
            ? price
            : null;

    private static bool ExceedsBudget(RestaurantCatalogDishEntry dish, decimal? dailyBudget, string? budgetCurrency) =>
        dailyBudget is decimal budget && SameCurrencyPrice(dish, budgetCurrency) is decimal price && price > budget;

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
