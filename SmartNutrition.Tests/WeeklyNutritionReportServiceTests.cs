using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-030 Weekly Nutrition Report: Premium Included; Free Unavailable.
// Synthetic fixtures only — clearly labeled as test data.
public class WeeklyNutritionReportServiceTests
{
    // Local Beirut Friday 2026-11-20 → completed week is Mon 2026-11-09 … Sun 2026-11-15.
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-20T10:00:00Z");
    private static readonly DateOnly BeirutToday = new(2026, 11, 20);
    private static readonly DateOnly CompletedWeekStart = new(2026, 11, 9);
    private static readonly DateOnly CompletedWeekEnd = new(2026, 11, 15);

    [Fact]
    public void Completed_week_is_Monday_through_Sunday_before_today()
    {
        var (start, end) = WeeklyNutritionReportService.CompletedWeekContaining(BeirutToday);
        Assert.Equal(CompletedWeekStart, start);
        Assert.Equal(CompletedWeekEnd, end);
        Assert.Equal(DayOfWeek.Monday, start.DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, end.DayOfWeek);

        // On Monday, completed week is the previous Mon–Sun.
        var monday = new DateOnly(2026, 11, 16);
        var (monStart, monEnd) = WeeklyNutritionReportService.CompletedWeekContaining(monday);
        Assert.Equal(new DateOnly(2026, 11, 9), monStart);
        Assert.Equal(new DateOnly(2026, 11, 15), monEnd);
    }

    [Fact]
    public void ResolveWeekPeriod_rejects_non_Monday_and_incomplete_weeks()
    {
        var badDay = WeeklyNutritionReportService.ResolveWeekPeriod(BeirutToday, new DateOnly(2026, 11, 10));
        Assert.Contains("Monday", badDay.Error, StringComparison.OrdinalIgnoreCase);

        var currentWeekMonday = new DateOnly(2026, 11, 16);
        var incomplete = WeeklyNutritionReportService.ResolveWeekPeriod(BeirutToday, currentWeekMonday);
        Assert.Contains("completed", incomplete.Error, StringComparison.OrdinalIgnoreCase);

        var ok = WeeklyNutritionReportService.ResolveWeekPeriod(BeirutToday, CompletedWeekStart);
        Assert.Null(ok.Error);
        Assert.Equal(CompletedWeekStart, ok.WeekStart);
        Assert.Equal(CompletedWeekEnd, ok.WeekEnd);
    }

    [Fact]
    public async Task Free_access_is_Unavailable_and_Premium_is_Included()
    {
        var free = await TestDb.CreateAsync();
        var freeAccess = await free.CreateService(Now).GetAccessAsync(free.UserId, CancellationToken.None);
        Assert.Equal("Unavailable", freeAccess.Value!.AccessMode);
        Assert.False(freeAccess.Value.IsAvailable);

        var premium = await TestDb.CreateAsync();
        await premium.AddSubscriptionAsync("Premium");
        var premiumAccess = await premium.CreateService(Now).GetAccessAsync(premium.UserId, CancellationToken.None);
        Assert.Equal("Included", premiumAccess.Value!.AccessMode);
        Assert.True(premiumAccess.Value.IsAvailable);
    }

    [Fact]
    public async Task Free_user_cannot_generate_report()
    {
        var database = await TestDb.CreateAsync();
        var result = await database.CreateService(Now).GetOrGenerateReportAsync(database.UserId, null, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.SubscriptionRequired, result.Outcome);
    }

    [Fact]
    public async Task Premium_report_aggregates_nutrition_adherence_water_activity_and_progress()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.AddFoodLogAsync(new DateOnly(2026, 11, 10), 500m, 40m, 30m, 10m);
        await database.AddFoodLogAsync(new DateOnly(2026, 11, 12), 700m, 50m, 60m, 20m);
        await database.AddWaterLogAsync(new DateOnly(2026, 11, 10), 500);
        await database.AddWaterLogAsync(new DateOnly(2026, 11, 11), 700);
        await database.AddActivityAsync(new DateOnly(2026, 11, 11), "Cardio", 40, 4000);
        await database.AddPlanSlotsAsync(new DateOnly(2026, 11, 12), ("Breakfast", "Completed"), ("Lunch", "Skipped"), ("Dinner", "Planned"));
        await database.AddProgressAsync(new DateOnly(2026, 11, 9), 74m);
        await database.AddProgressAsync(new DateOnly(2026, 11, 14), 72.5m);

        var result = await database.CreateService(Now).GetOrGenerateReportAsync(database.UserId, null, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var report = result.Value!;
        Assert.Equal(CompletedWeekStart, report.WeekStartDate);
        Assert.Equal(CompletedWeekEnd, report.WeekEndDate);
        Assert.True(report.IsCompletedWeek);
        Assert.Equal(2, report.Nutrition.DaysWithFoodLogs);
        Assert.Equal(1200m, report.Nutrition.TotalCalories);
        Assert.Equal(600m, report.Nutrition.AverageCaloriesOnLoggedDays);
        Assert.Equal(1, report.MealAdherence.CompletedSlots);
        Assert.Equal(1, report.MealAdherence.SkippedSlots);
        Assert.Equal(1200, report.Water.TotalMl);
        Assert.Equal(1, report.Activity.WorkoutCount);
        Assert.Equal(4000, report.Activity.TotalSteps);
        Assert.Equal(-1.5m, report.Progress.WeightChangeKg);
        Assert.Equal(7, report.Days.Count);
        Assert.NotNull(report.ReportId);
        Assert.False(string.IsNullOrWhiteSpace(report.Summary));
    }

