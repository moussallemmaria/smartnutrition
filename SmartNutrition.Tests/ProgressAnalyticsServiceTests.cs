using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-029 Progress Analytics + FR-049 Progress Tracking.
public partial class ProgressAnalyticsServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-20T10:00:00Z");
    private static readonly DateOnly BeirutToday = new(2026, 11, 20);

    [Fact]
    public async Task Free_access_is_Basic_and_Premium_is_Detailed()
    {
        var free = await TestDb.CreateAsync();
        var freeAccess = await free.CreateService(Now).GetAccessAsync(free.UserId, CancellationToken.None);
        Assert.Equal("Basic", freeAccess.Value!.AccessMode);
        Assert.False(freeAccess.Value.IsDetailed);

        var premium = await TestDb.CreateAsync();
        await premium.AddSubscriptionAsync("Premium");
        var premiumAccess = await premium.CreateService(Now).GetAccessAsync(premium.UserId, CancellationToken.None);
        Assert.Equal("Detailed", premiumAccess.Value!.AccessMode);
        Assert.True(premiumAccess.Value.IsDetailed);
    }

    [Fact]
    public async Task Free_basic_returns_snapshot_without_detailed_section()
    {
        var database = await TestDb.CreateAsync();
        await database.AddProgressAsync(BeirutToday.AddDays(-3), 72m);
        var result = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.False(result.Value!.Access.IsDetailed);
        Assert.Null(result.Value.Detailed);
        Assert.Equal(72m, result.Value.Basic.LatestWeightKg);
        Assert.Equal("progress", result.Value.Basic.WeightSource);
        Assert.NotNull(result.Value.UpgradePrompt);
        Assert.True(result.Value.Basic.TrackingCounts.ProgressRecordCount >= 1);
    }

    [Fact]
    public async Task Premium_detailed_includes_nutrition_activity_adherence_and_goal()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.AddProgressAsync(BeirutToday.AddDays(-6), 74m);
        await database.AddProgressAsync(BeirutToday.AddDays(-1), 72m, ("Waist", 82m));
        await database.AddFoodLogAsync(BeirutToday.AddDays(-1), 500m, 40m, 30m, 10m);
        await database.AddWaterLogAsync(BeirutToday.AddDays(-1), 500);
        await database.AddActivityAsync(BeirutToday.AddDays(-1), "Cardio", 40, 5000);
        await database.AddPlanSlotsAsync(BeirutToday.AddDays(-1), ("Breakfast", "Completed"), ("Lunch", "Skipped"), ("Dinner", "Planned"));

        var result = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.True(result.Value!.Access.IsDetailed);
        Assert.NotNull(result.Value.Detailed);
        Assert.Equal(2, result.Value.Detailed!.WeightHistory.Count);
        Assert.Single(result.Value.Detailed.Measurements);
        Assert.Equal(500m, result.Value.Detailed.Nutrition.TotalCalories);
        Assert.Equal(500, result.Value.Detailed.Water.TotalMl);
        Assert.Equal(1, result.Value.Detailed.Activity.WorkoutCount);
        Assert.Equal(1, result.Value.Detailed.MealAdherence.CompletedSlots);
        Assert.Equal(1, result.Value.Detailed.MealAdherence.SkippedSlots);
        Assert.True(result.Value.Detailed.GoalProgress.HasEnoughData);
        Assert.Equal(-2m, result.Value.Detailed.GoalProgress.WeightChangeKg);
    }

    [Fact]
    public async Task Plan_food_logs_count_in_nutrition_only_after_slot_is_completed()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        var slotId = await database.AddPlanSlotWithFoodLogAsync(
            BeirutToday.AddDays(-1),
            "Breakfast",
            "Planned",
            calories: 450m,
            protein: 30m,
            carbs: 40m,
            fat: 12m);

        var before = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, before.Outcome);
        Assert.Null(before.Value!.Detailed!.Nutrition.TotalCalories);

        await using (var db = database.CreateContext())
        {
            var slot = await db.MealSlots.SingleAsync(item => item.SlotID == slotId);
            slot.Status = "Completed";
            await db.SaveChangesAsync();
        }

        var after = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, after.Outcome);
        Assert.Equal(450m, after.Value!.Detailed!.Nutrition.TotalCalories);
        Assert.Equal(1, after.Value.Detailed.MealAdherence.CompletedSlots);
    }

    [Fact]
    public async Task Missing_tracking_data_returns_empty_notes_without_fabricating_values()
    {
        var database = await TestDb.CreateAsync();
        var result = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        // Profile weight may still appear as a basic snapshot source; tracking logs stay empty.
        Assert.Equal("profile", result.Value!.Basic.WeightSource);
        Assert.Equal(0, result.Value.Basic.TrackingCounts.FoodLogCount);
        Assert.Equal(0, result.Value.Basic.TrackingCounts.WaterLogCount);
        Assert.Equal(0, result.Value.Basic.TrackingCounts.ActivityLogCount);
        Assert.Equal(0, result.Value.Basic.MealAdherence.TotalSlots);
        Assert.Null(result.Value.Detailed);
        Assert.Contains(result.Value.Basic.Notes, note => note.Contains("No meal-plan slots", StringComparison.OrdinalIgnoreCase)
            || note.Contains("tracking", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Window_days_are_clamped_and_unknown_user_is_NotFound()
    {
        var database = await TestDb.CreateAsync();
        var clamped = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 999, CancellationToken.None);
        Assert.Equal(ProgressAnalyticsService.MaxWindowDays, clamped.Value!.WindowDays);

        var missing = await database.CreateService(Now).GetAnalyticsAsync(Guid.NewGuid(), 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, missing.Outcome);
    }

    [Fact]
    public async Task Expired_Premium_falls_back_to_Basic()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.SetSubscriptionStatusAsync("Expired", BeirutToday.AddDays(-1));
        var access = await database.CreateService(Now).GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal("Basic", access.Value!.AccessMode);
        Assert.False(access.Value.IsDetailed);
    }

    [Fact]
    public async Task Incomplete_food_log_nutrition_is_flagged_not_invented()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.AddFoodLogAsync(BeirutToday, calories: null, protein: null, carbs: null, fat: null);
        var result = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);
        Assert.True(result.Value!.Detailed!.Nutrition.HasIncompleteNutritionData);
        Assert.Null(result.Value.Detailed.Nutrition.TotalCalories);
        Assert.True(result.Value.Tracking.Nutrition.HasIncompleteNutritionData);
    }

    [Fact]
    public async Task FR049_Free_tracking_includes_weight_steps_workouts_without_Detailed()
    {
        var database = await TestDb.CreateAsync();
        await database.AddProgressAsync(BeirutToday.AddDays(-2), 71m, ("Waist", 80m));
        await database.AddActivityAsync(BeirutToday.AddDays(-1), "Steps", null, 4200, source: "Phone");
        await database.AddActivityAsync(BeirutToday.AddDays(-1), "Cardio", 30, steps: null, source: "Manual");
        await database.AddActivityAsync(BeirutToday.AddDays(-1), "Legs", null, steps: null, source: "Manual");

        var result = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Null(result.Value!.Detailed);
        Assert.NotNull(result.Value.Tracking);
        Assert.Single(result.Value.Tracking.WeightHistory);
        Assert.Single(result.Value.Tracking.Measurements);
        Assert.Equal(4200, result.Value.Tracking.Activity.TotalSteps);
        Assert.Equal(1, result.Value.Tracking.Activity.StepDayCount);
        Assert.Equal(2, result.Value.Tracking.Activity.WorkoutCount);
        Assert.Equal(7, result.Value.WindowDays);
        Assert.Contains(7, result.Value.SupportedWindowDays);
        Assert.Contains(30, result.Value.SupportedWindowDays);
        Assert.Contains(90, result.Value.SupportedWindowDays);
    }

    [Fact]
    public async Task FR049_steps_are_not_counted_as_workouts_and_workout_steps_do_not_inflate_totals()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.AddActivityAsync(BeirutToday, "Steps", null, 1000, source: "Phone");
        await database.AddActivityAsync(BeirutToday, "Cardio", 20, steps: 9999, source: "Manual");

        var result = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(1000, result.Value!.Tracking.Activity.TotalSteps);
        Assert.Equal(1, result.Value.Tracking.Activity.WorkoutCount);
        Assert.Single(result.Value.Tracking.Activity.RecentSteps);
        Assert.Single(result.Value.Tracking.Activity.RecentWorkouts);
    }

    [Fact]
    public async Task FR049_water_by_day_uses_plan_targets_and_empty_is_explicit()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.AddPlanDayWithWaterTargetAsync(BeirutToday.AddDays(-1), 2500);
        await database.AddWaterLogAsync(BeirutToday.AddDays(-1), 500);

        var withData = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);
        Assert.False(withData.Value!.Tracking.Water.IsEmpty);
        Assert.Equal(500, withData.Value.Tracking.Water.TotalMl);
        var day = Assert.Single(withData.Value.Tracking.WaterByDay);
        Assert.Equal(BeirutToday.AddDays(-1), day.Date);
        Assert.Equal(500, day.ConsumedMl);
        Assert.Equal(2500, day.TargetMl);
        Assert.Equal(2000, day.RemainingMl);

        var emptyDb = await TestDb.CreateAsync();
        var empty = await emptyDb.CreateService(Now).GetAnalyticsAsync(emptyDb.UserId, 7, CancellationToken.None);
        Assert.True(empty.Value!.Tracking.Water.IsEmpty);
        Assert.Empty(empty.Value.Tracking.WaterByDay);
    }

    [Fact]
    public async Task FR050_nutrition_by_day_uses_countable_logs_without_fabricating_missing_macros()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.AddFoodLogAsync(BeirutToday.AddDays(-1), 355m, 20m, 40m, 10m);
        await database.AddFoodLogAsync(BeirutToday, calories: null, protein: null, carbs: null, fat: null);

        var result = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(2, result.Value!.Tracking.NutritionByDay.Count);
        var earlier = Assert.Single(result.Value.Tracking.NutritionByDay, item => item.Date == BeirutToday.AddDays(-1));
        Assert.Equal(355m, earlier.Calories);
        Assert.Equal(20m, earlier.ProteinG);
        var today = Assert.Single(result.Value.Tracking.NutritionByDay, item => item.Date == BeirutToday);
        Assert.Null(today.Calories);
        Assert.Null(today.ProteinG);
        Assert.True(today.FoodLogCount >= 1);
    }

    [Fact]
    public async Task FR049_isolates_users_and_supports_30_day_window()
    {
        var owner = await TestDb.CreateAsync();
        var other = await TestDb.CreateAsync();
        await owner.AddProgressAsync(BeirutToday.AddDays(-10), 69m);
        await other.AddProgressAsync(BeirutToday.AddDays(-10), 99m);
        await owner.AddActivityAsync(BeirutToday.AddDays(-10), "Steps", null, 111, source: "Phone");

        var narrow = await owner.CreateService(Now).GetAnalyticsAsync(owner.UserId, 7, CancellationToken.None);
        Assert.DoesNotContain(narrow.Value!.Tracking.WeightHistory, item => item.WeightKg == 99m);
        Assert.Empty(narrow.Value.Tracking.Activity.RecentSteps);

        var wide = await owner.CreateService(Now).GetAnalyticsAsync(owner.UserId, 30, CancellationToken.None);
        Assert.Equal(30, wide.Value!.WindowDays);
        Assert.Contains(wide.Value.Tracking.WeightHistory, item => item.WeightKg == 69m);
        Assert.Equal(111, wide.Value.Tracking.Activity.TotalSteps);
        Assert.DoesNotContain(wide.Value.Tracking.WeightHistory, item => item.WeightKg == 99m);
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
                    FullName = "Progress Tester",
                    Email = $"{database.UserId:N}@example.test",
                    Role = "User",
                    CreatedAt = Now.UtcDateTime
                });
                db.UserProfiles.Add(new UserProfile
                {
                    UserID = database.UserId,
                    DateOfBirth = new DateOnly(1995, 4, 1),
                    Gender = "Female",
                    HeightCm = 165m,
                    WeightKg = 70m,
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

        public ProgressAnalyticsService CreateService(DateTimeOffset now) =>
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

        public async Task AddProgressAsync(DateOnly recordedOn, decimal weightKg, params (string Name, decimal Cm)[] measurements)
        {
            await using var db = CreateContext();
            var id = Guid.NewGuid();
            db.ProgressRecords.Add(new ProgressRecord
            {
                ProgressID = id,
                UserID = UserId,
                RecordedOn = recordedOn,
                WeightKg = weightKg,
            });
            foreach (var measurement in measurements)
            {
                db.ProgressMeasurements.Add(new ProgressMeasurement
                {
                    MeasurementID = Guid.NewGuid(),
                    ProgressID = id,
                    MeasurementName = measurement.Name,
                    ValueCm = measurement.Cm,
                });
            }

            await db.SaveChangesAsync();
        }

        public async Task AddFoodLogAsync(DateOnly day, decimal? calories, decimal? protein, decimal? carbs, decimal? fat)
        {
            await using var db = CreateContext();
            db.FoodLogs.Add(new FoodLog
            {
                FoodLogID = Guid.NewGuid(),
                UserID = UserId,
                ConsumedAt = day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
                QuantityGrams = 200m,
                EstimatedCalories = calories,
                ProteinG = protein,
                CarbsG = carbs,
                FatG = fat,
                Source = "Manual",
                ConfirmedByUser = true,
            });
            await db.SaveChangesAsync();
        }

        public async Task AddWaterLogAsync(DateOnly day, int amountMl)
        {
            await using var db = CreateContext();
            db.WaterLogs.Add(new WaterLog
            {
                WaterLogID = Guid.NewGuid(),
                UserID = UserId,
                ConsumedAt = day.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc),
                AmountMl = amountMl,
            });
            await db.SaveChangesAsync();
        }

        public async Task AddActivityAsync(
            DateOnly day,
            string type,
            int? minutes,
            int? steps,
            string source = "Manual")
        {
            await using var db = CreateContext();
            db.ActivityLogs.Add(new ActivityLog
            {
                ActivityID = Guid.NewGuid(),
                UserID = UserId,
                ActivityDate = day,
                ActivityType = type,
                Source = source,
                DurationMinutes = minutes,
                Steps = steps,
            });
            await db.SaveChangesAsync();
        }

        public async Task AddPlanDayWithWaterTargetAsync(DateOnly day, int waterTargetMl)
        {
            await using var db = CreateContext();
            var assessmentId = await db.NutritionAssessments
                .Where(item => item.UserID == UserId)
                .Select(item => item.AssessmentID)
                .SingleAsync();
            var planId = Guid.NewGuid();
            db.MealPlans.Add(new MealPlan
            {
                PlanID = planId,
                UserID = UserId,
                AssessmentID = assessmentId,
                StartDate = day,
                EndDate = day,
                Status = "Active",
            });
            db.PlanDays.Add(new PlanDay
            {
                PlanDayID = Guid.NewGuid(),
                PlanID = planId,
                PlanDate = day,
                WaterTargetMl = waterTargetMl,
            });
            await db.SaveChangesAsync();
        }

        public async Task AddPlanSlotsAsync(DateOnly day, params (string SlotType, string Status)[] slots)
        {
            await using var db = CreateContext();
            var assessmentId = await db.NutritionAssessments
                .Where(item => item.UserID == UserId)
                .Select(item => item.AssessmentID)
                .SingleAsync();
            var planId = Guid.NewGuid();
            var dayId = Guid.NewGuid();
            db.MealPlans.Add(new MealPlan
            {
                PlanID = planId,
                UserID = UserId,
                AssessmentID = assessmentId,
                StartDate = day,
                EndDate = day,
                Status = "Active",
            });
            db.PlanDays.Add(new PlanDay
            {
                PlanDayID = dayId,
                PlanID = planId,
                PlanDate = day,
            });
            foreach (var slot in slots)
            {
                db.MealSlots.Add(new MealSlot
                {
                    SlotID = Guid.NewGuid(),
                    PlanDayID = dayId,
                    SlotType = slot.SlotType,
                    Status = slot.Status,
                });
            }

            await db.SaveChangesAsync();
        }

        public async Task<Guid> AddPlanSlotWithFoodLogAsync(
            DateOnly day,
            string slotType,
            string status,
            decimal calories,
            decimal protein,
            decimal carbs,
            decimal fat)
        {
            await using var db = CreateContext();
            var assessmentId = await db.NutritionAssessments
                .Where(item => item.UserID == UserId)
                .Select(item => item.AssessmentID)
                .SingleAsync();
            var planId = Guid.NewGuid();
            var dayId = Guid.NewGuid();
            var slotId = Guid.NewGuid();
            db.MealPlans.Add(new MealPlan
            {
                PlanID = planId,
                UserID = UserId,
                AssessmentID = assessmentId,
                StartDate = day,
                EndDate = day,
                Status = "Active",
            });
            db.PlanDays.Add(new PlanDay
            {
                PlanDayID = dayId,
                PlanID = planId,
                PlanDate = day,
            });
            db.MealSlots.Add(new MealSlot
            {
                SlotID = slotId,
                PlanDayID = dayId,
                SlotType = slotType,
                Status = status,
            });
            db.FoodLogs.Add(new FoodLog
            {
                FoodLogID = Guid.NewGuid(),
                UserID = UserId,
                MealSlotID = slotId,
                ConsumedAt = day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
                QuantityGrams = 200m,
                EstimatedCalories = calories,
                ProteinG = protein,
                CarbsG = carbs,
                FatG = fat,
                Source = "Plan",
                ConfirmedByUser = true,
            });
            await db.SaveChangesAsync();
            return slotId;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }
}
