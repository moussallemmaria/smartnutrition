using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Auth;
using SmartNutrition.Billing;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-010 to FR-014 service behavior against an in-memory database seeded with the
// real starter catalog. Row-level security is not exercised here.
public partial class MealPlanServiceTests
{
    // 22:30 UTC is already the next day in Beirut (UTC+2), so the plan must start on the 15th.
    private static readonly DateTimeOffset ClockNow = DateTimeOffset.Parse("2026-11-14T22:30:00Z");
    private static readonly DateOnly BeirutToday = new(2026, 11, 15);

    [Fact]
    public async Task Generate_persists_an_active_plan_starting_today_in_the_users_time_zone()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();

        var result = await service.GenerateAsync(database.UserId, 7, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var plan = result.Value!;
        Assert.Equal(BeirutToday, plan.StartDate);
        Assert.Equal(BeirutToday.AddDays(6), plan.EndDate);
        Assert.Equal("Active", plan.Status);
        Assert.Equal(7, plan.Days.Count);
        Assert.All(plan.Days, day =>
        {
            Assert.Equal(new[] { "Breakfast", "Lunch", "Dinner", "Drink" }, day.Slots.Select(slot => slot.SlotType));
            Assert.All(day.Slots, slot => Assert.Equal(3, slot.Options.Count));
            Assert.Equal(plan.Targets.WaterTargetMl, day.WaterTargetMl);
        });

        await using var db = database.CreateContext();
        Assert.Equal(1, await db.MealPlans.CountAsync());
        Assert.Equal(7, await db.PlanDays.CountAsync());
        Assert.Equal(28, await db.MealSlots.CountAsync());
        Assert.Equal(84, await db.MealOptions.CountAsync());
    }

