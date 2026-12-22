using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-010. The saved FR-002 daily budget ranks Home meal options from real FoodPrices only.
// Price rows below are in-memory test fixtures; no real database or catalog is seeded with prices.
public partial class MealPlanServiceTests
{
    private static readonly DateOnly BudgetStart = new(2026, 11, 14);

    // ---------- generator ----------

    [Fact]
    public void Budget_ranks_meals_within_the_slots_share_ahead_of_meals_above_it()
    {
        // Lunch target 1850 * 1.0; the over-budget meal is the best calorie fit, so without a budget it leads.
        var over = PlanMeal("Over", "Lunch", 1850m);
        var within = new[] { PlanMeal("A", "Lunch", 1700m), PlanMeal("B", "Lunch", 1650m), PlanMeal("C", "Lunch", 1600m) };
        var catalog = within.Append(over).Append(PlanMeal("Water", "Drink", 0m)).ToList();
        var costs = within.ToDictionary(meal => meal.MealId, _ => 8m);
        costs[over.MealId] = 25m;
        costs[catalog[^1].MealId] = 0.5m;

        var plain = MealPlanGenerator.Generate(OneMealProfile(), catalog, BudgetStart, 1, seed: 3);
        Assert.Contains(over.MealId, plain.Days![0].Slots[0].OptionMealIds);
        Assert.Empty(plain.BudgetAppliedSlotTypes);

        var ranked = MealPlanGenerator.Generate(OneMealProfile(), catalog, BudgetStart, 1, seed: 3, budget: new BudgetRanking(10m, costs));
        var lunch = ranked.Days![0].Slots.Single(slot => slot.SlotType == "Lunch");
        Assert.Equal(within.Select(meal => meal.MealId).Order(), lunch.OptionMealIds.Order());
        Assert.Equal(["Lunch"], ranked.BudgetAppliedSlotTypes);
    }

    [Fact]
    public void Budget_is_soft_when_every_meal_is_above_it_and_never_bypasses_restrictions()
    {
        var allergen = Guid.NewGuid();
        var cheapButAllergic = PlanMeal("Cheap peanut", "Lunch", 1850m, allergen);
        var expensive = new[] { PlanMeal("X", "Lunch", 1800m), PlanMeal("Y", "Lunch", 1750m), PlanMeal("Z", "Lunch", 1700m) };
        var catalog = expensive.Append(cheapButAllergic).Append(PlanMeal("Water", "Drink", 0m)).ToList();
        var costs = catalog.ToDictionary(meal => meal.MealId, _ => 50m);
        costs[cheapButAllergic.MealId] = 1m;

        var plan = MealPlanGenerator.Generate(
            OneMealProfile(allergens: new HashSet<Guid> { allergen }), catalog, BudgetStart, 1, seed: 1, budget: new BudgetRanking(10m, costs));

        Assert.True(plan.Succeeded);
        var lunch = plan.Days![0].Slots.Single(slot => slot.SlotType == "Lunch");
        Assert.DoesNotContain(cheapButAllergic.MealId, lunch.OptionMealIds);
        Assert.Equal(expensive.Select(meal => meal.MealId).Order(), lunch.OptionMealIds.Order());
        Assert.Equal(1850m, lunch.TargetCalories);
    }

    [Fact]
    public void Missing_prices_leave_that_slot_type_unranked_instead_of_treating_them_as_zero()
    {
        var over = PlanMeal("Over", "Lunch", 1850m);
        var unpriced = PlanMeal("Unpriced", "Lunch", 1840m);
        var within = new[] { PlanMeal("A", "Lunch", 1700m), PlanMeal("B", "Lunch", 1650m) };
        var catalog = within.Append(over).Append(unpriced).Append(PlanMeal("Water", "Drink", 0m)).ToList();
        var costs = within.ToDictionary(meal => meal.MealId, _ => 8m);
        costs[over.MealId] = 25m;

        var withGap = MealPlanGenerator.Generate(OneMealProfile(), catalog, BudgetStart, 1, seed: 3, budget: new BudgetRanking(10m, costs));
        var plain = MealPlanGenerator.Generate(OneMealProfile(), catalog, BudgetStart, 1, seed: 3);

        Assert.Empty(withGap.BudgetAppliedSlotTypes);
        Assert.Equal(plain.Days![0].Slots[0].OptionMealIds, withGap.Days![0].Slots[0].OptionMealIds);
    }

