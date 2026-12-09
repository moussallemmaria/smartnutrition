using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using Xunit;
using TestDb = SmartNutrition.Tests.RestaurantRecommendationServiceTests.TestDb;

namespace SmartNutrition.Tests;

// FR-057 Free Day: an eligible day has no meal schedule but stays available for tracking.
public class FreeDayFr057Tests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-18T10:00:00Z");

    [Fact]
    public async Task Today_becomes_a_free_day_and_switching_back_restores_the_same_meals()
    {
        var database = await TestDb.CreateAsync();
        var plans = Plans(database, Now);
        var today = await TodayAsync(database, plans);
        var slot = today.Slots[0];
        await plans.SelectAsync(database.UserId, slot.SlotId, slot.Options[0].MealId, CancellationToken.None);
        var optionsBefore = today.Slots.ToDictionary(item => item.SlotId, item => item.Options.Select(option => option.MealId).ToList());

        var free = await plans.SetFlexibleDayAsync(database.UserId, today.PlanDayId, true, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, free.Outcome);
        var freeDay = free.Value!.Days.Single(day => day.PlanDayId == today.PlanDayId);
        Assert.True(freeDay.IsFlexibleDay);
        Assert.Empty(freeDay.Slots);
        Assert.NotNull(freeDay.Water);
        await using (var db = database.CreateContext())
        {
            Assert.Null((await db.MealSlots.SingleAsync(item => item.SlotID == slot.SlotId)).SelectedMealID);
            Assert.Equal(0, await db.MealChanges.CountAsync());
        }

        var back = await plans.SetFlexibleDayAsync(database.UserId, today.PlanDayId, false, CancellationToken.None);
        var restored = back.Value!.Days.Single(day => day.PlanDayId == today.PlanDayId);
        Assert.False(restored.IsFlexibleDay);
        Assert.Equal(optionsBefore.Count, restored.Slots.Count);
        foreach (var item in restored.Slots)
        {
            Assert.Equal(optionsBefore[item.SlotId], item.Options.Select(option => option.MealId).ToList());
        }
    }

    [Fact]
    public async Task Meal_actions_are_refused_on_a_free_day_but_water_tracking_continues()
    {
        var database = await TestDb.CreateAsync();
        var plans = Plans(database, Now);
        var today = await TodayAsync(database, plans);
        var slot = today.Slots[0];
        await plans.SetFlexibleDayAsync(database.UserId, today.PlanDayId, true, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.InvalidRequest, (await plans.SelectAsync(database.UserId, slot.SlotId, slot.Options[0].MealId, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.InvalidRequest, (await plans.ReplaceOptionsAsync(database.UserId, slot.SlotId, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.InvalidRequest, (await plans.SetPreparationModeAsync(database.UserId, slot.SlotId, "Restaurant", CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.InvalidRequest, (await plans.SetSlotStatusAsync(database.UserId, slot.SlotId, "Completed", CancellationToken.None)).Outcome);

        var water = today.Water!.Intakes[0];
        var logged = await plans.SetWaterIntakeStatusAsync(database.UserId, today.PlanDayId, water.ScheduledWaterId, "Completed", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, logged.Outcome);
        Assert.True(logged.Value!.Water.ConsumedMl > 0);
    }

    [Fact]
    public async Task Past_days_and_other_days_on_free_plans_are_not_eligible()
    {
        var database = await TestDb.CreateAsync();
        var plans = Plans(database, Now);
        var plan = await PlanAsync(database, plans);
        var first = plan.Days.OrderBy(day => day.Date).First();
        var second = plan.Days.OrderBy(day => day.Date).Skip(1).First();

        var otherDay = await plans.SetFlexibleDayAsync(database.UserId, second.PlanDayId, true, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.SubscriptionRequired, otherDay.Outcome);

        var tomorrow = Plans(database, Now.AddDays(1));
        var past = await tomorrow.SetFlexibleDayAsync(database.UserId, first.PlanDayId, true, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, past.Outcome);

        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await plans.SetFlexibleDayAsync(database.UserId, Guid.NewGuid(), true, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Premium_can_free_another_upcoming_day()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        var plans = Plans(database, Now);
        var plan = await PlanAsync(database, plans);
        var second = plan.Days.OrderBy(day => day.Date).Skip(1).First();

        var result = await plans.SetFlexibleDayAsync(database.UserId, second.PlanDayId, true, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.True(result.Value!.Days.Single(day => day.PlanDayId == second.PlanDayId).IsFlexibleDay);
    }

    [Fact]
    public async Task A_day_with_a_completed_meal_cannot_become_a_free_day()
    {
        var database = await TestDb.CreateAsync();
        var plans = Plans(database, Now);
        var today = await TodayAsync(database, plans);
        var slot = today.Slots[0];
        await plans.SelectAsync(database.UserId, slot.SlotId, slot.Options[0].MealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, (await plans.SetSlotStatusAsync(database.UserId, slot.SlotId, "Completed", CancellationToken.None)).Outcome);

        var result = await plans.SetFlexibleDayAsync(database.UserId, today.PlanDayId, true, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.InvalidRequest, result.Outcome);
        Assert.Contains("completed", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static MealPlanService Plans(TestDb database, DateTimeOffset now)
    {
        var clock = new FixedTimeProvider(now);
        return new MealPlanService(
            database,
            new NutritionAssessmentService(database, clock, new NutritionCalculator()),
            clock,
            PassthroughPlanAccessLoader.Instance);
    }

    private static async Task<SmartNutrition.Models.Planning.MealPlanResponse> PlanAsync(TestDb database, MealPlanService plans)
    {
        if ((await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Outcome != MealPlanOutcome.Success)
        {
            Assert.Equal(MealPlanOutcome.Success, (await plans.GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        }

        return (await plans.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
    }

    private static async Task<SmartNutrition.Models.Planning.PlanDayResponse> TodayAsync(TestDb database, MealPlanService plans) =>
        (await PlanAsync(database, plans)).Days.OrderBy(day => day.Date).First();

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