    [Fact]
    public async Task Generated_options_respect_the_users_recorded_allergy()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true, allergen: "Eggs");
        var service = database.CreateService();

        var result = await service.GenerateAsync(database.UserId, 14, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        await using var db = database.CreateContext();
        var eggs = await db.Allergens.SingleAsync(item => item.Name == "Eggs");
        var eggMeals = await (
            from ingredient in db.MealIngredients
            join link in db.FoodAllergens on ingredient.FoodID equals link.FoodID
            where link.AllergenID == eggs.AllergenID
            select ingredient.MealID).Distinct().ToListAsync();
        Assert.NotEmpty(eggMeals);
        Assert.DoesNotContain(await db.MealOptions.Select(option => option.MealID).ToListAsync(), eggMeals.Contains);
    }

    [Fact]
    public async Task Planning_notes_and_structured_dislikes_exclude_tomato_cucumber_and_olive_meals()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.PlanningPreferences = "I dislike tomatoes, cucumbers, olives and pickles.";
            db.UserFoodDislikes.Add(new UserFoodDislike
            {
                DislikeID = Guid.NewGuid(),
                UserID = database.UserId,
                CustomName = "Tomatoes"
            });
            await db.SaveChangesAsync();
        }

        var result = await database.CreateService().GenerateAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);

        await using var verify = database.CreateContext();
        var offeredMealIds = await verify.MealOptions.Select(option => option.MealID).Distinct().ToListAsync();
        var offeredFoods = await (
            from ingredient in verify.MealIngredients
            join food in verify.Foods on ingredient.FoodID equals food.FoodID
            where offeredMealIds.Contains(ingredient.MealID)
            select food.Name).Distinct().ToListAsync();
        Assert.DoesNotContain(offeredFoods, name => name.Contains("Tomato", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(offeredFoods, name => name.Contains("Cucumber", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(offeredFoods, name => name.Contains("Black olives", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(offeredFoods, name => name.Contains("pickle", StringComparison.OrdinalIgnoreCase));
        // Olive oil is not treated as a table-olive dislike.
        Assert.Contains(offeredFoods, name => name.Equals("Olive oil", StringComparison.OrdinalIgnoreCase)
            || !offeredFoods.Any(item => item.Contains("olive", StringComparison.OrdinalIgnoreCase)));

        // Unrelated vegetables remain in the catalog and can still be offered.
        Assert.Contains(
            await verify.MealIngredients
                .Where(item => offeredMealIds.Contains(item.MealID))
                .Join(verify.Foods, item => item.FoodID, food => food.FoodID, (_, food) => food.Name)
                .ToListAsync(),
            name => name.Contains("Carrot", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Spinach", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Zucchini", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Broccoli", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task New_options_also_respect_planning_note_dislikes()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.PlanningPreferences = "Dislikes: tomatoes, cucumbers, olives, pickles";
            await db.SaveChangesAsync();
        }

        await database.AddSubscriptionAsync("Premium");
        var service = database.CreateService();
        var generated = await service.GenerateAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, generated.Outcome);

        MealPlanResult<SelectMealResponse>? replaced = null;
        foreach (var slot in generated.Value!.Days.SelectMany(day => day.Slots))
        {
            var attempt = await service.ReplaceOptionsAsync(database.UserId, slot.SlotId, CancellationToken.None);
            if (attempt.Outcome == MealPlanOutcome.Success)
            {
                replaced = attempt;
                break;
            }

            Assert.Equal(MealPlanOutcome.NoSuitableMeals, attempt.Outcome);
        }

        Assert.NotNull(replaced);
        await using var verify = database.CreateContext();
        var mealIds = replaced!.Value!.Slot.Options.Select(option => option.MealId).ToList();
        var withTomato = await (
            from ingredient in verify.MealIngredients
            join food in verify.Foods on ingredient.FoodID equals food.FoodID
            where mealIds.Contains(ingredient.MealID) && food.Name.Contains("Tomato")
            select ingredient.MealID).AnyAsync();
        Assert.False(withTomato);
        var withCucumber = await (
            from ingredient in verify.MealIngredients
            join food in verify.Foods on ingredient.FoodID equals food.FoodID
            where mealIds.Contains(ingredient.MealID) && food.Name.Contains("Cucumber")
            select ingredient.MealID).AnyAsync();
        Assert.False(withCucumber);
    }

    [Fact]
    public async Task Generate_without_an_assessment_is_blocked_and_saves_nothing()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: false);
        var service = database.CreateService();

        var result = await service.GenerateAsync(database.UserId, 7, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Blocked, result.Outcome);
        Assert.Contains(result.Blockers, blocker => blocker.Code == NutritionAssessmentReview.BlockerCodes.NoAssessment);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.MealPlans.CountAsync());
    }

    [Fact]
    public async Task Pending_dietitian_review_blocks_automatic_planning()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true, withMedicalCondition: true);
        var service = database.CreateService();

        var result = await service.GenerateAsync(database.UserId, 7, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Blocked, result.Outcome);
        Assert.Contains(result.Blockers, blocker => blocker.Code == NutritionAssessmentReview.BlockerCodes.DietitianReviewRequired);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(30)]
    public async Task Unsupported_period_is_rejected(int days)
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var result = await database.CreateService().GenerateAsync(database.UserId, days, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, result.Outcome);
    }

    [Fact]
    public async Task A_second_plan_for_the_same_dates_is_a_conflict()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();

        await service.GenerateAsync(database.UserId, 3, CancellationToken.None);
        var second = await service.GenerateAsync(database.UserId, 7, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Conflict, second.Outcome);
        await using var db = database.CreateContext();
        Assert.Equal(1, await db.MealPlans.CountAsync());
    }

    // A plan row with no days (left by hand-made test data) is not a usable plan: it must not
    // be returned as current, and must not block creating a real plan for the same dates.
    private static async Task<Guid> AddEmptyActivePlanAsync(TestDatabase database, DateOnly start, DateOnly end)
    {
        await using var db = database.CreateContext();
        var assessmentId = await db.NutritionAssessments
            .Where(item => item.UserID == database.UserId)
            .Select(item => item.AssessmentID)
            .FirstAsync();
        var planId = Guid.NewGuid();
        db.MealPlans.Add(new MealPlan
        {
            PlanID = planId,
            UserID = database.UserId,
            AssessmentID = assessmentId,
            StartDate = start,
            EndDate = end,
            Status = "Active"
        });
        await db.SaveChangesAsync();
        return planId;
    }

    [Fact]
    public async Task An_empty_active_plan_is_not_returned_as_the_current_plan()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await AddEmptyActivePlanAsync(database, BeirutToday.AddDays(-4), BeirutToday.AddDays(2));

        var current = await database.CreateService().GetCurrentAsync(database.UserId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.NotFound, current.Outcome);
        Assert.Null(current.Value);
    }

    [Fact]
    public async Task An_empty_active_plan_does_not_block_creating_a_plan_for_the_same_dates()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var emptyId = await AddEmptyActivePlanAsync(database, BeirutToday.AddDays(-4), BeirutToday.AddDays(2));
        var service = database.CreateService();

        var created = await service.GenerateAsync(database.UserId, 3, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, created.Outcome);
        // Dates still come from the user's time zone, unchanged by the fix.
        Assert.Equal(BeirutToday, created.Value!.StartDate);
        Assert.Equal(BeirutToday.AddDays(2), created.Value.EndDate);
        Assert.Equal(3, created.Value.Days.Count);

        var current = await service.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.Equal(created.Value.PlanId, current.Value!.PlanId);

        // The empty row is left exactly as it was; the fix only stops it from counting.
        await using var db = database.CreateContext();
        var empty = await db.MealPlans.AsNoTracking().SingleAsync(item => item.PlanID == emptyId);
        Assert.Equal("Active", empty.Status);
        Assert.Equal(2, await db.MealPlans.CountAsync());
    }

    [Fact]
    public async Task A_plan_with_days_still_blocks_an_overlapping_plan_even_next_to_an_empty_one()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await AddEmptyActivePlanAsync(database, BeirutToday.AddDays(-4), BeirutToday.AddDays(2));
        var service = database.CreateService();

        var first = await service.GenerateAsync(database.UserId, 7, CancellationToken.None);
        var second = await service.GenerateAsync(database.UserId, 3, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, first.Outcome);
        Assert.Equal(MealPlanOutcome.Conflict, second.Outcome);
        Assert.Equal("You already have a meal plan for these dates.", second.Message);
        await using var db = database.CreateContext();
        Assert.Equal(2, await db.MealPlans.CountAsync());
    }

    [Fact]
    public async Task Current_plan_is_only_visible_to_its_owner()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var other = await database.AddUserAsync();
        var service = database.CreateService();
        var created = await service.GenerateAsync(database.UserId, 7, CancellationToken.None);

        var mine = await service.GetCurrentAsync(database.UserId, CancellationToken.None);
        var theirs = await service.GetCurrentAsync(other, CancellationToken.None);

        Assert.Equal(created.Value!.PlanId, mine.Value!.PlanId);
        Assert.Equal(MealPlanOutcome.NotFound, theirs.Outcome);
    }

    [Fact]
    public async Task Choosing_among_the_options_is_free_and_can_be_changed()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var other = await database.AddUserAsync();
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        var otherSlot = plan.Days[0].Slots[1];

        var first = await service.SelectAsync(database.UserId, slot.SlotId, slot.Options[0].MealId, CancellationToken.None);
        var second = await service.SelectAsync(database.UserId, slot.SlotId, slot.Options[1].MealId, CancellationToken.None);
        var third = await service.SelectAsync(database.UserId, slot.SlotId, slot.Options[2].MealId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, first.Outcome);
        Assert.Equal(MealPlanOutcome.Success, second.Outcome);
        Assert.Equal(slot.Options[2].MealId, third.Value!.Slot.SelectedMealId);
        Assert.True(third.Value.SwapStatus.FreeSwapAvailable);

        // A meal that is not one of this slot's options is refused.
        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await service.SelectAsync(database.UserId, otherSlot.SlotId, slot.Options[0].MealId, CancellationToken.None)).Outcome);

        // Another user cannot choose in this plan.
        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await service.SelectAsync(other, otherSlot.SlotId, otherSlot.Options[0].MealId, CancellationToken.None)).Outcome);

        await using var db = database.CreateContext();
        Assert.Equal(0, await db.MealChanges.CountAsync());
        Assert.Null((await db.MealSlots.SingleAsync(item => item.SlotID == otherSlot.SlotId)).SelectedMealID);

        // FR-014: re-selecting keeps a single Plan FoodLog for the slot (no duplicates).
        var logs = await db.FoodLogs
            .Where(log => log.UserID == database.UserId && log.MealSlotID == slot.SlotId)
            .ToListAsync();
        Assert.Single(logs);
        Assert.Equal("Plan", logs[0].Source);
        Assert.Equal(slot.Options[2].MealId, logs[0].MealID);
        Assert.Null(logs[0].DishID);
        Assert.True(logs[0].ConfirmedByUser);
        Assert.True(logs[0].QuantityGrams > 0);
        Assert.Equal(slot.Options[2].Calories, logs[0].EstimatedCalories);
        Assert.Equal(slot.Options[2].ProteinG, logs[0].ProteinG);
        Assert.Equal(slot.Options[2].CarbsG, logs[0].CarbsG);
        Assert.Equal(slot.Options[2].FatG, logs[0].FatG);
        Assert.Equal(0, await db.FoodLogs.CountAsync(log => log.UserID == other));
    }

    [Fact]
    public async Task Confirming_a_meal_creates_or_updates_one_plan_food_log()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        var firstMeal = slot.Options[0];
        var secondMeal = slot.Options[1];

        Assert.Equal(
            MealPlanOutcome.Success,
            (await service.SelectAsync(database.UserId, slot.SlotId, firstMeal.MealId, CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            var log = await db.FoodLogs.SingleAsync(item =>
                item.UserID == database.UserId && item.MealSlotID == slot.SlotId);
            Assert.Equal(firstMeal.MealId, log.MealID);
            Assert.Equal("Plan", log.Source);
            Assert.Null(log.DishID);
            var expectedGrams = await db.MealIngredients
                .Where(item => item.MealID == firstMeal.MealId)
                .SumAsync(item => item.QuantityGrams);
            Assert.Equal(expectedGrams, log.QuantityGrams);
            Assert.Equal(firstMeal.Calories, log.EstimatedCalories);
        }

        // Same confirmation again is idempotent.
        Assert.Equal(
            MealPlanOutcome.Success,
            (await service.SelectAsync(database.UserId, slot.SlotId, firstMeal.MealId, CancellationToken.None)).Outcome);

        // Switching options updates the same log.
        Assert.Equal(
            MealPlanOutcome.Success,
            (await service.SelectAsync(database.UserId, slot.SlotId, secondMeal.MealId, CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            var logs = await db.FoodLogs
                .Where(item => item.UserID == database.UserId && item.MealSlotID == slot.SlotId)
                .ToListAsync();
            Assert.Single(logs);
            Assert.Equal(secondMeal.MealId, logs[0].MealID);
            Assert.Equal(secondMeal.Calories, logs[0].EstimatedCalories);
            Assert.Equal(secondMeal.ProteinG, logs[0].ProteinG);
            Assert.Null(logs[0].DishID);
        }
    }

    [Fact]
    public async Task Confirming_collapses_duplicate_plan_food_logs_for_the_slot()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        var mealId = slot.Options[0].MealId;
        var otherMealId = slot.Options[1].MealId;

        await using (var db = database.CreateContext())
        {
            db.FoodLogs.AddRange(
                new FoodLog
                {
                    FoodLogID = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"),
                    UserID = database.UserId,
                    MealSlotID = slot.SlotId,
                    MealID = otherMealId,
                    QuantityGrams = 100m,
                    EstimatedCalories = 1m,
                    Source = "Plan",
                    ConfirmedByUser = true,
                    ConsumedAt = ClockNow.UtcDateTime
                },
                new FoodLog
                {
                    FoodLogID = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000002"),
                    UserID = database.UserId,
                    MealSlotID = slot.SlotId,
                    MealID = otherMealId,
                    QuantityGrams = 100m,
                    EstimatedCalories = 2m,
                    Source = "Plan",
                    ConfirmedByUser = true,
                    ConsumedAt = ClockNow.UtcDateTime
                },
                new FoodLog
                {
                    FoodLogID = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000003"),
                    UserID = database.UserId,
                    MealSlotID = slot.SlotId,
                    MealID = null,
                    QuantityGrams = 50m,
                    EstimatedCalories = 9m,
                    Source = "Manual",
                    ConfirmedByUser = true,
                    ConsumedAt = ClockNow.UtcDateTime
                });
            await db.SaveChangesAsync();
        }

        Assert.Equal(
            MealPlanOutcome.Success,
            (await service.SelectAsync(database.UserId, slot.SlotId, mealId, CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            var planLogs = await db.FoodLogs
                .Where(item => item.UserID == database.UserId && item.MealSlotID == slot.SlotId && item.Source == "Plan")
                .ToListAsync();
            Assert.Single(planLogs);
            Assert.Equal(mealId, planLogs[0].MealID);
            Assert.Equal(
                1,
                await db.FoodLogs.CountAsync(item =>
                    item.UserID == database.UserId && item.MealSlotID == slot.SlotId && item.Source == "Manual"));
        }
    }

    [Fact]
    public async Task Concurrent_confirms_for_the_same_slot_leave_one_plan_food_log()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        var mealId = slot.Options[0].MealId;

        var results = await Task.WhenAll(
            service.SelectAsync(database.UserId, slot.SlotId, mealId, CancellationToken.None),
            service.SelectAsync(database.UserId, slot.SlotId, mealId, CancellationToken.None),
            service.SelectAsync(database.UserId, slot.SlotId, mealId, CancellationToken.None));

        Assert.All(results, result => Assert.Equal(MealPlanOutcome.Success, result.Outcome));
        await using var db = database.CreateContext();
        Assert.Equal(
            1,
            await db.FoodLogs.CountAsync(item =>
                item.UserID == database.UserId && item.MealSlotID == slot.SlotId && item.Source == "Plan"));
        Assert.Equal(mealId, (await db.MealSlots.SingleAsync(item => item.SlotID == slot.SlotId)).SelectedMealID);
    }

    [Fact]
    public async Task Past_day_confirmation_is_refused_while_today_and_future_remain_allowed()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        // ClockNow is 2026-11-14T22:30Z = Beirut 15 Nov; generate a 3-day plan starting today.
        var plan = (await database.CreateService().GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var todaySlot = plan.Days[0].Slots[0];
        var tomorrowSlot = plan.Days[1].Slots[0];

        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateService().SelectAsync(
                database.UserId, todaySlot.SlotId, todaySlot.Options[0].MealId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.Success,
            (await database.CreateService().SelectAsync(
                database.UserId, tomorrowSlot.SlotId, tomorrowSlot.Options[0].MealId, CancellationToken.None)).Outcome);

        // Advance to the day after the plan's first day (Beirut 16 Nov) so day 0 is past.
        var later = database.CreateService(ClockNow.AddDays(1));
        var past = await later.SelectAsync(
            database.UserId, todaySlot.SlotId, todaySlot.Options[1].MealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, past.Outcome);
        Assert.Equal("Meals on past days can't be changed.", past.Message);

        // Same clock: tomorrow's slot (Beirut 16 Nov plan day / local today) stays confirmable.
        Assert.Equal(
            MealPlanOutcome.Success,
            (await later.SelectAsync(
                database.UserId, tomorrowSlot.SlotId, tomorrowSlot.Options[1].MealId, CancellationToken.None)).Outcome);

        await using var db = database.CreateContext();
        Assert.Equal(todaySlot.Options[0].MealId,
            (await db.MealSlots.SingleAsync(item => item.SlotID == todaySlot.SlotId)).SelectedMealID);
        Assert.Equal(tomorrowSlot.Options[1].MealId,
            (await db.MealSlots.SingleAsync(item => item.SlotID == tomorrowSlot.SlotId)).SelectedMealID);
    }

    [Fact]
    public async Task Confirmation_uses_profile_timezone_day_boundary()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var plan = (await database.CreateService().GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var firstDaySlot = plan.Days[0].Slots[0];

        // Beirut is UTC+2 in November: local midnight 16 Nov = 2026-11-15T22:00:00Z.
        var afterBeirutMidnight = database.CreateService(DateTimeOffset.Parse("2026-11-15T22:01:00Z"));
        var refused = await afterBeirutMidnight.SelectAsync(
            database.UserId, firstDaySlot.SlotId, firstDaySlot.Options[0].MealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, refused.Outcome);
        Assert.Equal("Meals on past days can't be changed.", refused.Message);

        // One minute before Beirut midnight is still local 15 Nov.
        var beforeBeirutMidnight = database.CreateService(DateTimeOffset.Parse("2026-11-15T21:59:00Z"));
        Assert.Equal(
            MealPlanOutcome.Success,
            (await beforeBeirutMidnight.SelectAsync(
                database.UserId, firstDaySlot.SlotId, firstDaySlot.Options[0].MealId, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Restaurant_mode_selection_does_not_write_a_meal_food_log()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        var mealId = slot.Options[0].MealId;

        Assert.Equal(
            MealPlanOutcome.Success,
            (await service.SelectAsync(database.UserId, slot.SlotId, mealId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.Success,
            (await service.SetPreparationModeAsync(database.UserId, slot.SlotId, "Restaurant", CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            Assert.Equal(
                0,
                await db.FoodLogs.CountAsync(item =>
                    item.UserID == database.UserId && item.MealSlotID == slot.SlotId));
            Assert.Null((await db.MealSlots.SingleAsync(item => item.SlotID == slot.SlotId)).SelectedMealID);
        }

        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await service.SelectAsync(database.UserId, slot.SlotId, mealId, CancellationToken.None)).Outcome);

        await using (var db = database.CreateContext())
        {
            Assert.Equal(
                0,
                await db.FoodLogs.CountAsync(item =>
                    item.UserID == database.UserId && item.MealSlotID == slot.SlotId));
            Assert.Equal(
                0,
                await db.FoodLogs.CountAsync(item =>
                    item.UserID == database.UserId && item.MealID == mealId));
        }
    }

    [Fact]
    public async Task New_options_replace_all_three_and_use_the_free_daily_change()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true, allergen: "Peanuts");
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var breakfast = plan.Days[0].Slots[0];
        var oldOptions = breakfast.Options.Select(option => option.MealId).ToList();
        await service.SelectAsync(database.UserId, breakfast.SlotId, oldOptions[0], CancellationToken.None);

        await using (var before = database.CreateContext())
        {
            Assert.Equal(
                1,
                await before.FoodLogs.CountAsync(item =>
                    item.UserID == database.UserId && item.MealSlotID == breakfast.SlotId));
        }

        var result = await service.ReplaceOptionsAsync(database.UserId, breakfast.SlotId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var slot = result.Value!.Slot;
        Assert.Equal(3, slot.Options.Count);
        Assert.Empty(slot.Options.Select(option => option.MealId).Intersect(oldOptions));
        Assert.Equal(new[] { 1, 2, 3 }, slot.Options.Select(option => option.Rank));
        Assert.Null(slot.SelectedMealId);
        Assert.False(result.Value.SwapStatus.FreeSwapAvailable);
        Assert.Equal(1, result.Value.SwapStatus.SwapsToday);

        await using var db = database.CreateContext();
        // New options still respect the recorded allergy (FR-015 / BR-002).
        var peanuts = (await db.Allergens.SingleAsync(item => item.Name == "Peanuts")).AllergenID;
        var catalog = await MealPlanService.LoadCatalogAsync(db, CancellationToken.None);
        Assert.All(slot.Options, option =>
            Assert.DoesNotContain(peanuts, catalog.Single(meal => meal.MealId == option.MealId).AllergenIds));

        // The old options are gone and the change is recorded once.
        Assert.Equal(3, await db.MealOptions.CountAsync(option => option.SlotID == breakfast.SlotId));
        var change = await db.MealChanges.SingleAsync();
        Assert.Equal(breakfast.SlotId, change.SlotID);
        Assert.Equal(oldOptions[0], change.PreviousMealID);
        Assert.Equal(slot.Options[0].MealId, change.NewMealID);
        // Cleared selection also removes the Plan FoodLog for that slot.
        Assert.Equal(
            0,
            await db.FoodLogs.CountAsync(item =>
                item.UserID == database.UserId && item.MealSlotID == breakfast.SlotId));

        // Choosing one of the new options is free and writes a fresh Plan FoodLog.
        var chosen = await service.SelectAsync(database.UserId, breakfast.SlotId, slot.Options[1].MealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, chosen.Outcome);
        await using var after = database.CreateContext();
        Assert.Equal(
            1,
            await after.FoodLogs.CountAsync(item =>
                item.UserID == database.UserId && item.MealSlotID == breakfast.SlotId));
    }

    [Fact]
    public async Task Generating_a_plan_seeds_water_occasions_without_duplicates_on_reload()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        Assert.All(plan.Days, day =>
        {
            Assert.NotNull(day.Water);
            Assert.True(day.Water!.TotalCount >= 1);
            Assert.Equal(0, day.Water.CompletedCount);
            Assert.Equal(0, day.Water.ConsumedMl);
            Assert.Equal(day.Water.TotalCount, day.Water.Intakes.Count);
        });

        var reloaded = (await service.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        Assert.Equal(
            plan.Days[0].Water!.TotalCount,
            reloaded.Days[0].Water!.TotalCount);

        await using var db = database.CreateContext();
        var dayId = plan.Days[0].PlanDayId;
        Assert.Equal(
            plan.Days[0].Water!.TotalCount,
            await db.ScheduledWaterIntakes.CountAsync(item => item.PlanDayID == dayId));
    }

    [Fact]
    public async Task Completing_water_intake_creates_water_log_and_undo_removes_it()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var other = await database.AddUserAsync();
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var day = plan.Days[0];
        var glass = day.Water!.Intakes[0];

        var completed = await service.SetWaterIntakeStatusAsync(
            database.UserId,
            day.PlanDayId,
            glass.ScheduledWaterId,
            "Completed",
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, completed.Outcome);
        Assert.Equal(1, completed.Value!.Water.CompletedCount);
        Assert.Equal(glass.AmountMl, completed.Value.Water.ConsumedMl);
        Assert.Equal("Completed", completed.Value.Water.Intakes[0].Status);
        Assert.NotNull(completed.Value.Water.Intakes[0].WaterLogId);

        var again = await service.SetWaterIntakeStatusAsync(
            database.UserId,
            day.PlanDayId,
            glass.ScheduledWaterId,
            "Completed",
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, again.Outcome);
        Assert.Equal(1, again.Value!.Water.CompletedCount);

        await using (var db = database.CreateContext())
        {
            Assert.Equal(1, await db.WaterLogs.CountAsync(item => item.UserID == database.UserId));
            Assert.Equal(glass.AmountMl, await db.WaterLogs.Select(item => item.AmountMl).SingleAsync());
        }

        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await service.SetWaterIntakeStatusAsync(
                other,
                day.PlanDayId,
                glass.ScheduledWaterId,
                "Completed",
                CancellationToken.None)).Outcome);

        var undone = await service.SetWaterIntakeStatusAsync(
            database.UserId,
            day.PlanDayId,
            glass.ScheduledWaterId,
            "Planned",
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, undone.Outcome);
        Assert.Equal(0, undone.Value!.Water.CompletedCount);
        Assert.Equal(0, undone.Value.Water.ConsumedMl);

        await using (var db = database.CreateContext())
        {
            Assert.Equal(0, await db.WaterLogs.CountAsync(item => item.UserID == database.UserId));
            Assert.Equal(
                "Planned",
                (await db.ScheduledWaterIntakes.SingleAsync(item => item.ScheduledWaterID == glass.ScheduledWaterId)).Status);
        }

        var undoneAgain = await service.SetWaterIntakeStatusAsync(
            database.UserId,
            day.PlanDayId,
            glass.ScheduledWaterId,
            "Planned",
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, undoneAgain.Outcome);
        Assert.Equal(0, undoneAgain.Value!.Water.ConsumedMl);
    }

    [Fact]
    public async Task Concurrent_water_completion_keeps_one_water_log()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var day = plan.Days[0];
        var glass = day.Water!.Intakes[0];

        var results = await Task.WhenAll(
            service.SetWaterIntakeStatusAsync(database.UserId, day.PlanDayId, glass.ScheduledWaterId, "Completed", CancellationToken.None),
            service.SetWaterIntakeStatusAsync(database.UserId, day.PlanDayId, glass.ScheduledWaterId, "Completed", CancellationToken.None),
            service.SetWaterIntakeStatusAsync(database.UserId, day.PlanDayId, glass.ScheduledWaterId, "Completed", CancellationToken.None));

        Assert.All(results, result => Assert.Equal(MealPlanOutcome.Success, result.Outcome));
        await using var db = database.CreateContext();
        Assert.Equal(1, await db.WaterLogs.CountAsync(item => item.UserID == database.UserId));
        Assert.Equal(
            "Completed",
            (await db.ScheduledWaterIntakes.SingleAsync(item => item.ScheduledWaterID == glass.ScheduledWaterId)).Status);
    }

    [Fact]
    public async Task Fr045_recalculation_updates_today_future_targets_and_preserves_completed_logs()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var today = plan.Days[0];
        var glass = today.Water!.Intakes[0];
        var originalTarget = today.Water.TargetMl;
        Assert.Equal(2775, originalTarget); // 65 kg × 35 + ModeratelyActive 500

        var completed = await service.SetWaterIntakeStatusAsync(
            database.UserId,
            today.PlanDayId,
            glass.ScheduledWaterId,
            "Completed",
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, completed.Outcome);
        var completedLogId = completed.Value!.Water.Intakes[0].WaterLogId;
        var completedAmount = completed.Value.Water.ConsumedMl;
        Assert.NotNull(completedLogId);

        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.WeightKg = 80m;
            profile.ActivityLevel = "Sedentary";
            await db.SaveChangesAsync();
        }

        var assessments = new NutritionAssessmentService(
            database,
            new FixedTimeProvider(ClockNow),
            new NutritionCalculator());
        var recalculated = await assessments.CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        Assert.Equal(NutritionAssessmentOutcome.Success, recalculated.Outcome);
        Assert.Equal(2800, recalculated.Value!.WaterTargetMl); // 80 × 35 + 0

        var reloaded = (await service.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        Assert.All(reloaded.Days, day =>
        {
            Assert.Equal(2800, day.WaterTargetMl);
            Assert.Equal(2800, day.Water!.TargetMl);
            Assert.Equal(WaterOccasionSchedule.OccasionCount(2800), day.Water.TotalCount);
            Assert.Equal(
                day.Water.TargetMl,
                day.Water.ConsumedMl + day.Water.RemainingMl);
            var planned = day.Water.Intakes.Where(item => item.Status != "Completed").ToList();
            var expectedPlanned = WaterOccasionSchedule.PortionAmountsMlForCount(
                day.Water.RemainingMl,
                planned.Count);
            Assert.Equal(expectedPlanned, planned.Select(item => item.AmountMl));
        });

        var todayReloaded = reloaded.Days[0];
        Assert.Equal(1, todayReloaded.Water!.CompletedCount);
        Assert.Equal(completedAmount, todayReloaded.Water.ConsumedMl);
        Assert.Contains(todayReloaded.Water.Intakes, item => item.WaterLogId == completedLogId);

        await using (var db = database.CreateContext())
        {
            Assert.Equal(1, await db.WaterLogs.CountAsync(item => item.UserID == database.UserId));
            var log = await db.WaterLogs.SingleAsync(item => item.WaterLogID == completedLogId);
            Assert.Equal(completedAmount, log.AmountMl);

            var historicalId = Guid.NewGuid();
            db.PlanDays.Add(new PlanDay
            {
                PlanDayID = historicalId,
                PlanID = plan.PlanId,
                PlanDate = BeirutToday.AddDays(-2),
                WaterTargetMl = originalTarget
            });
            await db.SaveChangesAsync();

            await WaterTargetScheduleSync.ApplyToActiveScheduleAsync(
                db,
                database.UserId,
                2800,
                BeirutToday,
                CancellationToken.None);
            await db.SaveChangesAsync();

            var historical = await db.PlanDays.SingleAsync(item => item.PlanDayID == historicalId);
            Assert.Equal(originalTarget, historical.WaterTargetMl);
        }
    }

    [Fact]
    public async Task Fr045_recalculation_does_not_duplicate_water_occasions()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var generated = await service.GenerateAsync(database.UserId, 3, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, generated.Outcome);
        var plan = generated.Value!;
        var dayId = plan.Days[0].PlanDayId;
        var beforeCount = plan.Days[0].Water!.TotalCount;

        var assessments = new NutritionAssessmentService(
            database,
            new FixedTimeProvider(ClockNow),
            new NutritionCalculator());
        await assessments.CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        await assessments.CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        var reloaded = (await service.GetCurrentAsync(database.UserId, CancellationToken.None)).Value!;
        Assert.Equal(beforeCount, reloaded.Days[0].Water!.TotalCount);
        await using var db = database.CreateContext();
        Assert.Equal(
            beforeCount,
            await db.ScheduledWaterIntakes.CountAsync(item => item.PlanDayID == dayId));
    }

    [Fact]
    public async Task Completing_a_selected_meal_persists_status_and_reuses_plan_food_log()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var other = await database.AddUserAsync();
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        var meal = slot.Options[0];

        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await service.SetSlotStatusAsync(database.UserId, slot.SlotId, "Completed", CancellationToken.None)).Outcome);

        Assert.Equal(
            MealPlanOutcome.Success,
            (await service.SelectAsync(database.UserId, slot.SlotId, meal.MealId, CancellationToken.None)).Outcome);

        await using (var before = database.CreateContext())
        {
            Assert.Equal("Planned", (await before.MealSlots.SingleAsync(item => item.SlotID == slot.SlotId)).Status);
            Assert.Equal(1, await before.FoodLogs.CountAsync(item => item.MealSlotID == slot.SlotId && item.Source == "Plan"));
        }

        var completed = await service.SetSlotStatusAsync(
            database.UserId,
            slot.SlotId,
            "Completed",
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, completed.Outcome);
        Assert.Equal("Completed", completed.Value!.Slot.Status);
        Assert.Equal(meal.MealId, completed.Value.Slot.SelectedMealId);

        var again = await service.SetSlotStatusAsync(
            database.UserId,
            slot.SlotId,
            "Completed",
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, again.Outcome);
        Assert.Equal("Completed", again.Value!.Slot.Status);

        await using (var db = database.CreateContext())
        {
            Assert.Equal("Completed", (await db.MealSlots.SingleAsync(item => item.SlotID == slot.SlotId)).Status);
            Assert.Equal(1, await db.FoodLogs.CountAsync(item => item.MealSlotID == slot.SlotId && item.Source == "Plan"));
            var log = await db.FoodLogs.SingleAsync(item => item.MealSlotID == slot.SlotId);
            Assert.Equal(meal.Calories, log.EstimatedCalories);
        }

        var reloaded = await service.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.Equal(
            "Completed",
            reloaded.Value!.Days[0].Slots.Single(item => item.SlotId == slot.SlotId).Status);

        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await service.SetSlotStatusAsync(other, slot.SlotId, "Completed", CancellationToken.None)).Outcome);

        var missing = await service.SetSlotStatusAsync(
            database.UserId,
            Guid.NewGuid(),
            "Completed",
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, missing.Outcome);

        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await service.SetSlotStatusAsync(database.UserId, slot.SlotId, "Eaten", CancellationToken.None)).Outcome);

        var undone = await service.SetSlotStatusAsync(
            database.UserId,
            slot.SlotId,
            "Planned",
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, undone.Outcome);
        Assert.Equal("Planned", undone.Value!.Slot.Status);
        await using (var db = database.CreateContext())
        {
            Assert.Equal(1, await db.FoodLogs.CountAsync(item => item.MealSlotID == slot.SlotId && item.Source == "Plan"));
        }
    }

    [Fact]
    public async Task Changing_selection_clears_completion_and_skip_removes_plan_food_log()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        var first = slot.Options[0];
        var second = slot.Options[1];

        await service.SelectAsync(database.UserId, slot.SlotId, first.MealId, CancellationToken.None);
        await service.SetSlotStatusAsync(database.UserId, slot.SlotId, "Completed", CancellationToken.None);

        var switched = await service.SelectAsync(database.UserId, slot.SlotId, second.MealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, switched.Outcome);
        Assert.Equal("Planned", switched.Value!.Slot.Status);
        Assert.Equal(second.MealId, switched.Value.Slot.SelectedMealId);

        await service.SetSlotStatusAsync(database.UserId, slot.SlotId, "Completed", CancellationToken.None);
        var skipped = await service.SetSlotStatusAsync(
            database.UserId,
            slot.SlotId,
            "Skipped",
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, skipped.Outcome);
        Assert.Equal("Skipped", skipped.Value!.Slot.Status);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.FoodLogs.CountAsync(item => item.MealSlotID == slot.SlotId && item.Source == "Plan"));
    }

    [Fact]
    public async Task Concurrent_completion_requests_keep_one_plan_food_log_and_completed_status()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        await service.SelectAsync(database.UserId, slot.SlotId, slot.Options[0].MealId, CancellationToken.None);

        var results = await Task.WhenAll(
            service.SetSlotStatusAsync(database.UserId, slot.SlotId, "Completed", CancellationToken.None),
            service.SetSlotStatusAsync(database.UserId, slot.SlotId, "Completed", CancellationToken.None),
            service.SetSlotStatusAsync(database.UserId, slot.SlotId, "Completed", CancellationToken.None));

        Assert.All(results, result => Assert.Equal(MealPlanOutcome.Success, result.Outcome));
        await using var db = database.CreateContext();
        Assert.Equal("Completed", (await db.MealSlots.SingleAsync(item => item.SlotID == slot.SlotId)).Status);
        Assert.Equal(1, await db.FoodLogs.CountAsync(item => item.MealSlotID == slot.SlotId && item.Source == "Plan"));
    }

    [Fact]
    public async Task Consumed_filter_counts_plan_logs_only_when_slot_is_completed()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var slot = plan.Days[0].Slots[0];
        var meal = slot.Options[0];
        await service.SelectAsync(database.UserId, slot.SlotId, meal.MealId, CancellationToken.None);

        await using (var db = database.CreateContext())
        {
            var logs = await db.FoodLogs.AsNoTracking().Where(item => item.UserID == database.UserId).ToListAsync();
            var completedIds = await ConsumedFoodLogFilter.LoadCompletedPlanSlotIdsAsync(
                db,
                database.UserId,
                logs.Select(item => item.MealSlotID),
                CancellationToken.None);
            Assert.Empty(ConsumedFoodLogFilter.FilterCountable(logs, completedIds));
        }

        await service.SetSlotStatusAsync(database.UserId, slot.SlotId, "Completed", CancellationToken.None);

        await using (var db = database.CreateContext())
        {
            var logs = await db.FoodLogs.AsNoTracking().Where(item => item.UserID == database.UserId).ToListAsync();
            var completedIds = await ConsumedFoodLogFilter.LoadCompletedPlanSlotIdsAsync(
                db,
                database.UserId,
                logs.Select(item => item.MealSlotID),
                CancellationToken.None);
            var counted = ConsumedFoodLogFilter.FilterCountable(logs, completedIds);
            Assert.Single(counted);
            Assert.Equal(meal.Calories, counted[0].EstimatedCalories);
        }
    }

    [Fact]
    public async Task Strict_restrictions_can_leave_fewer_than_three_new_options_but_never_break_one()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true, allergen: "Gluten");
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var breakfast = plan.Days[0].Slots[0];

        var result = await service.ReplaceOptionsAsync(database.UserId, breakfast.SlotId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var options = result.Value!.Slot.Options;
        Assert.InRange(options.Count, 1, 3);
        Assert.Empty(options.Select(option => option.MealId).Intersect(breakfast.Options.Select(option => option.MealId)));

        await using var db = database.CreateContext();
        var gluten = (await db.Allergens.SingleAsync(item => item.Name == "Gluten")).AllergenID;
        var catalog = await MealPlanService.LoadCatalogAsync(db, CancellationToken.None);
        Assert.All(options, option =>
            Assert.DoesNotContain(gluten, catalog.Single(meal => meal.MealId == option.MealId).AllergenIds));
    }

    [Fact]
    public async Task A_second_options_change_the_same_day_needs_a_subscription()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var breakfast = plan.Days[0].Slots[0];
        var lunch = plan.Days[0].Slots[1];
        var lunchOptions = lunch.Options.Select(option => option.MealId).ToList();

        Assert.Equal(MealPlanOutcome.Success, (await service.ReplaceOptionsAsync(database.UserId, breakfast.SlotId, CancellationToken.None)).Outcome);
        var second = await service.ReplaceOptionsAsync(database.UserId, lunch.SlotId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.SubscriptionRequired, second.Outcome);
        await using (var db = database.CreateContext())
        {
            Assert.Equal(1, await db.MealChanges.CountAsync());
            var stillThere = await db.MealOptions.Where(option => option.SlotID == lunch.SlotId).Select(option => option.MealID).ToListAsync();
            Assert.Equal(lunchOptions.OrderBy(id => id), stillThere.OrderBy(id => id));
        }

        var current = await service.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.False(current.Value!.SwapStatus.FreeSwapAvailable);

        // The next local day brings a new free change for that day's meals.
        var tomorrow = database.CreateService(ClockNow.AddDays(1));
        var nextDayLunch = plan.Days[1].Slots[1];
        Assert.Equal(MealPlanOutcome.Success, (await tomorrow.ReplaceOptionsAsync(database.UserId, nextDayLunch.SlotId, CancellationToken.None)).Outcome);
    }

    // FR-018 / FR-019: a Free user gets the assessment and a basic plan.
    [Fact]
    public async Task Free_users_get_the_assessment_and_a_basic_plan()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await database.AddSubscriptionAsync("Free");

        var plan = await database.CreateService().GenerateAsync(database.UserId, 7, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, plan.Outcome);
        Assert.Equal("Free", plan.Value!.SwapStatus.PlanCode);
    }

    // FR-020: the daily allowance comes from PlanEntitlements, not from code.
    [Fact]
    public async Task Daily_change_allowance_follows_the_plan_entitlement()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await database.SetFreeUsageLimitAsync("DailyMealSwap", 2);
        var service = database.CreateService();
        var day = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!.Days[0];

        var first = await service.ReplaceOptionsAsync(database.UserId, day.Slots[0].SlotId, CancellationToken.None);
        var second = await service.ReplaceOptionsAsync(database.UserId, day.Slots[1].SlotId, CancellationToken.None);
        var third = await service.ReplaceOptionsAsync(database.UserId, day.Slots[2].SlotId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, first.Outcome);
        Assert.True(first.Value!.SwapStatus.FreeSwapAvailable);
        Assert.Equal(MealPlanOutcome.Success, second.Outcome);
        Assert.Equal(MealPlanOutcome.SubscriptionRequired, third.Outcome);
    }

    // FR-022 / BR-011: other days of the plan are Premium.
    [Fact]
    public async Task Free_users_change_only_todays_meals_and_premium_users_any_upcoming_day()
    {
        var free = await TestDatabase.CreateAsync(withAssessment: true);
        var freeService = free.CreateService();
        var freePlan = (await freeService.GenerateAsync(free.UserId, 3, CancellationToken.None)).Value!;
        Assert.False(freePlan.SwapStatus.CanEditOtherDays);
        Assert.Equal(freePlan.StartDate, freePlan.SwapStatus.Today);

        var tomorrowFree = await freeService.ReplaceOptionsAsync(free.UserId, freePlan.Days[1].Slots[0].SlotId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.SubscriptionRequired, tomorrowFree.Outcome);
        Assert.Contains("another day", tomorrowFree.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Premium", tomorrowFree.Message, StringComparison.Ordinal);

        // The refusal did not use the free change: today's meal can still be changed.
        Assert.Equal(
            MealPlanOutcome.Success,
            (await freeService.ReplaceOptionsAsync(free.UserId, freePlan.Days[0].Slots[0].SlotId, CancellationToken.None)).Outcome);

        var premium = await TestDatabase.CreateAsync(withAssessment: true);
        await premium.AddSubscriptionAsync("Premium");
        var premiumService = premium.CreateService();
        var premiumPlan = (await premiumService.GenerateAsync(premium.UserId, 3, CancellationToken.None)).Value!;
        Assert.True(premiumPlan.SwapStatus.CanEditOtherDays);

        Assert.Equal(
            MealPlanOutcome.Success,
            (await premiumService.ReplaceOptionsAsync(premium.UserId, premiumPlan.Days[1].Slots[0].SlotId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.Success,
            (await premiumService.ReplaceOptionsAsync(premium.UserId, premiumPlan.Days[2].Slots[1].SlotId, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Meals_on_past_days_cannot_be_changed()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await database.AddSubscriptionAsync("Premium");
        var plan = (await database.CreateService().GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;

        var later = database.CreateService(ClockNow.AddDays(1));
        var result = await later.ReplaceOptionsAsync(database.UserId, plan.Days[0].Slots[0].SlotId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.InvalidRequest, result.Outcome);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.MealChanges.CountAsync());
    }

    [Fact]
    public async Task Subscription_status_reports_the_plan_and_its_features()
    {
        var free = await TestDatabase.CreateAsync(withAssessment: false);
        var freeStatus = await new SmartNutrition.Billing.SubscriptionService(
                free, new FixedTimeProvider(ClockNow), PassthroughPlanAccessLoader.Instance)
            .GetAsync(free.UserId, CancellationToken.None);

        Assert.Equal("Free", freeStatus!.PlanCode);
        Assert.False(freeStatus.IsPremium);
        Assert.Equal("Unavailable", freeStatus.Features.Single(item => item.FeatureCode == "MultiDayPlanEditing").AccessMode);
        Assert.Equal(1, freeStatus.Features.Single(item => item.FeatureCode == "DailyMealSwap").UsageLimit);

        var premium = await TestDatabase.CreateAsync(withAssessment: false);
        await premium.AddSubscriptionAsync("Premium");
        var premiumStatus = await new SmartNutrition.Billing.SubscriptionService(
                premium, new FixedTimeProvider(ClockNow), PassthroughPlanAccessLoader.Instance)
            .GetAsync(premium.UserId, CancellationToken.None);

        Assert.True(premiumStatus!.IsPremium);
        Assert.Equal("Included", premiumStatus.Features.Single(item => item.FeatureCode == "MultiDayPlanEditing").AccessMode);
    }

    [Fact]
    public async Task A_subscription_with_multiple_meal_swaps_allows_more_changes()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await database.AddSubscriptionAsync("Premium");
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var breakfastIds = plan.Days[0].Slots[0].Options.Select(option => option.MealId).OrderBy(id => id).ToList();
        var lunchIds = plan.Days[0].Slots[1].Options.Select(option => option.MealId).OrderBy(id => id).ToList();

        var first = await service.ReplaceOptionsAsync(database.UserId, plan.Days[0].Slots[0].SlotId, CancellationToken.None);
        var second = await service.ReplaceOptionsAsync(database.UserId, plan.Days[0].Slots[1].SlotId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, first.Outcome);
        Assert.Equal(MealPlanOutcome.Success, second.Outcome);
        Assert.True(second.Value!.SwapStatus.HasUnlimitedSwaps);
        Assert.Equal(2, second.Value.SwapStatus.SwapsToday);
        Assert.False(first.Value!.Slot.Options.Select(option => option.MealId).OrderBy(id => id).SequenceEqual(breakfastIds));
        Assert.False(second.Value.Slot.Options.Select(option => option.MealId).OrderBy(id => id).SequenceEqual(lunchIds));

        await using var db = database.CreateContext();
        Assert.Equal(2, await db.MealChanges.CountAsync(change => change.UserID == database.UserId));
        var current = await service.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.Equal(2, current.Value!.SwapStatus.SwapsToday);
        Assert.Equal(
            first.Value.Slot.Options.Select(option => option.MealId).OrderBy(id => id),
            current.Value.Days[0].Slots[0].Options.Select(option => option.MealId).OrderBy(id => id));
    }

    // FR-021 / FR-022. Premium multi-day edits persist and remain visible on reload.
    [Fact]
    public async Task Premium_multi_day_swaps_are_persisted_on_the_plan()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await database.AddSubscriptionAsync("Premium");
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        var day1Slot = plan.Days[1].Slots[0];
        var day2Slot = plan.Days[2].Slots[1];
        var day1Before = day1Slot.Options.Select(option => option.MealId).OrderBy(id => id).ToList();
        var day2Before = day2Slot.Options.Select(option => option.MealId).OrderBy(id => id).ToList();

        var first = await service.ReplaceOptionsAsync(database.UserId, day1Slot.SlotId, CancellationToken.None);
        var second = await service.ReplaceOptionsAsync(database.UserId, day2Slot.SlotId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, first.Outcome);
        Assert.Equal(MealPlanOutcome.Success, second.Outcome);
        Assert.False(first.Value!.Slot.Options.Select(option => option.MealId).OrderBy(id => id).SequenceEqual(day1Before));
        Assert.False(second.Value!.Slot.Options.Select(option => option.MealId).OrderBy(id => id).SequenceEqual(day2Before));

        var reloaded = await service.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, reloaded.Outcome);
        Assert.Equal(
            first.Value.Slot.Options.Select(option => option.MealId).OrderBy(id => id),
            reloaded.Value!.Days[1].Slots[0].Options.Select(option => option.MealId).OrderBy(id => id));
        Assert.Equal(
            second.Value.Slot.Options.Select(option => option.MealId).OrderBy(id => id),
            reloaded.Value.Days[2].Slots[1].Options.Select(option => option.MealId).OrderBy(id => id));
        Assert.Equal(2, reloaded.Value.SwapStatus.SwapsToday);
    }

    // Expired or cancelled Premium must not keep MultipleMealSwaps / MultiDayPlanEditing.
    [Fact]
    public async Task Expired_or_cancelled_premium_falls_back_to_free_limits()
    {
        var expired = await TestDatabase.CreateAsync(withAssessment: true);
        await expired.AddSubscriptionAsync("Premium");
        await expired.SetSubscriptionStatusAsync("Expired", endDate: BeirutToday.AddDays(-1));
        var expiredService = expired.CreateService();
        var expiredPlan = (await expiredService.GenerateAsync(expired.UserId, 3, CancellationToken.None)).Value!;
        Assert.Equal("Free", expiredPlan.SwapStatus.PlanCode);
        Assert.False(expiredPlan.SwapStatus.HasUnlimitedSwaps);
        Assert.False(expiredPlan.SwapStatus.CanEditOtherDays);
        Assert.Equal(
            MealPlanOutcome.Success,
            (await expiredService.ReplaceOptionsAsync(expired.UserId, expiredPlan.Days[0].Slots[0].SlotId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.SubscriptionRequired,
            (await expiredService.ReplaceOptionsAsync(expired.UserId, expiredPlan.Days[0].Slots[1].SlotId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.SubscriptionRequired,
            (await expiredService.ReplaceOptionsAsync(expired.UserId, expiredPlan.Days[1].Slots[0].SlotId, CancellationToken.None)).Outcome);

        var cancelled = await TestDatabase.CreateAsync(withAssessment: true);
        await cancelled.AddSubscriptionAsync("Premium");
        await cancelled.SetSubscriptionStatusAsync("Cancelled");
        var cancelledService = cancelled.CreateService();
        var cancelledPlan = (await cancelledService.GenerateAsync(cancelled.UserId, 3, CancellationToken.None)).Value!;
        Assert.Equal("Free", cancelledPlan.SwapStatus.PlanCode);
        Assert.Equal(
            MealPlanOutcome.Success,
            (await cancelledService.ReplaceOptionsAsync(cancelled.UserId, cancelledPlan.Days[0].Slots[0].SlotId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.SubscriptionRequired,
            (await cancelledService.ReplaceOptionsAsync(cancelled.UserId, cancelledPlan.Days[0].Slots[1].SlotId, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task A_free_plan_subscription_does_not_unlock_extra_changes()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        await database.AddSubscriptionAsync("Free");
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;

        await service.ReplaceOptionsAsync(database.UserId, plan.Days[0].Slots[0].SlotId, CancellationToken.None);
        var second = await service.ReplaceOptionsAsync(database.UserId, plan.Days[0].Slots[1].SlotId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.SubscriptionRequired, second.Outcome);
    }

    [Fact]
    public async Task Controller_returns_402_when_a_subscription_is_required()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var plan = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        await service.ReplaceOptionsAsync(database.UserId, plan.Days[0].Slots[0].SlotId, CancellationToken.None);

        var result = Assert.IsType<ObjectResult>(
            await Controller(database).ReplaceOptions(plan.Days[0].Slots[1].SlotId, CancellationToken.None));

        Assert.Equal(StatusCodes.Status402PaymentRequired, result.StatusCode);
        var problem = Assert.IsType<MealPlanProblem>(result.Value);
        Assert.Contains("Premium", problem.Title, StringComparison.Ordinal);
        Assert.Contains("lunch", problem.Title, StringComparison.OrdinalIgnoreCase);
    }

    // FR-016 / BR-009. Two concurrent free swaps must not both consume the daily allowance.
    [Fact]
    public async Task Concurrent_free_swaps_cannot_exceed_the_daily_allowance()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var service = database.CreateService();
        var day = (await service.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!.Days[0];
        var breakfast = day.Slots[0];
        var lunch = day.Slots[1];
        var lunchOptions = lunch.Options.Select(option => option.MealId).OrderBy(id => id).ToList();

        var results = await Task.WhenAll(
            service.ReplaceOptionsAsync(database.UserId, breakfast.SlotId, CancellationToken.None),
            service.ReplaceOptionsAsync(database.UserId, lunch.SlotId, CancellationToken.None));

        Assert.Equal(1, results.Count(item => item.Outcome == MealPlanOutcome.Success));
        Assert.Equal(1, results.Count(item => item.Outcome == MealPlanOutcome.SubscriptionRequired));

        await using var db = database.CreateContext();
        Assert.Equal(1, await db.MealChanges.CountAsync());
        var lunchStill = await db.MealOptions
            .Where(option => option.SlotID == lunch.SlotId)
            .Select(option => option.MealID)
            .OrderBy(id => id)
            .ToListAsync();
        var breakfastStill = await db.MealOptions
            .Where(option => option.SlotID == breakfast.SlotId)
            .Select(option => option.MealID)
            .OrderBy(id => id)
            .ToListAsync();
        // Exactly one of the two slots kept its original options (the refused swap).
        Assert.True(
            lunchStill.SequenceEqual(lunchOptions)
            || breakfastStill.SequenceEqual(breakfast.Options.Select(option => option.MealId).OrderBy(id => id)));
    }

    // Frontend cannot grant Premium: another account's Premium subscription does not unlock this user.
    [Fact]
    public async Task Another_users_premium_subscription_does_not_unlock_extra_swaps()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var otherUser = await database.AddUserAsync();
        await using (var db = database.CreateContext())
        {
            var premiumPlan = await db.SubscriptionPlans.SingleAsync(item => item.Code == "Premium");
            db.Subscriptions.Add(new Subscription
            {
                SubscriptionID = Guid.NewGuid(),
                UserID = otherUser,
                SubscriptionPlanID = premiumPlan.SubscriptionPlanID,
                Status = "Active",
                StartDate = BeirutToday.AddDays(-10),
                EndDate = BeirutToday.AddDays(20)
            });
            await db.SaveChangesAsync();
        }

        var freeService = database.CreateService();
        var plan = (await freeService.GenerateAsync(database.UserId, 3, CancellationToken.None)).Value!;
        Assert.Equal(
            MealPlanOutcome.Success,
            (await freeService.ReplaceOptionsAsync(database.UserId, plan.Days[0].Slots[0].SlotId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.SubscriptionRequired,
            (await freeService.ReplaceOptionsAsync(database.UserId, plan.Days[0].Slots[1].SlotId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.SubscriptionRequired,
            (await freeService.ReplaceOptionsAsync(database.UserId, plan.Days[1].Slots[0].SlotId, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Controller_maps_blockers_to_422_and_success_to_201()
    {
        var blocked = await TestDatabase.CreateAsync(withAssessment: false);
        var blockedController = Controller(blocked);
        var blockedResult = Assert.IsType<UnprocessableEntityObjectResult>(
            await blockedController.Generate(new GenerateMealPlanRequest { Days = 7 }, CancellationToken.None));
        var problem = Assert.IsType<MealPlanProblem>(blockedResult.Value);
        Assert.NotEmpty(problem.PlanBlockers);

        var ready = await TestDatabase.CreateAsync(withAssessment: true);
        var created = Assert.IsType<ObjectResult>(
            await Controller(ready).Generate(new GenerateMealPlanRequest { Days = 7 }, CancellationToken.None));
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);

        var anonymous = new MealPlanController(ready.CreateService(), NullLogger<MealPlanController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        Assert.IsType<UnauthorizedResult>(await anonymous.GetCurrent(CancellationToken.None));
    }

    private static MealPlanController Controller(TestDatabase database)
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, database.UserId.ToString("D")), new Claim("sub", database.UserId.ToString("D"))],
            SupabaseAccessTokenValidator.AuthenticationType);
        return new MealPlanController(database.CreateService(), NullLogger<MealPlanController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            }
        };
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestDatabase : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");

        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<TestDatabase> CreateAsync(
            bool withAssessment,
            bool withMedicalCondition = false,
            string? allergen = null)
        {
            var database = new TestDatabase();
            await using (var db = database.CreateContext())
            {
                await db.Database.EnsureCreatedAsync();
                await AddUserRowsAsync(db, database.UserId);

                if (allergen is not null)
                {
                    var id = (await db.Allergens.SingleAsync(item => item.Name == allergen)).AllergenID;
                    db.UserAllergies.Add(new UserAllergy { UserID = database.UserId, AllergenID = id });
                }

                if (withMedicalCondition)
                {
                    db.MedicalConditions.Add(new MedicalCondition
                    {
                        ConditionID = Guid.NewGuid(),
                        UserID = database.UserId,
                        ConditionName = "Diabetes",
                        ReviewStatus = "Pending",
                        AutomaticPlanningAllowed = false,
                        RecordedAt = ClockNow.UtcDateTime
                    });
                }

                await db.SaveChangesAsync();
            }

            if (withAssessment)
            {
                var assessments = new NutritionAssessmentService(database, new FixedTimeProvider(ClockNow), new NutritionCalculator());
                var created = await assessments.CalculateAndPersistAsync(database.UserId, CancellationToken.None);
                Assert.Equal(NutritionAssessmentOutcome.Success, created.Outcome);
            }

            return database;
        }

        public async Task<Guid> AddUserAsync()
        {
            var userId = Guid.NewGuid();
            await using var db = CreateContext();
            await AddUserRowsAsync(db, userId);
            await db.SaveChangesAsync();
            return userId;
        }

        public MealPlanService CreateService(DateTimeOffset? now = null)
        {
            var clock = new FixedTimeProvider(now ?? ClockNow);
            return new MealPlanService(this, new NutritionAssessmentService(this, clock, new NutritionCalculator()), clock, PassthroughPlanAccessLoader.Instance);
        }

        public async Task SetFreeUsageLimitAsync(string featureCode, int limit)
        {
            await using var db = CreateContext();
            var free = await db.SubscriptionPlans.SingleAsync(item => item.Code == "Free");
            var entitlement = await db.PlanEntitlements.SingleAsync(item =>
                item.SubscriptionPlanID == free.SubscriptionPlanID && item.FeatureCode == featureCode);
            entitlement.UsageLimit = limit;
            await db.SaveChangesAsync();
        }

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
                EndDate = BeirutToday.AddDays(20),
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

        private static Task AddUserRowsAsync(ApplicationDbContext db, Guid userId)
        {
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "Plan Tester",
                Email = $"{userId:N}@example.test",
                Role = "User",
                CreatedAt = ClockNow.UtcDateTime
            });
            db.UserProfiles.Add(new UserProfile
            {
                UserID = userId,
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
            return Task.CompletedTask;
        }
    }
}
