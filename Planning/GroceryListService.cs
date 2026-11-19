using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-026 / FR-033. Builds a grocery list from the caller's confirmed home-cooking
/// meal selections and MealIngredients. Free → Basic; Premium → Optimized.
/// </summary>
public sealed class GroceryListService
{
    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;
    private readonly IPlanAccessLoader _planAccess;

    public GroceryListService(IUserDatabase database, TimeProvider clock, IPlanAccessLoader planAccess)
    {
        _database = database;
        _clock = clock;
        _planAccess = planAccess;
    }

    public async Task<MealPlanResult<GroceryAccessResponse>> GetAccessAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<GroceryAccessResponse>.Fail(access.Value);
        }

        var response = await BuildAccessAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<GroceryAccessResponse>.Ok(response);
    }

    public async Task<MealPlanResult<GroceryListResponse>> GetCurrentAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var access = await EnsureUserAsync(scope.Db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<GroceryListResponse>.Fail(access.Value);
        }

        var plan = await CurrentPlanAsync(scope.Db, userId, cancellationToken);
        if (plan is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<GroceryListResponse>.Fail(
                MealPlanOutcome.NotFound,
                "Create a meal plan before opening a grocery list.");
        }

        var list = await scope.Db.GroceryLists.AsNoTracking()
            .Where(item => item.UserID == userId && item.PlanID == plan.PlanID)
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (list is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<GroceryListResponse>.Fail(
                MealPlanOutcome.NotFound,
                "No grocery list yet. Generate one from your confirmed meal choices.");
        }

        var response = await BuildListResponseAsync(scope.Db, userId, list, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<GroceryListResponse>.Ok(response);
    }

    public async Task<MealPlanResult<GroceryListResponse>> GenerateAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var userAccess = await EnsureUserAsync(db, userId, cancellationToken);
        if (userAccess is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<GroceryListResponse>.Fail(userAccess.Value);
        }

        var plan = await CurrentPlanAsync(db, userId, cancellationToken);
        if (plan is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<GroceryListResponse>.Fail(
                MealPlanOutcome.NotFound,
                "Create a meal plan before generating a grocery list.");
        }

        var feature = (await _planAccess.LoadAsync(db, userId, await TodayAsync(db, userId, cancellationToken), cancellationToken))
            .For(DomainRules.Features.GroceryList);
        if (!feature.IsAvailable)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<GroceryListResponse>.Fail(
                MealPlanOutcome.SubscriptionRequired,
                "Grocery lists are not available on your current plan.");
        }

        var optimized = string.Equals(feature.AccessMode, DomainRules.AccessModes.Optimized, StringComparison.Ordinal);
        var listType = optimized ? "Optimized" : "Basic";

        var selected = await (
            from slot in db.MealSlots.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on slot.PlanDayID equals day.PlanDayID
            where day.PlanID == plan.PlanID
                && slot.PreparationMode == "Home"
                && slot.SelectedMealID != null
            select new { slot.SlotID, MealId = slot.SelectedMealID!.Value })
            .ToListAsync(cancellationToken);

        var homeSlots = await (
            from slot in db.MealSlots.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on slot.PlanDayID equals day.PlanDayID
            where day.PlanID == plan.PlanID && slot.PreparationMode == "Home"
            select slot.SlotID)
            .CountAsync(cancellationToken);

        var unselectedHomeSlots = Math.Max(0, homeSlots - selected.Count);
        if (selected.Count == 0)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<GroceryListResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Confirm at least one home-cooking meal on your plan before generating a grocery list.");
        }

        var mealIds = selected.Select(item => item.MealId).Distinct().ToList();
        var ingredientRows = await (
            from ingredient in db.MealIngredients.AsNoTracking()
            join food in db.Foods.AsNoTracking() on ingredient.FoodID equals food.FoodID
            where mealIds.Contains(ingredient.MealID) && ingredient.QuantityGrams > 0
            select new GroceryListAggregator.IngredientRow(
                ingredient.MealID,
                ingredient.FoodID,
                food.Name,
                ingredient.QuantityGrams))
            .ToListAsync(cancellationToken);

        var mealsWithIngredients = ingredientRows.Select(row => row.MealId).Distinct().Count();
        var mealsMissingIngredients = mealIds.Count - mealsWithIngredients;
        var aggregated = GroceryListAggregator.Aggregate(ingredientRows, optimized);

        var prices = optimized
            ? await LatestPricesAsync(db, aggregated.Select(item => item.FoodId).ToList(), cancellationToken)
            : new Dictionary<Guid, (decimal PricePer100g, string Currency)>();

        // Replace any previous lists for this plan so regenerate never leaves duplicates.
        var previous = await db.GroceryLists
            .Where(item => item.UserID == userId && item.PlanID == plan.PlanID)
            .ToListAsync(cancellationToken);
        if (previous.Count > 0)
        {
            var previousIds = previous.Select(item => item.GroceryListID).ToList();
            var oldItems = await db.GroceryListItems
                .Where(item => previousIds.Contains(item.GroceryListID))
                .ToListAsync(cancellationToken);
            db.GroceryListItems.RemoveRange(oldItems);
            db.GroceryLists.RemoveRange(previous);
            await db.SaveChangesAsync(cancellationToken);
        }

        var listId = Guid.NewGuid();
        var createdAt = _clock.GetUtcNow().UtcDateTime;
        db.GroceryLists.Add(new GroceryList
        {
            GroceryListID = listId,
            UserID = userId,
            PlanID = plan.PlanID,
            ListType = listType,
            CreatedAt = createdAt
        });

        var itemEntities = new List<GroceryListItem>();
        foreach (var line in aggregated)
        {
            itemEntities.Add(new GroceryListItem
            {
                ItemID = Guid.NewGuid(),
                GroceryListID = listId,
                FoodID = line.FoodId,
                Name = Truncate(line.Name, 160),
                QuantityGrams = decimal.Round(line.QuantityGrams, 2, MidpointRounding.AwayFromZero),
                IsChecked = false
            });
        }

        db.GroceryListItems.AddRange(itemEntities);
        await db.SaveChangesAsync(cancellationToken);

        var list = new GroceryList
        {
            GroceryListID = listId,
            UserID = userId,
            PlanID = plan.PlanID,
            ListType = listType,
            CreatedAt = createdAt
        };

        var response = await MapResponseAsync(
            db,
            userId,
            list,
            itemEntities,
            mealCountByFood: aggregated.ToDictionary(item => item.FoodId, item => item.MealCount),
            prices,
            selected.Count,
            mealsMissingIngredients,
            unselectedHomeSlots,
            cancellationToken);

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<GroceryListResponse>.Ok(response);
    }

    public async Task<MealPlanResult<GroceryListItemDto>> SetCheckedAsync(
        Guid userId,
        Guid itemId,
        bool isChecked,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var access = await EnsureUserAsync(db, userId, cancellationToken);
        if (access is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<GroceryListItemDto>.Fail(access.Value);
        }

        var owned = await (
            from item in db.GroceryListItems
            join list in db.GroceryLists on item.GroceryListID equals list.GroceryListID
            where item.ItemID == itemId && list.UserID == userId
            select new { Item = item, list.ListType })
            .FirstOrDefaultAsync(cancellationToken);

        if (owned is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<GroceryListItemDto>.Fail(
                MealPlanOutcome.NotFound,
                "That grocery item was not found.");
        }

        owned.Item.IsChecked = isChecked;
        await db.SaveChangesAsync(cancellationToken);

        var mealCount = 0;
        if (owned.Item.FoodID is Guid foodId)
        {
            mealCount = await MealCountForFoodAsync(db, userId, foodId, cancellationToken);
        }

        decimal? estimatedCost = null;
        string? currency = null;
        if (string.Equals(owned.ListType, "Optimized", StringComparison.Ordinal) && owned.Item.FoodID is Guid pricedFood)
        {
            var prices = await LatestPricesAsync(db, [pricedFood], cancellationToken);
            if (prices.TryGetValue(pricedFood, out var price))
            {
                estimatedCost = decimal.Round(owned.Item.QuantityGrams / 100m * price.PricePer100g, 2, MidpointRounding.AwayFromZero);
                currency = price.Currency;
            }
        }

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<GroceryListItemDto>.Ok(new GroceryListItemDto
        {
            ItemId = owned.Item.ItemID,
            FoodId = owned.Item.FoodID,
            Name = owned.Item.Name,
            QuantityGrams = owned.Item.QuantityGrams,
            IsChecked = owned.Item.IsChecked,
            MealCount = mealCount,
            EstimatedCost = estimatedCost,
            Currency = currency
        });
    }

    private async Task<GroceryListResponse> BuildListResponseAsync(
        ApplicationDbContext db,
        Guid userId,
        GroceryList list,
        CancellationToken cancellationToken)
    {
        var items = await db.GroceryListItems.AsNoTracking()
            .Where(item => item.GroceryListID == list.GroceryListID)
            .ToListAsync(cancellationToken);

        var mealCounts = new Dictionary<Guid, int>();
        foreach (var foodId in items.Where(item => item.FoodID is not null).Select(item => item.FoodID!.Value).Distinct())
        {
            mealCounts[foodId] = await MealCountForFoodAsync(db, userId, foodId, cancellationToken);
        }

        var optimized = string.Equals(list.ListType, "Optimized", StringComparison.Ordinal);
        var prices = optimized
            ? await LatestPricesAsync(db, items.Where(item => item.FoodID is not null).Select(item => item.FoodID!.Value).Distinct().ToList(), cancellationToken)
            : new Dictionary<Guid, (decimal PricePer100g, string Currency)>();

        var selectedCount = await (
            from slot in db.MealSlots.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on slot.PlanDayID equals day.PlanDayID
            where day.PlanID == list.PlanID && slot.PreparationMode == "Home" && slot.SelectedMealID != null
            select slot.SlotID).CountAsync(cancellationToken);

        var homeSlots = await (
            from slot in db.MealSlots.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on slot.PlanDayID equals day.PlanDayID
            where day.PlanID == list.PlanID && slot.PreparationMode == "Home"
            select slot.SlotID).CountAsync(cancellationToken);

        return await MapResponseAsync(
            db,
            userId,
            list,
            items,
            mealCounts,
            prices,
            selectedCount,
            mealsMissingIngredients: 0,
            unselectedHomeSlots: Math.Max(0, homeSlots - selectedCount),
            cancellationToken);
    }

    private async Task<GroceryListResponse> MapResponseAsync(
        ApplicationDbContext db,
        Guid userId,
        GroceryList list,
        IReadOnlyList<GroceryListItem> items,
        IReadOnlyDictionary<Guid, int> mealCountByFood,
        IReadOnlyDictionary<Guid, (decimal PricePer100g, string Currency)> prices,
        int selectedMealCount,
        int mealsMissingIngredients,
        int unselectedHomeSlots,
        CancellationToken cancellationToken)
    {
        var optimized = string.Equals(list.ListType, "Optimized", StringComparison.Ordinal);
        var dtos = new List<GroceryListItemDto>(items.Count);
        decimal? total = null;
        string? currency = null;

        IEnumerable<GroceryListItem> ordered = optimized
            ? items
                .OrderByDescending(item => item.FoodID is Guid id && mealCountByFood.TryGetValue(id, out var count) ? count : 0)
                .ThenByDescending(item => item.QuantityGrams)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            : items.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var item in ordered)
        {
            decimal? cost = null;
            string? itemCurrency = null;
            if (optimized && item.FoodID is Guid foodId && prices.TryGetValue(foodId, out var price))
            {
                cost = decimal.Round(item.QuantityGrams / 100m * price.PricePer100g, 2, MidpointRounding.AwayFromZero);
                itemCurrency = price.Currency;
                total = (total ?? 0m) + cost.Value;
                currency ??= price.Currency;
            }

            dtos.Add(new GroceryListItemDto
            {
                ItemId = item.ItemID,
                FoodId = item.FoodID,
                Name = item.Name,
                QuantityGrams = item.QuantityGrams,
                IsChecked = item.IsChecked,
                MealCount = item.FoodID is Guid id && mealCountByFood.TryGetValue(id, out var count) ? count : 0,
                EstimatedCost = cost,
                Currency = itemCurrency
            });
        }

        var notes = BuildNotes(optimized, selectedMealCount, mealsMissingIngredients, unselectedHomeSlots, prices.Count, dtos.Count);
        var access = await BuildAccessAsync(db, userId, cancellationToken);

        return new GroceryListResponse
        {
            GroceryListId = list.GroceryListID,
            PlanId = list.PlanID,
            ListType = list.ListType,
            CreatedAt = list.CreatedAt,
            Items = dtos,
            SelectedMealCount = selectedMealCount,
            MealsMissingIngredients = mealsMissingIngredients,
            UnselectedHomeSlots = unselectedHomeSlots,
            Notes = notes,
            EstimatedTotalCost = total is null ? null : decimal.Round(total.Value, 2, MidpointRounding.AwayFromZero),
            Currency = currency,
            Access = access
        };
    }

    private static IReadOnlyList<string> BuildNotes(
        bool optimized,
        int selectedMealCount,
        int mealsMissingIngredients,
        int unselectedHomeSlots,
        int pricedFoodCount,
        int itemCount)
    {
        var notes = new List<string>
        {
            $"Built from {selectedMealCount} confirmed home-cooking meal{(selectedMealCount == 1 ? "" : "s")}."
        };
        if (unselectedHomeSlots > 0)
        {
            notes.Add($"{unselectedHomeSlots} home-cooking meal{(unselectedHomeSlots == 1 ? "" : "s")} still need a confirmed choice and were not included.");
        }

        if (mealsMissingIngredients > 0)
        {
            notes.Add($"{mealsMissingIngredients} selected meal{(mealsMissingIngredients == 1 ? "" : "s")} had no ingredient rows in the catalog, so nothing was invented for them.");
        }

        if (itemCount == 0)
        {
            notes.Add("No grocery items could be generated from the available ingredient data.");
        }
        else
        {
            notes.Add("Repeated ingredients were combined into one line with total grams.");
        }

        if (optimized)
        {
            notes.Add("Optimized list: ingredients are ordered by how often they appear across your meals, then by amount.");
            if (pricedFoodCount > 0)
            {
                notes.Add("Estimated costs use recorded food prices when available; items without prices have no cost estimate.");
            }
            else
            {
                notes.Add("No food prices are recorded yet, so this optimized list does not invent a budget total.");
            }
        }
        else
        {
            notes.Add("Basic list: ingredients are listed alphabetically. Premium unlocks optimized ordering and price estimates when prices exist.");
        }

        return notes;
    }

    private async Task<GroceryAccessResponse> BuildAccessAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var today = await TodayAsync(db, userId, cancellationToken);
        var plan = await _planAccess.LoadAsync(db, userId, today, cancellationToken);
        var feature = plan.For(DomainRules.Features.GroceryList);
        var optimized = string.Equals(feature.AccessMode, DomainRules.AccessModes.Optimized, StringComparison.Ordinal);
        return new GroceryAccessResponse
        {
            PlanCode = plan.PlanCode,
            IsPremium = plan.IsPremium,
            AccessMode = feature.AccessMode,
            IsOptimized = optimized,
            ListType = optimized ? "Optimized" : "Basic"
        };
    }

    private static async Task<MealPlan?> CurrentPlanAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken) =>
        await db.MealPlans.AsNoTracking()
            .Where(plan => plan.UserID == userId && plan.Status == "Active")
            .OrderByDescending(plan => plan.StartDate)
            .ThenByDescending(plan => plan.PlanID)
            .FirstOrDefaultAsync(cancellationToken);

    private static async Task<Dictionary<Guid, (decimal PricePer100g, string Currency)>> LatestPricesAsync(
        ApplicationDbContext db,
        IReadOnlyList<Guid> foodIds,
        CancellationToken cancellationToken)
    {
        if (foodIds.Count == 0)
        {
            return new Dictionary<Guid, (decimal, string)>();
        }

        var rows = await db.FoodPrices.AsNoTracking()
            .Where(price => foodIds.Contains(price.FoodID))
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(price => price.FoodID)
            .ToDictionary(
                group => group.Key,
                group =>
                {
                    var latest = group.OrderByDescending(price => price.EffectiveOn).First();
                    return (latest.PricePer100g, latest.Currency);
                });
    }

    private static async Task<int> MealCountForFoodAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid foodId,
        CancellationToken cancellationToken)
    {
        var plan = await CurrentPlanAsync(db, userId, cancellationToken);
        if (plan is null)
        {
            return 0;
        }

        var selectedMealIds = await (
            from slot in db.MealSlots.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on slot.PlanDayID equals day.PlanDayID
            where day.PlanID == plan.PlanID && slot.SelectedMealID != null && slot.PreparationMode == "Home"
            select slot.SelectedMealID!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (selectedMealIds.Count == 0)
        {
            return 0;
        }

        return await db.MealIngredients.AsNoTracking()
            .Where(ingredient => ingredient.FoodID == foodId && selectedMealIds.Contains(ingredient.MealID))
            .Select(ingredient => ingredient.MealID)
            .Distinct()
            .CountAsync(cancellationToken);
    }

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
                // Fall through to UTC.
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

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];
}
