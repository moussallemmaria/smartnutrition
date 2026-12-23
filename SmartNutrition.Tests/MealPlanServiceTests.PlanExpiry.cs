using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Profiles;
using Xunit;

namespace SmartNutrition.Tests;

// FR-082 plan expiry on the in-memory fixture. Times move forward a minute per step, as on a device:
// plan and first assessment at ClockNow, goal change +1 min, recalculation +2 min, later steps after that.
// The in-memory provider has no real transactions or row locks, so rollback and concurrent exactly-once
// behaviour are NOT proven here; that needs the approved PostgreSQL check.
public partial class MealPlanServiceTests
{
    private static readonly DateTimeOffset GoalChangedAt = ClockNow.AddMinutes(1);
    private static readonly DateTimeOffset RecalculatedAt = ClockNow.AddMinutes(2);

    private static NutritionAssessmentService AssessmentsAt(TestDatabase database, DateTimeOffset at) =>
        new(database, new FixedTimeProvider(at), new NutritionCalculator());

    private static async Task<(TestDatabase Database, Guid PlanId)> ActivePlanAsync()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var plan = await database.CreateService().GenerateAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, plan.Outcome);
        return (database, plan.Value!.PlanId);
    }

    private static Task ChangeGoalAsync(TestDatabase database, string goal = "GainWeight") =>
        new ProfileService(database, new FixedTimeProvider(GoalChangedAt))
            .SaveAsync(database.UserId, null, GoalRequest(goal), CancellationToken.None);

    private static async Task<MealPlan> PlanAsync(TestDatabase database, Guid planId)
    {
        await using var db = database.CreateContext();
        return await db.MealPlans.AsNoTracking().SingleAsync(item => item.PlanID == planId);
    }

    [Fact]
    public async Task FR082_editing_the_goal_alone_keeps_the_plan_active()
    {
        var (database, planId) = await ActivePlanAsync();

        await ChangeGoalAsync(database);

        var plan = await PlanAsync(database, planId);
        Assert.Equal("Active", plan.Status);
        Assert.Null(plan.ExpiredAt);
        Assert.Null(plan.ExpiredOn);
        Assert.Null(plan.ExpiredByAssessmentID);
    }

    [Fact]
    public async Task FR082_recalculation_after_a_goal_change_expires_the_plan_once_and_keeps_its_history()
    {
        var (database, planId) = await ActivePlanAsync();
        var original = await PlanAsync(database, planId);
        int days, slots, water;
        await using (var db = database.CreateContext())
        {
            days = await db.PlanDays.CountAsync(item => item.PlanID == planId);
            slots = await db.MealSlots.CountAsync(slot => db.PlanDays.Any(day => day.PlanDayID == slot.PlanDayID && day.PlanID == planId));
            water = await db.ScheduledWaterIntakes.CountAsync(row => db.PlanDays.Any(day => day.PlanDayID == row.PlanDayID && day.PlanID == planId));
        }

        await ChangeGoalAsync(database);
        var recalculated = await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        Assert.Equal(NutritionAssessmentOutcome.Success, recalculated.Outcome);
        var notice = recalculated.Value!.ExpiredPlan;
        Assert.NotNull(notice);
        Assert.Equal(planId, notice!.PlanId);
        Assert.Equal(MealPlanExpiry.TargetsChangedMessage, notice.Message);
        var expired = await PlanAsync(database, planId);
        Assert.Equal("Expired", expired.Status);
        Assert.Equal(RecalculatedAt.UtcDateTime, expired.ExpiredAt);
        Assert.Equal(BeirutToday, expired.ExpiredOn);
        Assert.Equal(recalculated.Value.AssessmentId, expired.ExpiredByAssessmentID);
        // History is kept: original assessment, dates, days, slots and water occasions.
        Assert.Equal(original.AssessmentID, expired.AssessmentID);
        Assert.Equal((original.StartDate, original.EndDate), (expired.StartDate, expired.EndDate));
        await using (var db = database.CreateContext())
        {
            Assert.Equal(days, await db.PlanDays.CountAsync(item => item.PlanID == planId));
            Assert.Equal(slots, await db.MealSlots.CountAsync(slot => db.PlanDays.Any(day => day.PlanDayID == slot.PlanDayID && day.PlanID == planId)));
            Assert.Equal(water, await db.ScheduledWaterIntakes.CountAsync(row => db.PlanDays.Any(day => day.PlanDayID == row.PlanDayID && day.PlanID == planId)));
        }

        // Readiness keeps the state for Home and the plan screen until a replacement exists.
        var readiness = await AssessmentsAt(database, RecalculatedAt).GetReadinessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(planId, readiness.Value!.ExpiredPlan?.PlanId);

        // A second recalculation neither expires again nor notifies again (sequential; not a concurrency proof).
        var again = await AssessmentsAt(database, RecalculatedAt.AddMinutes(1)).CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        Assert.Equal(NutritionAssessmentOutcome.Success, again.Outcome);
        Assert.Null(again.Value!.ExpiredPlan);
        var still = await PlanAsync(database, planId);
        Assert.Equal((expired.Status, expired.ExpiredAt, expired.ExpiredByAssessmentID), (still.Status, still.ExpiredAt, still.ExpiredByAssessmentID));
    }

    [Fact]
    public async Task FR082_a_failed_recalculation_leaves_the_plan_active()
    {
        var (database, planId) = await ActivePlanAsync();
        await ChangeGoalAsync(database);
        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.WeightKg = null; // incomplete profile: calculation is refused before any write
            await db.SaveChangesAsync();
        }

        var result = await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        Assert.NotEqual(NutritionAssessmentOutcome.Success, result.Outcome);
        var plan = await PlanAsync(database, planId);
        Assert.Equal("Active", plan.Status);
        Assert.Null(plan.ExpiredAt);
        await using var read = database.CreateContext();
        Assert.Equal(1, await read.NutritionAssessments.CountAsync(item => item.UserID == database.UserId));
    }

    [Fact]
    public async Task FR082_recalculation_without_a_goal_change_keeps_the_plan_and_the_FR045_water_sync()
    {
        var (database, planId) = await ActivePlanAsync();
        await using (var db = database.CreateContext())
        {
            var profile = await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId);
            profile.WeightKg = 80m; // weight-only change, no GoalChanges row
            await db.SaveChangesAsync();
        }

        var result = await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        Assert.Equal(NutritionAssessmentOutcome.Success, result.Outcome);
        Assert.Null(result.Value!.ExpiredPlan);
        Assert.Equal("Active", (await PlanAsync(database, planId)).Status);
        await using var read = database.CreateContext();
        var today = await read.PlanDays.SingleAsync(day => day.PlanID == planId && day.PlanDate == BeirutToday);
        Assert.Equal(result.Value.WaterTargetMl, today.WaterTargetMl);
    }

    [Fact]
    public async Task FR082_an_expired_plan_is_read_only_for_meals_and_water()
    {
        var (database, planId) = await ActivePlanAsync();
        Guid slotId, dayId, waterId;
        await using (var db = database.CreateContext())
        {
            var day = await db.PlanDays.SingleAsync(item => item.PlanID == planId && item.PlanDate == BeirutToday);
            dayId = day.PlanDayID;
            slotId = (await db.MealSlots.FirstAsync(slot => slot.PlanDayID == dayId)).SlotID;
            waterId = (await db.ScheduledWaterIntakes.FirstAsync(row => row.PlanDayID == dayId)).ScheduledWaterID;
        }

        await ChangeGoalAsync(database);
        await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        // Offline sync replays use these same endpoints, so they are refused the same way.
        var service = database.CreateService(RecalculatedAt);
        var meal = await service.SetSlotStatusAsync(database.UserId, slotId, "Completed", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, meal.Outcome);
        Assert.Equal(MealPlanService.ExpiredPlanReadOnlyMessage, meal.Message);
        var drink = await service.SetWaterIntakeStatusAsync(database.UserId, dayId, waterId, "Completed", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, drink.Outcome);
        await using var read = database.CreateContext();
        Assert.Equal("Planned", (await read.MealSlots.SingleAsync(slot => slot.SlotID == slotId)).Status);
        Assert.Equal("Planned", (await read.ScheduledWaterIntakes.SingleAsync(row => row.ScheduledWaterID == waterId)).Status);
    }

    [Fact]
    public async Task FR082_replacement_starts_today_from_the_new_assessment_and_is_not_blocked_by_the_expired_plan()
    {
        var (database, planId) = await ActivePlanAsync();
        await ChangeGoalAsync(database);
        var recalculated = await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        var replacement = await database.CreateService(RecalculatedAt).GenerateAsync(database.UserId, 7, CancellationToken.None);

        Assert.True(replacement.Outcome == MealPlanOutcome.Success, replacement.Message);
        Assert.Equal(BeirutToday, replacement.Value!.StartDate);
        await using var db = database.CreateContext();
        var stored = await db.MealPlans.SingleAsync(item => item.PlanID == replacement.Value.PlanId);
        Assert.Equal(recalculated.Value!.AssessmentId, stored.AssessmentID);
        Assert.Equal("Expired", (await db.MealPlans.SingleAsync(item => item.PlanID == planId)).Status);
        var readiness = await AssessmentsAt(database, RecalculatedAt).GetReadinessAsync(database.UserId, CancellationToken.None);
        Assert.Null(readiness.Value!.ExpiredPlan);
    }

    [Fact]
    public async Task FR082_replacement_starts_tomorrow_when_meals_were_logged_on_the_expiry_day()
    {
        var (database, planId) = await ActivePlanAsync();
        Guid slotId;
        await using (var db = database.CreateContext())
        {
            var day = await db.PlanDays.SingleAsync(item => item.PlanID == planId && item.PlanDate == BeirutToday);
            slotId = (await db.MealSlots.FirstAsync(slot => slot.PlanDayID == day.PlanDayID)).SlotID;
        }

        var logged = await database.CreateService().SetSlotStatusAsync(database.UserId, slotId, "Skipped", CancellationToken.None);
        Assert.True(logged.Outcome == MealPlanOutcome.Success, logged.Message);
        await ChangeGoalAsync(database);
        await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        var service = database.CreateService(RecalculatedAt);
        var replacement = await service.GenerateAsync(database.UserId, 7, CancellationToken.None);

        Assert.True(replacement.Outcome == MealPlanOutcome.Success, replacement.Message);
        Assert.Equal(BeirutToday.AddDays(1), replacement.Value!.StartDate);
        // Today's logged meal stays on the expired plan, and the replacement is still "your plan" today.
        await using (var db = database.CreateContext())
        {
            Assert.Equal("Skipped", (await db.MealSlots.SingleAsync(slot => slot.SlotID == slotId)).Status);
        }

        var current = await service.GetCurrentAsync(database.UserId, CancellationToken.None);
        Assert.Equal(replacement.Value.PlanId, current.Value?.PlanId);
        var second = await service.GenerateAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, second.Outcome);
    }

    [Fact]
    public async Task FR082_expired_future_days_are_not_counted_as_missed_meals()
    {
        var (database, planId) = await ActivePlanAsync();
        await ChangeGoalAsync(database);
        await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        // Three days later, with no replacement: none of the expired plan's days from the expiry day on count.
        var later = ClockNow.AddDays(3);
        var analytics = await new ProgressAnalyticsService(database, new FixedTimeProvider(later), PassthroughPlanAccessLoader.Instance)
            .GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, analytics.Outcome);
        Assert.Equal(0, analytics.Value!.Basic.MealAdherence.TotalSlots);
        Assert.Equal("Expired", (await PlanAsync(database, planId)).Status);
    }

    [Fact]
    public async Task FR082_an_expired_plan_never_opens_the_adaptive_period_review()
    {
        var (database, planId) = await ActivePlanAsync();
        await ChangeGoalAsync(database);
        await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        // After the plan's original end date: an Active plan would now be completed and reviewed (FR-052/053).
        var afterEnd = ClockNow.AddDays(10);
        var clock = new FixedTimeProvider(afterEnd);
        var assessments = new NutritionAssessmentService(database, clock, new NutritionCalculator());
        var adaptive = new AdaptiveMealPlanService(
            database,
            assessments,
            new MealPlanService(database, assessments, clock, PassthroughPlanAccessLoader.Instance),
            clock,
            PassthroughPlanAccessLoader.Instance);

        var review = await adaptive.GetReviewStatusAsync(database.UserId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, review.Outcome);
        Assert.False(review.Value!.ReviewRequired);
        await using var db = database.CreateContext();
        Assert.Equal("Expired", (await db.MealPlans.SingleAsync(item => item.PlanID == planId)).Status);
        Assert.False(await db.PlanQuestionnaires.AnyAsync(item => item.PreviousPlanID == planId));
    }

    [Fact]
    public async Task FR082_a_goal_changed_and_changed_back_before_recalculation_keeps_the_plan_active()
    {
        var (database, planId) = await ActivePlanAsync();
        await ChangeGoalAsync(database, "GainWeight");
        await new ProfileService(database, new FixedTimeProvider(GoalChangedAt.AddSeconds(30)))
            .SaveAsync(database.UserId, null, GoalRequest("LoseWeight"), CancellationToken.None);

        var result = await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        Assert.Equal(NutritionAssessmentOutcome.Success, result.Outcome);
        Assert.Null(result.Value!.ExpiredPlan);
        var plan = await PlanAsync(database, planId);
        Assert.Equal("Active", plan.Status);
        Assert.Null(plan.ExpiredAt);
        await using var db = database.CreateContext();
        Assert.Equal(2, await db.GoalChanges.CountAsync(item => item.UserID == database.UserId));
    }

    [Fact]
    public async Task FR082_two_goal_changes_ending_on_a_new_goal_still_expire_the_plan()
    {
        var (database, planId) = await ActivePlanAsync();
        await ChangeGoalAsync(database, "GainWeight");
        await new ProfileService(database, new FixedTimeProvider(GoalChangedAt.AddSeconds(30)))
            .SaveAsync(database.UserId, null, GoalRequest("MaintainWeight"), CancellationToken.None);

        var result = await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        Assert.Equal(planId, result.Value!.ExpiredPlan?.PlanId);
        Assert.Equal("Expired", (await PlanAsync(database, planId)).Status);
    }

    [Theory]
    [InlineData("LoseWeight", "LoseWeight", false)]
    [InlineData("LoseWeight", "GainWeight", true)]
    [InlineData(null, "LoseWeight", true)]
    public void FR082_goal_comparison_never_invents_a_missing_previous_goal(string? planGoal, string currentGoal, bool differs)
    {
        Assert.Equal(differs, MealPlanExpiry.GoalDiffers(planGoal, currentGoal));
    }

    [Fact]
    public async Task FR082_weekly_report_skips_an_expired_plans_days_but_counts_an_active_plan()
    {
        // Control: the same plan left Active counts its missed slots in the week report.
        var (active, _) = await ActivePlanAsync();
        await active.AddSubscriptionAsync("Premium");
        var (expired, _) = await ActivePlanAsync();
        await expired.AddSubscriptionAsync("Premium");
        await ChangeGoalAsync(expired);
        await AssessmentsAt(expired, RecalculatedAt).CalculateAndPersistAsync(expired.UserId, CancellationToken.None);

        var later = ClockNow.AddDays(10);
        var activeReport = await new WeeklyNutritionReportService(active, new FixedTimeProvider(later), PassthroughPlanAccessLoader.Instance)
            .GetOrGenerateReportAsync(active.UserId, null, CancellationToken.None);
        var expiredReport = await new WeeklyNutritionReportService(expired, new FixedTimeProvider(later), PassthroughPlanAccessLoader.Instance)
            .GetOrGenerateReportAsync(expired.UserId, null, CancellationToken.None);

        Assert.True(activeReport.Outcome == MealPlanOutcome.Success, activeReport.Message);
        Assert.True(expiredReport.Outcome == MealPlanOutcome.Success, expiredReport.Message);
        Assert.True(activeReport.Value!.MealAdherence.TotalSlots > 0);
        Assert.Equal(0, expiredReport.Value!.MealAdherence.TotalSlots);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(14)]
    public async Task FR082_an_expired_plan_overlapping_the_dates_never_blocks_the_replacement(int days)
    {
        var (database, planId) = await ActivePlanAsync();
        await ChangeGoalAsync(database);
        var recalculated = await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        int slotsBefore;
        await using (var db = database.CreateContext())
        {
            slotsBefore = await db.MealSlots.CountAsync(slot => db.PlanDays.Any(day => day.PlanDayID == slot.PlanDayID && day.PlanID == planId));
        }

        var replacement = await database.CreateService(RecalculatedAt).GenerateAsync(database.UserId, days, CancellationToken.None);

        Assert.True(replacement.Outcome == MealPlanOutcome.Success, replacement.Message);
        Assert.Equal((BeirutToday, BeirutToday.AddDays(days - 1)), (replacement.Value!.StartDate, replacement.Value.EndDate));
        await using var read = database.CreateContext();
        Assert.Equal(recalculated.Value!.AssessmentId, (await read.MealPlans.SingleAsync(item => item.PlanID == replacement.Value.PlanId)).AssessmentID);
        var expired = await read.MealPlans.SingleAsync(item => item.PlanID == planId);
        Assert.Equal("Expired", expired.Status);
        Assert.Equal(slotsBefore, await read.MealSlots.CountAsync(slot => read.PlanDays.Any(day => day.PlanDayID == slot.PlanDayID && day.PlanID == planId)));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(14)]
    public async Task FR082_an_active_plan_overlapping_the_dates_still_blocks_generation(int days)
    {
        // The live failure: the replacement was saved, then a second request for the same dates met it.
        var (database, _) = await ActivePlanAsync();
        await ChangeGoalAsync(database);
        await AssessmentsAt(database, RecalculatedAt).CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        var service = database.CreateService(RecalculatedAt);
        Assert.Equal(MealPlanOutcome.Success, (await service.GenerateAsync(database.UserId, 7, CancellationToken.None)).Outcome);

        var second = await service.GenerateAsync(database.UserId, days, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Conflict, second.Outcome);
        Assert.Equal("You already have a meal plan for these dates.", second.Message);
        await using var db = database.CreateContext();
        Assert.Equal(1, await db.MealPlans.CountAsync(item => item.UserID == database.UserId && item.Status == "Active"));
    }

    [Fact]
    public async Task FR082_a_completed_plan_follows_the_existing_rule_and_does_not_block()
    {
        var (database, planId) = await ActivePlanAsync();
        await using (var db = database.CreateContext())
        {
            (await db.MealPlans.SingleAsync(item => item.PlanID == planId)).Status = "Completed";
            await db.SaveChangesAsync();
        }

        var next = await database.CreateService().GenerateAsync(database.UserId, 3, CancellationToken.None);

        Assert.True(next.Outcome == MealPlanOutcome.Success, next.Message);
    }
}
