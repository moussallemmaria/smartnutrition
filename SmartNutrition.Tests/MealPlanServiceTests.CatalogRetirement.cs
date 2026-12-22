using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 9D: retired meals, and meals with retired ingredients, are never suggested again; history stays.</summary>
public partial class MealPlanServiceTests
{
    private static async Task<(Guid RetiredMeal, Guid RetiredFood, HashSet<Guid> MealsWithRetiredFood)> RetireSomeCatalogAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        var meal = await db.Meals.OrderBy(m => m.Name).FirstAsync(m => m.MealType == "Breakfast");
        meal.CatalogStatus = DomainRules.CatalogStatuses.Retired;
        var food = await db.Foods.SingleAsync(f => f.Name == "Rolled oats");
        food.CatalogStatus = DomainRules.CatalogStatuses.Retired;
        await db.SaveChangesAsync();
        var withFood = await db.MealIngredients.Where(i => i.FoodID == food.FoodID).Select(i => i.MealID).ToListAsync();
        Assert.NotEmpty(withFood);
        return (meal.MealID, food.FoodID, withFood.ToHashSet());
    }

    [Fact]
    public async Task Fr077_offerable_catalog_excludes_retired_meals_and_meals_with_retired_ingredients()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: false);
        var (retiredMeal, _, withFood) = await RetireSomeCatalogAsync(database);
        await using var db = database.CreateContext();

        var all = await MealPlanService.LoadCatalogAsync(db, CancellationToken.None);
        var offerable = await MealPlanService.LoadOfferableCatalogAsync(db, CancellationToken.None);

        Assert.Contains(all, m => m.MealId == retiredMeal);
        Assert.DoesNotContain(offerable, m => m.MealId == retiredMeal || withFood.Contains(m.MealId));
        Assert.Equal(all.Count - withFood.Append(retiredMeal).Distinct().Count(), offerable.Count);
        // Allergens and ingredients of offerable meals are computed exactly as before.
        foreach (var meal in offerable)
        {
            var same = all.Single(m => m.MealId == meal.MealId);
            Assert.Equal(same.AllergenIds.Order(), meal.AllergenIds.Order());
            Assert.Equal(same.IngredientNames, meal.IngredientNames);
        }
    }

    [Fact]
    public async Task Fr077_generation_and_new_options_never_use_retired_meals_or_ingredients()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var (retiredMeal, _, withFood) = await RetireSomeCatalogAsync(database);

        var result = await database.CreateService().GenerateAsync(database.UserId, 7, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        await using var db = database.CreateContext();
        var offered = await db.MealOptions.Select(o => o.MealID).Distinct().ToListAsync();
        Assert.NotEmpty(offered);
        Assert.DoesNotContain(retiredMeal, offered);
        Assert.DoesNotContain(offered, withFood.Contains);
    }

    [Fact]
    public async Task Fr077_existing_plans_keep_retired_meals_and_a_retired_option_cannot_be_newly_selected()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        Assert.Equal(MealPlanOutcome.Success, (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);

        Guid slotId, selected, other;
        string before;
        await using (var db = database.CreateContext())
        {
            var slot = await db.MealSlots.Where(s => s.SlotType == "Lunch").OrderBy(s => s.SlotID).FirstAsync();
            var options = await db.MealOptions.Where(o => o.SlotID == slot.SlotID).OrderBy(o => o.OptionRank).Select(o => o.MealID).ToListAsync();
            (slotId, selected, other) = (slot.SlotID, options[0], options[1]);
        }

        Assert.Equal(MealPlanOutcome.Success, (await service.SelectAsync(database.UserId, slotId, selected, CancellationToken.None)).Outcome);
        await using (var db = database.CreateContext())
        {
            before = await HistorySnapshotAsync(db);
            foreach (var meal in await db.Meals.Where(m => m.MealID == selected || m.MealID == other).ToListAsync())
            {
                meal.CatalogStatus = DomainRules.CatalogStatuses.Retired;
            }

            foreach (var food in await db.Foods.Where(f => db.MealIngredients.Any(i => i.MealID == selected && i.FoodID == f.FoodID)).ToListAsync())
            {
                food.CatalogStatus = DomainRules.CatalogStatuses.Retired;
            }

            await db.SaveChangesAsync();
        }

        // The plan still loads and shows the retired meals it already had.
        var current = await service.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, current.Outcome);
        var shown = current.Value!.Days.SelectMany(d => d.Slots).Single(s => s.SlotId == slotId);
        Assert.Contains(shown.Options, o => o.MealId == other);

        var refused = await service.SelectAsync(database.UserId, slotId, other, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, refused.Outcome);
        Assert.Equal(MealPlanOutcome.Success, (await service.SelectAsync(database.UserId, slotId, selected, CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            Assert.Equal(before, await HistorySnapshotAsync(db));
        }
    }

    private static async Task<string> HistorySnapshotAsync(ApplicationDbContext db) => System.Text.Json.JsonSerializer.Serialize(new object[]
    {
        await db.MealSlots.AsNoTracking().OrderBy(x => x.SlotID).Select(x => new { x.SlotID, x.SelectedMealID, x.Status }).ToListAsync(),
        await db.MealOptions.AsNoTracking().OrderBy(x => x.SlotID).ThenBy(x => x.OptionRank).ToListAsync(),
        await db.FoodLogs.AsNoTracking().OrderBy(x => x.FoodLogID).Select(x => new { x.FoodLogID, x.MealID, x.QuantityGrams, x.EstimatedCalories }).ToListAsync(),
        await db.UserFavoriteMeals.AsNoTracking().OrderBy(x => x.MealID).ToListAsync(),
        await db.MealIngredients.AsNoTracking().OrderBy(x => x.MealID).ThenBy(x => x.FoodID).ToListAsync(),
    });

    private static async Task<(Guid SlotId, Guid First, Guid Second)> LunchSlotAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        var slot = await db.MealSlots.Where(s => s.SlotType == "Lunch").OrderBy(s => s.SlotID).FirstAsync();
        var options = await db.MealOptions.Where(o => o.SlotID == slot.SlotID).OrderBy(o => o.OptionRank).Select(o => o.MealID).ToListAsync();
        return (slot.SlotID, options[0], options[1]);
    }

    /// <summary>Retires one ingredient food of the meal that no other option of the slot uses; the meal stays Active.</summary>
    private static async Task RetireAnIngredientOfAsync(TestDatabase database, Guid mealId, Guid keepUsableMealId)
    {
        await using var db = database.CreateContext();
        var keep = await db.MealIngredients.Where(i => i.MealID == keepUsableMealId).Select(i => i.FoodID).ToListAsync();
        var foodId = await db.MealIngredients.Where(i => i.MealID == mealId && !keep.Contains(i.FoodID)).Select(i => i.FoodID).FirstAsync();
        (await db.Foods.SingleAsync(f => f.FoodID == foodId)).CatalogStatus = DomainRules.CatalogStatuses.Retired;
        await db.SaveChangesAsync();
        Assert.Equal(DomainRules.CatalogStatuses.Active, (await db.Meals.SingleAsync(m => m.MealID == mealId)).CatalogStatus);
    }

    [Fact]
    public async Task Fr077_an_option_whose_ingredient_was_retired_cannot_be_newly_selected_or_switched_to()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        Assert.Equal(MealPlanOutcome.Success, (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        var (slotId, usable, blocked) = await LunchSlotAsync(database);
        await RetireAnIngredientOfAsync(database, blocked, keepUsableMealId: usable);

        // A new selection is refused.
        var fresh = await service.SelectAsync(database.UserId, slotId, blocked, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, fresh.Outcome);
        Assert.Equal("This meal contains an ingredient that is no longer offered. Choose another option or get new options.", fresh.Message);

        // Changing an existing selection to it is refused too, and the existing selection is kept.
        Assert.Equal(MealPlanOutcome.Success, (await service.SelectAsync(database.UserId, slotId, usable, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.Conflict, (await service.SelectAsync(database.UserId, slotId, blocked, CancellationToken.None)).Outcome);
        await using var db = database.CreateContext();
        Assert.Equal(usable, (await db.MealSlots.SingleAsync(s => s.SlotID == slotId)).SelectedMealID);
        Assert.Contains(await db.MealOptions.Where(o => o.SlotID == slotId).Select(o => o.MealID).ToListAsync(), id => id == blocked); // option kept
    }

    [Fact]
    public async Task Fr077_a_selection_made_before_an_ingredient_was_retired_is_kept_and_unrelated_edits_still_work()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        Assert.Equal(MealPlanOutcome.Success, (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        var (slotId, other, selected) = await LunchSlotAsync(database);
        Assert.Equal(MealPlanOutcome.Success, (await service.SelectAsync(database.UserId, slotId, selected, CancellationToken.None)).Outcome);
        await RetireAnIngredientOfAsync(database, selected, keepUsableMealId: other);
        string before;
        await using (var db = database.CreateContext())
        {
            before = await HistorySnapshotAsync(db);
        }

        // The plan still loads with the selection, and re-confirming the same meal is not a new reference.
        var current = await service.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, current.Outcome);
        Assert.Equal(selected, current.Value!.Days.SelectMany(d => d.Slots).Single(s => s.SlotId == slotId).SelectedMealId);
        Assert.Equal(MealPlanOutcome.Success, (await service.SelectAsync(database.UserId, slotId, selected, CancellationToken.None)).Outcome);
        await using (var db = database.CreateContext())
        {
            Assert.Equal(before, await HistorySnapshotAsync(db));
        }

        // Unrelated edits (completing, skipping, undoing) keep the same MealID and keep working.
        foreach (var status in new[] { "Completed", "Planned", "Skipped", "Planned" })
        {
            var changed = await service.SetSlotStatusAsync(database.UserId, slotId, status, CancellationToken.None);
            Assert.Equal(MealPlanOutcome.Success, changed.Outcome);
        }

        await using var check = database.CreateContext();
        var slot = await check.MealSlots.SingleAsync(s => s.SlotID == slotId);
        Assert.Equal(selected, slot.SelectedMealID);
        Assert.Equal("Planned", slot.Status);
        Assert.True(await check.Meals.AnyAsync(m => m.MealID == selected));
    }
}