    [Fact]
    public async Task Empty_completed_week_does_not_fabricate_values()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        var result = await database.CreateService(Now).GetOrGenerateReportAsync(database.UserId, null, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Null(result.Value!.Nutrition.TotalCalories);
        Assert.Equal(0, result.Value.Nutrition.DaysWithFoodLogs);
        Assert.Null(result.Value.Nutrition.AverageCaloriesOnLoggedDays);
        Assert.Equal(0, result.Value.Water.TotalMl);
        Assert.Null(result.Value.Water.AverageMlOnLoggedDays);
        Assert.Equal(0, result.Value.MealAdherence.TotalSlots);
        Assert.Null(result.Value.Progress.WeightChangeKg);
        Assert.Contains(result.Value.Notes, note => note.Contains("No food logs", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Incomplete_nutrition_is_flagged_and_missing_days_are_not_zeroed()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.AddFoodLogAsync(new DateOnly(2026, 11, 10), calories: null, protein: null, carbs: null, fat: null);
        await database.AddFoodLogAsync(new DateOnly(2026, 11, 11), 400m, 20m, 40m, 10m);

        var result = await database.CreateService(Now).GetOrGenerateReportAsync(database.UserId, null, CancellationToken.None);
        Assert.True(result.Value!.Nutrition.HasIncompleteNutritionData);
        Assert.Equal(400m, result.Value.Nutrition.TotalCalories);
        Assert.Equal(2, result.Value.Nutrition.DaysWithFoodLogs);
        // Average uses days-with-logs (2), not fabricated zeros for other weekdays.
        Assert.Equal(200m, result.Value.Nutrition.AverageCaloriesOnLoggedDays);

        var emptyDay = result.Value.Days.Single(day => day.Date == new DateOnly(2026, 11, 13));
        Assert.False(emptyDay.HasFoodLogs);
        Assert.Null(emptyDay.Calories);
    }

    [Fact]
    public async Task Records_outside_week_are_excluded()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.AddFoodLogAsync(new DateOnly(2026, 11, 8), 999m, 10m, 10m, 10m); // before week
        await database.AddFoodLogAsync(new DateOnly(2026, 11, 16), 888m, 10m, 10m, 10m); // after week
        await database.AddFoodLogAsync(new DateOnly(2026, 11, 10), 100m, 5m, 5m, 5m);

        var result = await database.CreateService(Now).GetOrGenerateReportAsync(database.UserId, null, CancellationToken.None);
        Assert.Equal(100m, result.Value!.Nutrition.TotalCalories);
        Assert.Equal(1, result.Value.Nutrition.FoodLogCount);
    }

    [Fact]
    public async Task Duplicate_generate_upserts_single_report_row()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.AddFoodLogAsync(new DateOnly(2026, 11, 10), 300m, 20m, 20m, 10m);

        var first = await database.CreateService(Now).GetOrGenerateReportAsync(database.UserId, null, CancellationToken.None);
        var second = await database.CreateService(Now).GetOrGenerateReportAsync(database.UserId, null, CancellationToken.None);
        Assert.Equal(first.Value!.ReportId, second.Value!.ReportId);

        await using var db = database.CreateContext();
        var count = await db.WeeklyNutritionReports.CountAsync(item => item.UserID == database.UserId);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task List_and_cross_user_isolation()
    {
        var owner = await TestDb.CreateAsync();
        await owner.AddSubscriptionAsync("Premium");
        await owner.CreateService(Now).GetOrGenerateReportAsync(owner.UserId, null, CancellationToken.None);

        var other = await TestDb.CreateAsync();
        await other.AddSubscriptionAsync("Premium");
        var otherList = await other.CreateService(Now).ListReportsAsync(other.UserId, CancellationToken.None);
        Assert.Empty(otherList.Value!.Items);

        var ownerList = await owner.CreateService(Now).ListReportsAsync(owner.UserId, CancellationToken.None);
        Assert.Single(ownerList.Value!.Items);

        var missing = await owner.CreateService(Now).GetOrGenerateReportAsync(Guid.NewGuid(), null, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, missing.Outcome);
    }

    [Fact]
    public async Task Expired_Premium_falls_back_to_Unavailable()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.SetSubscriptionStatusAsync("Expired", BeirutToday.AddDays(-1));
        var access = await database.CreateService(Now).GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal("Unavailable", access.Value!.AccessMode);
        Assert.False(access.Value.IsAvailable);
    }

    [Fact]
    public async Task Invalid_weekStart_returns_InvalidRequest()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        var result = await database.CreateService(Now)
            .GetOrGenerateReportAsync(database.UserId, new DateOnly(2026, 11, 11), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, result.Outcome);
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
                    FullName = "Weekly Report Tester",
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

        public WeeklyNutritionReportService CreateService(DateTimeOffset now) =>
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

        public async Task AddProgressAsync(DateOnly recordedOn, decimal weightKg)
        {
            await using var db = CreateContext();
            db.ProgressRecords.Add(new ProgressRecord
            {
                ProgressID = Guid.NewGuid(),
                UserID = UserId,
                RecordedOn = recordedOn,
                WeightKg = weightKg,
            });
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

        public async Task AddActivityAsync(DateOnly day, string type, int minutes, int steps)
        {
            await using var db = CreateContext();
            db.ActivityLogs.Add(new ActivityLog
            {
                ActivityID = Guid.NewGuid(),
                UserID = UserId,
                ActivityDate = day,
                ActivityType = type,
                Source = "Manual",
                DurationMinutes = minutes,
                Steps = steps,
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

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }
}