    [Fact]
    public void No_budget_or_a_zero_budget_changes_nothing_and_drinks_are_never_budget_ranked()
    {
        var catalog = new[] { PlanMeal("A", "Lunch", 1700m), PlanMeal("B", "Lunch", 1850m), PlanMeal("C", "Lunch", 1600m), PlanMeal("D", "Lunch", 1500m), PlanMeal("Water", "Drink", 0m) };
        var costs = catalog.ToDictionary(meal => meal.MealId, _ => 99m);
        var plain = MealPlanGenerator.Generate(OneMealProfile(), catalog, BudgetStart, 3, seed: 9);
        var zero = MealPlanGenerator.Generate(OneMealProfile(), catalog, BudgetStart, 3, seed: 9, budget: new BudgetRanking(0m, costs));

        Assert.Empty(zero.BudgetAppliedSlotTypes);
        Assert.Equal(
            plain.Days!.SelectMany(day => day.Slots).SelectMany(slot => slot.OptionMealIds),
            zero.Days!.SelectMany(day => day.Slots).SelectMany(slot => slot.OptionMealIds));

        var applied = MealPlanGenerator.Generate(OneMealProfile(), catalog, BudgetStart, 1, seed: 9, budget: new BudgetRanking(10m, costs));
        Assert.DoesNotContain("Drink", applied.BudgetAppliedSlotTypes);

        Assert.Equal(0m, MealPlanGenerator.BudgetPenalty(3m, 3m));
        Assert.Equal(0.75m, MealPlanGenerator.BudgetPenalty(4.5m, 3m));
        Assert.Equal(1.0m, MealPlanGenerator.BudgetPenalty(100m, 3m));
        Assert.Equal(0m, MealPlanGenerator.BudgetPenalty(100m, 0m));
    }

    // ---------- FR-021 swaps ----------

    [Fact]
    public void Swap_suggestions_rank_by_the_budget_only_when_every_candidate_is_priced()
    {
        var over = PlanMeal("Over", "Lunch", 1850m);
        var within = new[] { PlanMeal("A", "Lunch", 1700m), PlanMeal("B", "Lunch", 1650m), PlanMeal("C", "Lunch", 1600m) };
        var current = PlanMeal("Current", "Lunch", 1800m);
        var allergen = Guid.NewGuid();
        var cheapAllergic = PlanMeal("Cheap peanut", "Lunch", 1845m, allergen);
        var catalog = within.Append(over).Append(current).Append(cheapAllergic).ToList();
        var costs = catalog.ToDictionary(meal => meal.MealId, _ => 8m);
        costs[over.MealId] = 25m;
        costs[cheapAllergic.MealId] = 0.1m;
        var profile = OneMealProfile(allergens: new HashSet<Guid> { allergen });
        var exclude = new HashSet<Guid> { current.MealId };

        var plain = MealPlanGenerator.SuggestReplacements(profile, catalog, "Lunch", exclude, seed: 4);
        Assert.Contains(over.MealId, plain);

        var ranked = MealPlanGenerator.SuggestReplacements(profile, catalog, "Lunch", exclude, seed: 4, budget: new BudgetRanking(10m, costs));
        Assert.Equal(within.Select(meal => meal.MealId).Order(), ranked.Order());
        Assert.DoesNotContain(cheapAllergic.MealId, ranked);
        Assert.DoesNotContain(current.MealId, ranked);

        // One candidate without a real price: ranking falls back to the unbudgeted order, never treating it as free.
        costs.Remove(within[0].MealId);
        Assert.Equal(plain, MealPlanGenerator.SuggestReplacements(profile, catalog, "Lunch", exclude, seed: 4, budget: new BudgetRanking(10m, costs)));
        Assert.Equal(plain, MealPlanGenerator.SuggestReplacements(profile, catalog, "Lunch", exclude, seed: 4, budget: null));
    }

    // ---------- service: real prices only ----------

    [Fact]
    public async Task Budget_costs_use_the_saved_budget_currency_and_latest_effective_price_only()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await using var db = database.CreateContext();
        var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
        profile.DailyBudget = 12m;
        profile.BudgetCurrency = "USD";
        await db.SaveChangesAsync();

        var catalog = await MealPlanService.LoadOfferableCatalogAsync(db, CancellationToken.None);
        var ingredients = await db.MealIngredients.AsNoTracking().ToListAsync();
        var meal = catalog.First(item => ingredients.Count(row => row.MealID == item.MealId) >= 2);
        var rows = ingredients.Where(row => row.MealID == meal.MealId).ToList();

