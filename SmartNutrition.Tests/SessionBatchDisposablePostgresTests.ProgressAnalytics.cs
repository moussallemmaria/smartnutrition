using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

public partial class SessionBatchDisposablePostgresTests
{
    private static readonly DateTimeOffset AnalyticsNow = DateTimeOffset.Parse("2026-12-20T21:30:00Z");

    private sealed class AnalyticsClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => AnalyticsNow;
    }

    /// <summary>The same rows in EF Core's in-memory provider, which runs the queries one after the other.</summary>
    private sealed class InMemoryCopy(DbContextOptions<ApplicationDbContext> options) : IUserDatabase
    {
        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(new ApplicationDbContext(options), _ => Task.CompletedTask));
    }

    [Fact]
    public async Task Progress_analytics_in_one_message_equals_the_separate_queries_and_the_trips_are_counted()
    {
        if (Local.TryCreate() is not { } local) return;
        await using var proxy = new TripCounter(local.Port);
        await using var database = local.User(port: proxy.Port, maxPoolSize: 1);
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        await using (var copy = new ApplicationDbContext(options))
        {
            await copy.Database.EnsureCreatedAsync();
        }

        ProgressAnalyticsService Service(IUserDatabase source) => new(source, new AnalyticsClock(), PassthroughPlanAccessLoader.Instance);
        var users = new List<(Guid Id, bool Premium)>();
        for (var seed = 1; seed <= 12; seed++)
        {
            var id = Guid.NewGuid();
            var premium = seed % 2 == 0;
            await local.SeedAsync(db => AddAnalyticsData(db, id, seed, premium));
            await using var copy = new ApplicationDbContext(options);
            AddAnalyticsData(copy, id, seed, premium);
            await copy.SaveChangesAsync();
            users.Add((id, premium));
        }

        // Warm connection from here: only the request itself is counted.
        await database.ReadAccountStatusAsync(users[0].Id, default);
        foreach (var (id, premium) in users)
        {
            foreach (var days in new[] { 7, 30 })
            {
                var expected = await Service(new InMemoryCopy(options)).GetAnalyticsAsync(id, days, default);
                MealPlanResult<SmartNutrition.Models.Planning.ProgressAnalyticsResponse>? actual = null;
                var trips = await proxy.CountAsync(async () => actual = await Service(database).GetAnalyticsAsync(id, days, default));
                Assert.Equal(MealPlanOutcome.Success, actual!.Outcome);
                Assert.Equal(premium, actual.Value!.Access.IsDetailed);
                Assert.Equal(AsNumbers(expected.Value), AsNumbers(actual.Value));
                // Session, user and profile, plan (3, Premium 4), everything else, commit.
                Assert.Equal(premium ? 8 : 7, trips);
            }
        }

        var admin = await local.AddUserAsync("Admin");
        Assert.Equal(MealPlanOutcome.NotRegularUser, (await Service(database).GetAnalyticsAsync(admin, 7, default)).Outcome);
        Assert.Equal(MealPlanOutcome.NotFound, (await Service(database).GetAnalyticsAsync(Guid.NewGuid(), 7, default)).Outcome);
        var noProfile = await local.AddUserAsync();
        Assert.Equal(MealPlanOutcome.Success, (await Service(database).GetAnalyticsAsync(noProfile, 7, default)).Outcome);
    }

    // PostgreSQL keeps trailing zeros of a numeric column (70.00), which are the same value.
    private static string AsNumbers(object? value) =>
        System.Text.RegularExpressions.Regex.Replace(JsonSerializer.Serialize(value), @"(?<=:-?\d+)\.(\d*?)0+(?=[,}\]])", match =>
            match.Groups[1].Length == 0 ? "" : "." + match.Groups[1].Value);

    private static void AddAnalyticsData(ApplicationDbContext db, Guid user, int seed, bool premium)
    {
        var random = new Random(seed);
        Guid NewId()
        {
            var bytes = new byte[16];
            random.NextBytes(bytes);
            // The same in both copies, but different for every run.
            return new Guid(bytes.Zip(user.ToByteArray(), (first, second) => (byte)(first ^ second)).ToArray());
        }

        var today = new DateOnly(2026, 12, 20);
        DateTime At(int daysAgo) => AnalyticsNow.UtcDateTime.AddDays(-daysAgo).AddMinutes(-random.Next(0, 1400));
        db.Users.Add(new User { UserID = user, FullName = "Synthetic", Email = $"{user:N}@example.test", Role = "User", CreatedAt = At(60) });
        db.UserProfiles.Add(new UserProfile
        {
            UserID = user, DateOfBirth = new DateOnly(1995, 4, 1), Gender = "Female", HeightCm = 165m, WeightKg = 70.5m, ActivityLevel = "ModeratelyActive",
            WorkoutType = "Mixed", Goal = seed % 3 == 0 ? "GainWeight" : "LoseWeight", PreferredMealsPerDay = 3,
            TimeZone = seed % 4 == 0 ? "America/New_York" : "Asia/Beirut",
        });
        if (premium)
        {
            db.Subscriptions.Add(new Subscription
            {
                SubscriptionID = NewId(), UserID = user, SubscriptionPlanID = DomainRules.Plans.Premium,
                StartDate = today.AddDays(-10), EndDate = today.AddDays(20), Status = "Active",
            });
        }

        Guid assessment = default;
        for (var index = 0; index < 3; index++)
        {
            db.NutritionAssessments.Add(new NutritionAssessment
            {
                AssessmentID = assessment = NewId(), UserID = user, AssessedAt = At(index * 12), EstimatedBMI = 25.1m, EstimatedBMR = 1400m, EstimatedTDEE = 2100m,
                CalorieTarget = 1700m + index, ProteinTargetG = 110m, CarbTargetG = 180m, FatTargetG = 55m, WaterTargetMl = 2300,
                NutritionalDirection = index == 0 ? null : "Deficit",
            });
        }

        for (var day = 1; day <= 40; day += random.Next(3, 7))
        {
            var progress = NewId();
            db.ProgressRecords.Add(new ProgressRecord { ProgressID = progress, UserID = user, RecordedOn = today.AddDays(-day), WeightKg = day % 5 == 0 ? null : 70m + (day / 10m), Notes = null });
            db.ProgressMeasurements.Add(new ProgressMeasurement { MeasurementID = NewId(), ProgressID = progress, MeasurementName = "Waist", ValueCm = 80.5m + day });
        }

        // An expired plan until its expiry day, then the plan that replaced it.
        var slots = new List<(Guid Id, int DaysAgo)>();
        var expiry = random.Next(3, 6);
        foreach (var (first, last, expired) in new[] { (35, 0, true), (expiry, 0, false) })
        {
            var plan = NewId();
            db.MealPlans.Add(new MealPlan
            {
                PlanID = plan, UserID = user, AssessmentID = assessment, StartDate = today.AddDays(-first), EndDate = today.AddDays(2), Status = expired ? "Expired" : "Active",
                ExpiredAt = expired ? At(expiry) : null, ExpiredOn = expired ? today.AddDays(-expiry) : null,
            });
            for (var day = first; day >= last - 2; day--)
            {
                var planDay = NewId();
                db.PlanDays.Add(new PlanDay { PlanDayID = planDay, PlanID = plan, PlanDate = today.AddDays(-day), IsFlexibleDay = random.Next(5) == 0, WaterTargetMl = expired ? null : 2000 + day + 2 });
                foreach (var type in new[] { "Breakfast", "Lunch", "Dinner" })
                {
                    var slot = NewId();
                    db.MealSlots.Add(new MealSlot { SlotID = slot, PlanDayID = planDay, SlotType = type, Status = new[] { "Planned", "Completed", "Skipped" }[random.Next(3)] });
                    slots.Add((slot, day));
                }
            }
        }

        foreach (var (slot, day) in slots.Where(item => item.DaysAgo >= 0))
        {
            AddFood("Plan", slot, day);
        }

        for (var day = 0; day < 40; day++)
        {
            AddFood(day % 2 == 0 ? "Manual" : "AI", null, day);
            db.WaterLogs.Add(new WaterLog { WaterLogID = NewId(), UserID = user, ConsumedAt = At(day), AmountMl = random.Next(1, 9) * 250 });
            if (day % 3 == 0)
            {
                db.ActivityLogs.Add(new ActivityLog { ActivityID = NewId(), UserID = user, ActivityDate = today.AddDays(-day), ActivityType = "Cardio", Source = "Manual", DurationMinutes = 30 + day });
                db.ActivityLogs.Add(new ActivityLog { ActivityID = NewId(), UserID = user, ActivityDate = today.AddDays(-day), ActivityType = "Steps", Source = "Phone", Steps = 4000 + day });
            }
        }

        for (var index = 0; index < 23; index++)
        {
            var body = NewId();
            db.BodyAssessments.Add(new BodyAssessment { BodyAssessmentID = body, UserID = user, CreatedAt = At(index * 2), EstimateSummary = index % 2 == 0 ? null : "Estimate", PhotoRetentionChoice = index % 3 == 0 });
            for (var photo = 0; photo < index % 4; photo++)
            {
                db.MediaFiles.Add(new MediaFile { MediaID = NewId(), UserID = user, BodyAssessmentID = body, StoragePath = $"{user}/{NewId():N}.jpg", MediaType = "BodyPhoto", CreatedAt = At(index) });
            }

            if (index % 5 == 0)
            {
                db.BodyPhotoStorageCleanups.Add(new BodyPhotoStorageCleanup
                {
                    CleanupID = NewId(), UserID = user, BodyAssessmentID = body, StoragePath = $"{user}/{NewId():N}.jpg", CreatedAt = At(index),
                    Status = index % 2 == 0 ? BodyPhotoCleanupStatuses.Pending : "Completed", CompletedAt = index % 2 == 0 ? null : At(0),
                });
            }
        }

        db.GoalChanges.Add(new GoalChange { GoalChangeID = NewId(), UserID = user, PreviousGoal = null, NewGoal = "MaintainWeight", ChangedAt = At(45) });
        db.GoalChanges.Add(new GoalChange { GoalChangeID = NewId(), UserID = user, PreviousGoal = "MaintainWeight", NewGoal = seed % 3 == 0 ? "GainWeight" : "LoseWeight", ChangedAt = At(20) });

        void AddFood(string source, Guid? slot, int day) => db.FoodLogs.Add(new FoodLog
        {
            FoodLogID = NewId(), UserID = user, MealSlotID = slot, ConsumedAt = At(day), QuantityGrams = 150m, Source = source, ConfirmedByUser = true,
            EstimatedCalories = random.Next(6) == 0 ? null : random.Next(100, 900) + 0.25m, ProteinG = random.Next(6) == 0 ? null : 20.5m, CarbsG = 40m, FatG = 10m,
        });
    }
}
