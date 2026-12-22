using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-026 / FR-033 grocery lists from confirmed meal selections.
public partial class GroceryListServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-15T10:00:00Z");
    private static readonly DateOnly BeirutToday = new(2026, 11, 15);

    [Fact]
    public async Task Generate_aggregates_ingredients_from_multiple_confirmed_meals()
    {
        var database = await TestDb.CreateAsync();
        var meals = database.CreateMealPlanService(Now);
        Assert.Equal(MealPlanOutcome.Success, (await meals.GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(database, count: 2);

        var grocery = database.CreateGroceryService(Now);
        var result = await grocery.GenerateAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal("Basic", result.Value!.ListType);
        Assert.True(result.Value.Items.Count > 0);
        Assert.Equal(2, result.Value.SelectedMealCount);
        Assert.Equal(result.Value.Items.Count, result.Value.Items.Select(item => item.FoodId).Distinct().Count());
        Assert.All(result.Value.Items, item => Assert.True(item.QuantityGrams > 0));
        Assert.Contains(result.Value.Notes, note => note.Contains("combined", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Repeated_ingredients_are_summed_into_one_line()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

        Guid sharedFoodId;
        decimal expected;
        await using (var db = database.CreateContext())
        {
            var slots = await (
                from slot in db.MealSlots
                join day in db.PlanDays on slot.PlanDayID equals day.PlanDayID
                join plan in db.MealPlans on day.PlanID equals plan.PlanID
                where plan.UserID == database.UserId && slot.PreparationMode == "Home"
                orderby day.PlanDate, slot.SlotType
                select slot).Take(2).ToListAsync();

            var mealA = await db.MealOptions.Where(option => option.SlotID == slots[0].SlotID).Select(option => option.MealID).FirstAsync();
            var mealB = await db.MealOptions.Where(option => option.SlotID == slots[1].SlotID).Select(option => option.MealID).FirstAsync();
            slots[0].SelectedMealID = mealA;
            slots[1].SelectedMealID = mealB;
            await db.SaveChangesAsync();

            var overlap = await (
                from left in db.MealIngredients
                join right in db.MealIngredients on left.FoodID equals right.FoodID
                where left.MealID == mealA && right.MealID == mealB
                select new { left.FoodID, LeftGrams = left.QuantityGrams, RightGrams = right.QuantityGrams })
                .FirstOrDefaultAsync();

            // If the two chosen meals share no food, force the same meal on both slots.
            if (overlap is null)
            {
                slots[1].SelectedMealID = mealA;
                await db.SaveChangesAsync();
                var ingredients = await db.MealIngredients.Where(item => item.MealID == mealA).ToListAsync();
                Assert.NotEmpty(ingredients);
                sharedFoodId = ingredients[0].FoodID;
                expected = ingredients[0].QuantityGrams * 2;
            }
            else
            {
                sharedFoodId = overlap.FoodID;
                expected = overlap.LeftGrams + overlap.RightGrams;
            }
        }

        var result = await database.CreateGroceryService(Now).GenerateAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var line = Assert.Single(result.Value!.Items, item => item.FoodId == sharedFoodId);
        Assert.Equal(expected, line.QuantityGrams);
        Assert.True(line.MealCount >= 1);
    }

    [Fact]
    public async Task Generate_uses_only_confirmed_selections_not_unselected_options()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(database, count: 1);

        var result = await database.CreateGroceryService(Now).GenerateAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal(1, result.Value!.SelectedMealCount);
        Assert.True(result.Value.UnselectedHomeSlots > 0);
    }

    [Fact]
    public async Task Generate_without_selections_fails_without_writing_a_list()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

        var result = await database.CreateGroceryService(Now).GenerateAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, result.Outcome);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.GroceryLists.CountAsync());
        Assert.Equal(0, await db.GroceryListItems.CountAsync());
    }

    [Fact]
    public async Task Free_user_gets_basic_list_premium_gets_optimized()
    {
        var free = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await free.CreateMealPlanService(Now).GenerateAsync(free.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(free, count: 2);
        var freeList = await free.CreateGroceryService(Now).GenerateAsync(free.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, freeList.Outcome);
        Assert.Equal("Basic", freeList.Value!.ListType);
        Assert.False(freeList.Value.Access.IsOptimized);
        Assert.Equal("Basic", freeList.Value.Access.AccessMode);

        var premium = await TestDb.CreateAsync();
        await premium.AddSubscriptionAsync("Premium");
        Assert.Equal(
            MealPlanOutcome.Success,
            (await premium.CreateMealPlanService(Now).GenerateAsync(premium.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(premium, count: 2);
        var premiumList = await premium.CreateGroceryService(Now).GenerateAsync(premium.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, premiumList.Outcome);
        Assert.Equal("Optimized", premiumList.Value!.ListType);
        Assert.True(premiumList.Value.Access.IsOptimized);
        Assert.Equal("Optimized", premiumList.Value.Access.AccessMode);
        Assert.Contains(premiumList.Value.Notes, note => note.Contains("Optimized", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Expired_and_cancelled_subscriptions_revert_to_basic()
    {
        var expired = await TestDb.CreateAsync();
        await expired.AddSubscriptionAsync("Premium");
        await expired.SetSubscriptionStatusAsync("Expired", BeirutToday.AddDays(-1));
        Assert.Equal(
            MealPlanOutcome.Success,
            (await expired.CreateMealPlanService(Now).GenerateAsync(expired.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(expired, count: 1);
        var expiredList = await expired.CreateGroceryService(Now).GenerateAsync(expired.UserId, CancellationToken.None);
        Assert.Equal("Basic", expiredList.Value!.ListType);

        var cancelled = await TestDb.CreateAsync();
        await cancelled.AddSubscriptionAsync("Premium");
        await cancelled.SetSubscriptionStatusAsync("Cancelled");
        Assert.Equal(
            MealPlanOutcome.Success,
            (await cancelled.CreateMealPlanService(Now).GenerateAsync(cancelled.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(cancelled, count: 1);
        var cancelledList = await cancelled.CreateGroceryService(Now).GenerateAsync(cancelled.UserId, CancellationToken.None);
        Assert.Equal("Basic", cancelledList.Value!.ListType);
    }

    [Fact]
    public async Task Cross_user_cannot_read_or_check_another_users_list()
    {
        var owner = await TestDb.CreateAsync();
        var stranger = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await owner.CreateMealPlanService(Now).GenerateAsync(owner.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(owner, count: 1);
        var generated = await owner.CreateGroceryService(Now).GenerateAsync(owner.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, generated.Outcome);
        var itemId = generated.Value!.Items[0].ItemId;

        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await stranger.CreateGroceryService(Now).GetCurrentAsync(stranger.UserId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await stranger.CreateGroceryService(Now).SetCheckedAsync(stranger.UserId, itemId, true, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Premium_of_one_user_does_not_unlock_another()
    {
        var premium = await TestDb.CreateAsync();
        await premium.AddSubscriptionAsync("Premium");
        var free = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await free.CreateMealPlanService(Now).GenerateAsync(free.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(free, count: 1);

        var access = await free.CreateGroceryService(Now).GetAccessAsync(free.UserId, CancellationToken.None);
        Assert.Equal("Basic", access.Value!.AccessMode);
        Assert.False(access.Value.IsPremium);

        var list = await free.CreateGroceryService(Now).GenerateAsync(free.UserId, CancellationToken.None);
        Assert.Equal("Basic", list.Value!.ListType);
        Assert.True(premium.UserId != free.UserId);
    }

    [Fact]
    public async Task Regenerate_replaces_previous_list_without_duplicates()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(database, count: 2);
        var grocery = database.CreateGroceryService(Now);
        Assert.Equal(MealPlanOutcome.Success, (await grocery.GenerateAsync(database.UserId, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.Success, (await grocery.GenerateAsync(database.UserId, CancellationToken.None)).Outcome);

        await using var db = database.CreateContext();
        Assert.Equal(1, await db.GroceryLists.CountAsync(item => item.UserID == database.UserId));
        var listId = await db.GroceryLists.Where(item => item.UserID == database.UserId).Select(item => item.GroceryListID).SingleAsync();
        Assert.Equal(
            await db.GroceryListItems.CountAsync(item => item.GroceryListID == listId),
            await db.GroceryListItems.CountAsync());
    }

    [Fact]
    public async Task GetCurrent_returns_generated_list_and_checked_toggle_persists()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(database, count: 1);
        var grocery = database.CreateGroceryService(Now);
        var generated = await grocery.GenerateAsync(database.UserId, CancellationToken.None);
        var itemId = generated.Value!.Items[0].ItemId;

        var current = await grocery.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, current.Outcome);
        Assert.Equal(generated.Value.GroceryListId, current.Value!.GroceryListId);

        var toggled = await grocery.SetCheckedAsync(database.UserId, itemId, true, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, toggled.Outcome);
        Assert.True(toggled.Value!.IsChecked);

        var again = await grocery.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.Contains(again.Value!.Items, item => item.ItemId == itemId && item.IsChecked);
    }

    [Fact]
    public async Task Optimized_attaches_price_estimates_only_when_FoodPrices_exist()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(database, count: 1);

        Guid foodId;
        await using (var db = database.CreateContext())
        {
            var mealId = await (
                from slot in db.MealSlots
                join day in db.PlanDays on slot.PlanDayID equals day.PlanDayID
                join plan in db.MealPlans on day.PlanID equals plan.PlanID
                where plan.UserID == database.UserId && slot.SelectedMealID != null
                select slot.SelectedMealID!.Value).FirstAsync();
            foodId = await db.MealIngredients.Where(item => item.MealID == mealId).Select(item => item.FoodID).FirstAsync();
            db.FoodPrices.Add(new FoodPrice
            {
                FoodPriceID = Guid.NewGuid(),
                FoodID = foodId,
                PricePer100g = 2.50m,
                Currency = "USD",
                Source = "Recorded",
                EffectiveOn = BeirutToday
            });
            await db.SaveChangesAsync();
        }

        var result = await database.CreateGroceryService(Now).GenerateAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var priced = Assert.Single(result.Value!.Items, item => item.FoodId == foodId);
        Assert.NotNull(priced.EstimatedCost);
        Assert.Equal("USD", priced.Currency);
        Assert.NotNull(result.Value.EstimatedTotalCost);
        Assert.Contains(result.Value.Notes, note => note.Contains("price", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Aggregator_orders_basic_alphabetically_and_optimized_by_usage()
    {
        var rows = new[]
        {
            new GroceryListAggregator.IngredientRow(Guid.Parse("11111111-1111-1111-1111-111111111111"), Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), "Zucchini", 100m),
            new GroceryListAggregator.IngredientRow(Guid.Parse("22222222-2222-2222-2222-222222222222"), Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"), "Apple", 50m),
            new GroceryListAggregator.IngredientRow(Guid.Parse("33333333-3333-3333-3333-333333333333"), Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), "Zucchini", 25m),
        };

        var basic = GroceryListAggregator.Aggregate(rows, optimized: false);
        Assert.Equal(["Apple", "Zucchini"], basic.Select(item => item.Name).ToArray());
        Assert.Equal(125m, basic.Single(item => item.Name == "Zucchini").QuantityGrams);
        Assert.Equal(2, basic.Single(item => item.Name == "Zucchini").MealCount);

        var optimized = GroceryListAggregator.Aggregate(rows, optimized: true);
        Assert.Equal("Zucchini", optimized[0].Name);
        Assert.Equal("Apple", optimized[1].Name);
    }

    // FR-033: quantities per planned serving, freshness, kept check marks, and source recipes.

    [Fact]
    public async Task Same_meal_on_three_slots_counts_its_ingredients_three_times()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        var mealId = await SelectSameMealOnHomeSlotsAsync(database, count: 3);

        var result = await database.CreateGroceryService(Now).GenerateAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal(3, result.Value!.SelectedMealCount);

        await using var db = database.CreateContext();
        var ingredients = await db.MealIngredients.Where(item => item.MealID == mealId && item.QuantityGrams > 0).ToListAsync();
        Assert.NotEmpty(ingredients);
        var mealName = await db.Meals.Where(item => item.MealID == mealId).Select(item => item.Name).SingleAsync();
        foreach (var ingredient in ingredients)
        {
            var line = Assert.Single(result.Value.Items, item => item.FoodId == ingredient.FoodID);
            Assert.Equal(ingredient.QuantityGrams * 3, line.QuantityGrams);
            Assert.Equal(1, line.MealCount);
            Assert.Equal(3, line.Servings);
            var usedIn = Assert.Single(line.UsedIn);
            Assert.Equal(mealId, usedIn.MealId);
            Assert.Equal(mealName, usedIn.MealName);
            Assert.Equal(3, usedIn.Servings);
        }
    }

    [Fact]
    public async Task Fresh_list_is_current_and_changed_choices_mark_it_outdated_without_writing()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(database, count: 1);
        var grocery = database.CreateGroceryService(Now);
        var generated = await grocery.GenerateAsync(database.UserId, CancellationToken.None);
        Assert.False(generated.Value!.IsOutdated);

        var current = await grocery.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.False(current.Value!.IsOutdated);
        Assert.Equal(0, current.Value.AddedItemCount + current.Value.RemovedItemCount + current.Value.ChangedItemCount);

        // Confirm two more home meals after the list was made.
        await SelectHomeMealsAsync(database, count: 3);

        Dictionary<Guid, decimal> before;
        await using (var db = database.CreateContext())
        {
            before = await db.GroceryListItems.Where(item => item.FoodID != null)
                .ToDictionaryAsync(item => item.ItemID, item => item.QuantityGrams);
        }

        var outdated = await grocery.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.True(outdated.Value!.IsOutdated);
        Assert.True(outdated.Value.AddedItemCount + outdated.Value.ChangedItemCount > 0);
        Assert.Contains(outdated.Value.Notes, note => note.Contains("Regenerate", StringComparison.Ordinal));
        Assert.Equal(generated.Value.GroceryListId, outdated.Value.GroceryListId);

        await using (var db = database.CreateContext())
        {
            var after = await db.GroceryListItems.Where(item => item.FoodID != null)
                .ToDictionaryAsync(item => item.ItemID, item => item.QuantityGrams);
            Assert.Equal(before, after);
            Assert.Equal(1, await db.GroceryLists.CountAsync(item => item.UserID == database.UserId));
        }

        var regenerated = await grocery.GenerateAsync(database.UserId, CancellationToken.None);
        Assert.False(regenerated.Value!.IsOutdated);
        Assert.False((await grocery.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!.IsOutdated);
    }

    [Fact]
    public async Task Clearing_every_choice_marks_the_list_outdated()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(database, count: 1);
        var grocery = database.CreateGroceryService(Now);
        var generated = await grocery.GenerateAsync(database.UserId, CancellationToken.None);

        await using (var db = database.CreateContext())
        {
            foreach (var slot in await db.MealSlots.Where(item => item.SelectedMealID != null).ToListAsync())
            {
                slot.SelectedMealID = null;
            }

            await db.SaveChangesAsync();
        }

        var current = await grocery.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.True(current.Value!.IsOutdated);
        Assert.Equal(generated.Value!.Items.Count, current.Value.RemovedItemCount);
        Assert.All(current.Value.Items, item => Assert.Empty(item.UsedIn));
    }

    [Fact]
    public async Task Regenerate_keeps_check_marks_unless_more_is_needed()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        await SelectSameMealOnHomeSlotsAsync(database, count: 1);
        var grocery = database.CreateGroceryService(Now);
        var first = await grocery.GenerateAsync(database.UserId, CancellationToken.None);
        foreach (var item in first.Value!.Items)
        {
            await grocery.SetCheckedAsync(database.UserId, item.ItemId, true, CancellationToken.None);
        }

        // Same choices: every bought item stays checked.
        var same = await grocery.GenerateAsync(database.UserId, CancellationToken.None);
        Assert.All(same.Value!.Items, item => Assert.True(item.IsChecked));

        // The same meal on a second slot doubles every amount, so each needs buying again.
        await SelectSameMealOnHomeSlotsAsync(database, count: 2);
        var doubled = await grocery.GenerateAsync(database.UserId, CancellationToken.None);
        Assert.All(doubled.Value!.Items, item => Assert.False(item.IsChecked));
    }

    [Fact]
    public async Task Checked_toggle_response_includes_source_recipes()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        var mealId = await SelectSameMealOnHomeSlotsAsync(database, count: 2);
        var grocery = database.CreateGroceryService(Now);
        var generated = await grocery.GenerateAsync(database.UserId, CancellationToken.None);

        var toggled = await grocery.SetCheckedAsync(database.UserId, generated.Value!.Items[0].ItemId, true, CancellationToken.None);
        Assert.Equal(2, toggled.Value!.Servings);
        Assert.Equal(mealId, Assert.Single(toggled.Value.UsedIn).MealId);
    }

    [Fact]
    public void Aggregator_tracks_servings_per_recipe_and_compare_detects_each_change()
    {
        var oats = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var milk = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var porridge = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var cookies = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var rows = new[]
        {
            new GroceryListAggregator.IngredientRow(porridge, oats, "Oats", 40m, "Porridge"),
            new GroceryListAggregator.IngredientRow(porridge, oats, "Oats", 40m, "Porridge"),
            new GroceryListAggregator.IngredientRow(cookies, oats, "Oats", 30m, "Oat cookies"),
            new GroceryListAggregator.IngredientRow(porridge, milk, "Milk", 200m, "Porridge"),
        };

        var lines = GroceryListAggregator.Aggregate(rows, optimized: false);
        var oatsLine = lines.Single(item => item.FoodId == oats);
        Assert.Equal(110m, oatsLine.QuantityGrams);
        Assert.Equal(2, oatsLine.MealCount);
        Assert.Equal(
            [("Porridge", 2), ("Oat cookies", 1)],
            oatsLine.UsedIn!.Select(meal => (meal.MealName, meal.Servings)).ToArray());

        Assert.False(GroceryListAggregator.Compare([(oats, 110m), (milk, 200m)], lines).IsOutdated);
        Assert.Equal(new GroceryListAggregator.Freshness(0, 0, 1), GroceryListAggregator.Compare([(oats, 80m), (milk, 200m)], lines));
        Assert.Equal(new GroceryListAggregator.Freshness(1, 0, 0), GroceryListAggregator.Compare([(oats, 110m)], lines));
        Assert.Equal(new GroceryListAggregator.Freshness(0, 1, 0), GroceryListAggregator.Compare([(oats, 110m), (milk, 200m), (Guid.NewGuid(), 5m)], lines));
        // Custom lines without a FoodID are not catalog-derived and never make a list outdated.
        Assert.False(GroceryListAggregator.Compare([(oats, 110m), (milk, 200m), (null, 50m)], lines).IsOutdated);
    }

    // Confirms the first home slot's top option on the first `count` home slots.
    private static async Task<Guid> SelectSameMealOnHomeSlotsAsync(TestDb database, int count)
    {
        await using var db = database.CreateContext();
        var slots = await (
            from slot in db.MealSlots
            join day in db.PlanDays on slot.PlanDayID equals day.PlanDayID
            join plan in db.MealPlans on day.PlanID equals plan.PlanID
            where plan.UserID == database.UserId && slot.PreparationMode == "Home"
            orderby day.PlanDate, slot.SlotType
            select slot).Take(count).ToListAsync();
        Assert.Equal(count, slots.Count);

        var mealId = await db.MealOptions
            .Where(option => option.SlotID == slots[0].SlotID)
            .OrderBy(option => option.OptionRank)
            .Select(option => option.MealID)
            .FirstAsync();
        foreach (var slot in slots)
        {
            slot.SelectedMealID = mealId;
        }

        await db.SaveChangesAsync();
        return mealId;
    }

    private static async Task SelectHomeMealsAsync(TestDb database, int count)
    {
        await using var db = database.CreateContext();
        var slots = await (
            from slot in db.MealSlots
            join day in db.PlanDays on slot.PlanDayID equals day.PlanDayID
            join plan in db.MealPlans on day.PlanID equals plan.PlanID
            where plan.UserID == database.UserId && slot.PreparationMode == "Home"
            orderby day.PlanDate, slot.SlotType
            select slot).Take(count).ToListAsync();

        foreach (var slot in slots)
        {
            slot.SelectedMealID = await db.MealOptions
                .Where(option => option.SlotID == slot.SlotID)
                .OrderBy(option => option.OptionRank)
                .Select(option => option.MealID)
                .FirstAsync();
        }

        await db.SaveChangesAsync();
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestDb : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<TestDb> CreateAsync()
        {
            var database = new TestDb();
            await using (var db = database.CreateContext())
            {
                await db.Database.EnsureCreatedAsync();
                db.Users.Add(new User
                {
                    UserID = database.UserId,
                    FullName = "Grocery Tester",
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
                await db.SaveChangesAsync();
            }

            var assessments = new NutritionAssessmentService(database, new FixedTimeProvider(Now), new NutritionCalculator());
            Assert.Equal(
                NutritionAssessmentOutcome.Success,
                (await assessments.CalculateAndPersistAsync(database.UserId, CancellationToken.None)).Outcome);
            return database;
        }

        public MealPlanService CreateMealPlanService(DateTimeOffset now)
        {
            var clock = new FixedTimeProvider(now);
            return new MealPlanService(this, new NutritionAssessmentService(this, clock, new NutritionCalculator()), clock, PassthroughPlanAccessLoader.Instance);
        }

        public GroceryListService CreateGroceryService(DateTimeOffset now) =>
            new(this, new FixedTimeProvider(now), PassthroughPlanAccessLoader.Instance);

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