        // Every food: an old and a newer USD price, a future USD price and a EUR price that must be ignored.
        foreach (var foodId in ingredients.Select(row => row.FoodID).Distinct())
        {
            db.FoodPrices.AddRange(
                Price(foodId, 9m, "USD", BudgetStart.AddDays(-30)),
                Price(foodId, 1m, "USD", BudgetStart.AddDays(-1)),
                Price(foodId, 500m, "USD", BudgetStart.AddDays(5)),
                Price(foodId, 0.01m, "EUR", BudgetStart));
        }

        await db.SaveChangesAsync();
        var ranking = await MealPlanService.LoadBudgetRankingAsync(db, profile, catalog, BudgetStart, CancellationToken.None);

        Assert.NotNull(ranking);
        Assert.Equal(12m, ranking!.DailyBudget);
        Assert.Equal(Math.Round(rows.Sum(row => row.QuantityGrams / 100m * 1m), 2), ranking.MealCosts[meal.MealId]);

        // One ingredient without a USD price: that meal's cost becomes unknown, not cheaper.
        var missingFood = rows[0].FoodID;
        db.FoodPrices.RemoveRange(db.FoodPrices.Where(price => price.FoodID == missingFood && price.Currency == "USD"));
        await db.SaveChangesAsync();
        var gap = await MealPlanService.LoadBudgetRankingAsync(db, profile, catalog, BudgetStart, CancellationToken.None);
        Assert.False(gap!.MealCosts.ContainsKey(meal.MealId));
        Assert.All(
            ingredients.Where(row => row.FoodID == missingFood).Select(row => row.MealID),
            mealId => Assert.False(gap.MealCosts.ContainsKey(mealId)));

        // No saved budget: no ranking at all.
        profile.DailyBudget = null;
        profile.BudgetCurrency = null;
        Assert.Null(await MealPlanService.LoadBudgetRankingAsync(db, profile, catalog, BudgetStart, CancellationToken.None));
    }

    [Fact]
    public async Task Home_plan_generation_ranks_with_the_saved_budget_and_keeps_the_allergy_rule()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true, allergen: "Eggs");
        Guid expensiveFood;
        HashSet<Guid> expensiveDinners;
        await using (var db = database.CreateContext())
        {
            var eggs = await db.Allergens.SingleAsync(item => item.Name == "Eggs");
            var eggMeals = (await (
                from ingredient in db.MealIngredients
                join link in db.FoodAllergens on ingredient.FoodID equals link.FoodID
                where link.AllergenID == eggs.AllergenID
                select ingredient.MealID).Distinct().ToListAsync()).ToHashSet();
            var catalog = await MealPlanService.LoadOfferableCatalogAsync(db, CancellationToken.None);
            var dinners = catalog.Where(meal => meal.MealType == "Dinner" && !eggMeals.Contains(meal.MealId)).Select(meal => meal.MealId).ToHashSet();
            var ingredients = await db.MealIngredients.AsNoTracking().ToListAsync();

            // The food in the most allowed dinners that still leaves at least 9 allowed dinners without it
            // (3 days x 3 options, so the cheap meals never need repeating).
            expensiveFood = ingredients.Where(row => dinners.Contains(row.MealID))
                .GroupBy(row => row.FoodID)
                .Select(group => (Food: group.Key, Meals: group.Select(row => row.MealID).ToHashSet()))
                .Where(item => dinners.Count - item.Meals.Count >= 9)
                .OrderByDescending(item => item.Meals.Count)
                .ThenBy(item => item.Food)
                .First().Food;
            expensiveDinners = ingredients.Where(row => row.FoodID == expensiveFood && dinners.Contains(row.MealID)).Select(row => row.MealID).ToHashSet();
            Assert.NotEmpty(expensiveDinners);

            foreach (var foodId in ingredients.Select(row => row.FoodID).Distinct())
            {
                db.FoodPrices.Add(Price(foodId, foodId == expensiveFood ? 200m : 0.05m, "USD", BudgetStart.AddDays(-1)));
            }

            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.DailyBudget = 10m;
            profile.BudgetCurrency = "USD";
            await db.SaveChangesAsync();
        }

        var result = await database.CreateService().GenerateAsync(database.UserId, 3, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var dinnerOptions = result.Value!.Days.SelectMany(day => day.Slots).Where(slot => slot.SlotType == "Dinner").ToList();
        Assert.All(dinnerOptions, slot => Assert.Equal(3, slot.Options.Count));
        Assert.DoesNotContain(dinnerOptions.SelectMany(slot => slot.Options), option => expensiveDinners.Contains(option.MealId));

        await using var verify = database.CreateContext();
        var eggsId = (await verify.Allergens.SingleAsync(item => item.Name == "Eggs")).AllergenID;
        var eggMealIds = await (
            from ingredient in verify.MealIngredients
            join link in verify.FoodAllergens on ingredient.FoodID equals link.FoodID
            where link.AllergenID == eggsId
            select ingredient.MealID).Distinct().ToListAsync();
        Assert.DoesNotContain(await verify.MealOptions.Select(option => option.MealID).ToListAsync(), eggMealIds.Contains);
    }

    [Fact]
    public async Task Home_plan_generation_without_prices_still_succeeds_unranked()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.DailyBudget = 10m;
            profile.BudgetCurrency = "USD";
            await db.SaveChangesAsync();
            Assert.Equal(0, await db.FoodPrices.CountAsync());
            var catalog = await MealPlanService.LoadOfferableCatalogAsync(db, CancellationToken.None);
            var ranking = await MealPlanService.LoadBudgetRankingAsync(db, profile, catalog, BudgetStart, CancellationToken.None);
            Assert.Empty(ranking!.MealCosts);
        }

        var result = await database.CreateService().GenerateAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.All(result.Value!.Days.SelectMany(day => day.Slots), slot => Assert.Equal(3, slot.Options.Count));
    }

    [Fact]
    public async Task Premium_multiple_swaps_on_one_day_use_the_saved_budget()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await database.AddSubscriptionAsync("Premium");
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var dinnerSlot = plan.Days[0].Slots.Single(slot => slot.SlotType == "Dinner").SlotId;

        HashSet<Guid> expensiveDinners;
        await using (var db = database.CreateContext())
        {
            var catalog = await MealPlanService.LoadOfferableCatalogAsync(db, CancellationToken.None);
            var dinners = catalog.Where(meal => meal.MealType == "Dinner").Select(meal => meal.MealId).ToHashSet();
            var ingredients = await db.MealIngredients.AsNoTracking().ToListAsync();
            var expensiveFood = ingredients.Where(row => dinners.Contains(row.MealID))
                .GroupBy(row => row.FoodID)
                .Select(group => (Food: group.Key, Meals: group.Select(row => row.MealID).ToHashSet()))
                .Where(item => dinners.Count - item.Meals.Count >= 12)
                .OrderByDescending(item => item.Meals.Count)
                .ThenBy(item => item.Food)
                .First().Food;
            expensiveDinners = ingredients.Where(row => row.FoodID == expensiveFood && dinners.Contains(row.MealID)).Select(row => row.MealID).ToHashSet();
            foreach (var foodId in ingredients.Select(row => row.FoodID).Distinct())
            {
                db.FoodPrices.Add(Price(foodId, foodId == expensiveFood ? 200m : 0.05m, "USD", BudgetStart.AddDays(-1)));
            }

            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.DailyBudget = 10m;
            profile.BudgetCurrency = "USD";
            await db.SaveChangesAsync();
        }

        var first = await service.ReplaceOptionsAsync(database.UserId, dinnerSlot, CancellationToken.None);
        var second = await service.ReplaceOptionsAsync(database.UserId, dinnerSlot, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, first.Outcome);
        Assert.Equal(MealPlanOutcome.Success, second.Outcome);
        Assert.Equal(2, second.Value!.SwapStatus.SwapsToday);
        Assert.DoesNotContain(first.Value!.Slot.Options, option => expensiveDinners.Contains(option.MealId));
        Assert.DoesNotContain(second.Value.Slot.Options, option => expensiveDinners.Contains(option.MealId));
    }

    private static PlannerMeal PlanMeal(string name, string type, decimal calories, Guid? allergen = null) =>
        new(Guid.NewGuid(), name, type, calories, 200m,
            allergen is { } id ? new HashSet<Guid> { id } : new HashSet<Guid>(),
            new HashSet<Guid>(), new HashSet<Guid>(), [name]);

    private static PlannerProfile OneMealProfile(IReadOnlySet<Guid>? allergens = null) =>
        new(1850m, 100m, 2000, 1, allergens ?? new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), [], new HashSet<Guid>());

    private static FoodPrice Price(Guid foodId, decimal per100g, string currency, DateOnly effectiveOn) => new()
    {
        FoodPriceID = Guid.NewGuid(),
        FoodID = foodId,
        PricePer100g = per100g,
        Currency = currency,
        Source = DomainRules.PriceSources.Recorded,
        EffectiveOn = effectiveOn
    };
}
