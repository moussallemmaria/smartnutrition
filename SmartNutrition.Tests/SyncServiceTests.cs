using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Profiles;
using SmartNutrition.Sync;
using Xunit;

namespace SmartNutrition.Tests;

public class SyncServiceTests
{
    private static readonly DateTimeOffset ClockNow = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Owner_sync_includes_profile_plan_progress_tracking_and_nutrition()
    {
        var database = await FakeSyncDatabase.CreateAsync(includeProfile: true);
        var assessments = CreateAssessments(database);
        await assessments.CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        await database.AddActivePlanAsync(new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 10));
        await database.AddProgressAsync(new DateOnly(2026, 12, 1), 64.5m);
        await database.AddFoodLogAsync();

        var sync = await CreateSync(database, assessments)
            .GetAsync(database.UserId, "token@example.test", CancellationToken.None);

        Assert.Equal(SyncOutcome.Success, sync.Outcome);
        var value = sync.Value!;
        Assert.True(value.Account.Stored);
        Assert.Equal(database.UserId, value.Account.UserId);
        Assert.NotNull(value.Profile);
        Assert.Equal("Sync Tester", value.Profile!.FullName);
        Assert.NotNull(value.CurrentMealPlan);
        Assert.Equal("Active", value.CurrentMealPlan!.Status);
        Assert.NotNull(value.LatestProgress);
        Assert.Equal(64.5m, value.LatestProgress!.WeightKg);
        Assert.Equal(1, value.Tracking.FoodLogCount);
        Assert.Equal(0, value.Tracking.WaterLogCount);
        Assert.NotNull(value.Nutrition);
        Assert.True(value.Nutrition!.HasAssessment);
        Assert.True(value.Nutrition.IsReady);
        Assert.NotNull(value.Nutrition.AssessmentId);
        Assert.True(value.Nutrition.CalorieTarget > 0);
        Assert.True(value.Nutrition.WaterTargetMl > 0);
    }

    [Fact]
    public async Task Missing_optional_rows_leave_nullable_fields_null_with_empty_nutrition_index()
    {
        var database = await FakeSyncDatabase.CreateAsync(includeProfile: false);

        var sync = await CreateSync(database)
            .GetAsync(database.UserId, "token@example.test", CancellationToken.None);

        Assert.Equal(SyncOutcome.Success, sync.Outcome);
        var value = sync.Value!;
        Assert.Null(value.Profile);
        Assert.Null(value.CurrentMealPlan);
        Assert.Null(value.LatestProgress);
        Assert.Null(value.DeletionRequest);
        Assert.Equal(0, value.Tracking.FoodLogCount);
        Assert.NotNull(value.Nutrition);
        Assert.False(value.Nutrition!.HasAssessment);
        Assert.False(value.Nutrition.IsReady);
        Assert.False(value.Nutrition.CanGeneratePlan);
        Assert.Null(value.Nutrition.AssessmentId);
        Assert.Null(value.Nutrition.CalorieTarget);
        Assert.Null(value.Nutrition.WaterTargetMl);
    }

    [Fact]
    public async Task Nutrition_summary_matches_assessment_readiness_for_the_same_user()
    {
        var database = await FakeSyncDatabase.CreateAsync(includeProfile: true);
        var assessments = CreateAssessments(database);
        await assessments.CalculateAndPersistAsync(database.UserId, CancellationToken.None);

        var readiness = await assessments.GetReadinessAsync(database.UserId, CancellationToken.None);
        var sync = await CreateSync(database, assessments)
            .GetAsync(database.UserId, null, CancellationToken.None);

        Assert.Equal(NutritionAssessmentOutcome.Success, readiness.Outcome);
        Assert.Equal(SyncOutcome.Success, sync.Outcome);
        var nutrition = sync.Value!.Nutrition!;
        var latest = readiness.Value!.LatestAssessment!;
        Assert.Equal(readiness.Value.IsReady, nutrition.IsReady);
        Assert.Equal(readiness.Value.CanGeneratePlan, nutrition.CanGeneratePlan);
        Assert.Equal(
            readiness.Value.RequiresDietitianConsultationBeforeMealPlanning,
            nutrition.RequiresDietitianConsultationBeforeMealPlanning);
        Assert.Equal(latest.AssessmentId, nutrition.AssessmentId);
        Assert.Equal(latest.AssessedAt, nutrition.AssessedAt);
        Assert.Equal(latest.CalorieTarget, nutrition.CalorieTarget);
        Assert.Equal(latest.WaterTargetMl, nutrition.WaterTargetMl);
        Assert.Equal(latest.IsOutdated, nutrition.IsOutdated);
    }

    [Fact]
    public async Task Cross_user_isolation_hides_other_accounts_plan_progress_logs_and_assessment()
    {
        var shared = Guid.NewGuid().ToString("N");
        var owner = await FakeSyncDatabase.CreateAsync(includeProfile: true, sharedName: shared);
        var other = await FakeSyncDatabase.CreateAsync(
            includeProfile: true,
            sharedName: shared,
            userId: Guid.NewGuid());

        var ownerAssessments = CreateAssessments(owner);
        await ownerAssessments.CalculateAndPersistAsync(owner.UserId, CancellationToken.None);
        await owner.AddActivePlanAsync(new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 10));
        await owner.AddProgressAsync(new DateOnly(2026, 12, 1), 70m);
        await owner.AddFoodLogAsync();

        var otherSync = await CreateSync(other)
            .GetAsync(other.UserId, null, CancellationToken.None);

        Assert.Equal(SyncOutcome.Success, otherSync.Outcome);
        Assert.Null(otherSync.Value!.CurrentMealPlan);
        Assert.Null(otherSync.Value.LatestProgress);
        Assert.Equal(0, otherSync.Value.Tracking.FoodLogCount);
        Assert.False(otherSync.Value.Nutrition!.HasAssessment);
        Assert.Null(otherSync.Value.Nutrition.AssessmentId);
    }

    [Fact]
    public async Task Non_regular_user_is_denied()
    {
        var database = await FakeSyncDatabase.CreateAsync(includeProfile: true, role: "Dietitian");

        var sync = await CreateSync(database)
            .GetAsync(database.UserId, null, CancellationToken.None);

        Assert.Equal(SyncOutcome.NotRegularUser, sync.Outcome);
        Assert.Null(sync.Value);
    }

    [Fact]
    public async Task Unstored_account_still_returns_success_with_token_email_and_empty_nutrition()
    {
        var database = await FakeSyncDatabase.CreateEmptyAsync();
        var missingUserId = Guid.NewGuid();

        var sync = await CreateSync(database)
            .GetAsync(missingUserId, "fresh@example.test", CancellationToken.None);

        Assert.Equal(SyncOutcome.Success, sync.Outcome);
        Assert.False(sync.Value!.Account.Stored);
        Assert.Equal(missingUserId, sync.Value.Account.UserId);
        Assert.Equal("fresh@example.test", sync.Value.Account.Email);
        Assert.NotNull(sync.Value.Nutrition);
        Assert.False(sync.Value.Nutrition!.HasAssessment);
    }

    private static SyncService CreateSync(
        FakeSyncDatabase database,
        INutritionAssessmentService? assessments = null)
    {
        var clock = new FixedTimeProvider(ClockNow);
        assessments ??= CreateAssessments(database, clock);
        return new SyncService(
            database,
            new ProfileService(database, clock),
            assessments,
            clock);
    }

    private static NutritionAssessmentService CreateAssessments(
        FakeSyncDatabase database,
        TimeProvider? clock = null) =>
        new(database, clock ?? new FixedTimeProvider(ClockNow), new NutritionCalculator());

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class FakeSyncDatabase : IUserDatabase
    {
        private readonly string _databaseName;

        private FakeSyncDatabase(string databaseName)
        {
            _databaseName = databaseName;
        }

        public Guid UserId { get; private set; }
        public bool IsConfigured => true;

        public static Task<FakeSyncDatabase> CreateEmptyAsync() =>
            Task.FromResult(new FakeSyncDatabase(Guid.NewGuid().ToString("N"))
            {
                UserId = Guid.Empty
            });

        public static async Task<FakeSyncDatabase> CreateAsync(
            bool includeProfile,
            string? sharedName = null,
            Guid? userId = null,
            string role = "User")
        {
            var database = new FakeSyncDatabase(sharedName ?? Guid.NewGuid().ToString("N"))
            {
                UserId = userId ?? Guid.NewGuid()
            };

            await using var db = database.CreateContext();
            db.Users.Add(new User
            {
                UserID = database.UserId,
                FullName = "Sync Tester",
                Email = $"{database.UserId:N}@example.test",
                Role = role,
                CreatedAt = ClockNow.UtcDateTime
            });

            if (includeProfile)
            {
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
                    TimeZone = "Asia/Beirut"
                });
            }

            await db.SaveChangesAsync();
            return database;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            var db = CreateContext();
            return Task.FromResult(UserDatabaseScope.ForTests(db));
        }

        public async Task AddActivePlanAsync(DateOnly start, DateOnly end)
        {
            await using var db = CreateContext();
            var assessmentId = await db.NutritionAssessments
                .Where(item => item.UserID == UserId)
                .Select(item => item.AssessmentID)
                .FirstAsync();
            db.MealPlans.Add(new MealPlan
            {
                PlanID = Guid.NewGuid(),
                UserID = UserId,
                AssessmentID = assessmentId,
                StartDate = start,
                EndDate = end,
                Status = "Active"
            });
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
                WeightKg = weightKg
            });
            await db.SaveChangesAsync();
        }

        public async Task AddFoodLogAsync()
        {
            await using var db = CreateContext();
            db.FoodLogs.Add(new FoodLog
            {
                FoodLogID = Guid.NewGuid(),
                UserID = UserId,
                Source = "Manual",
                QuantityGrams = 100m,
                ConsumedAt = ClockNow.UtcDateTime,
                ConfirmedByUser = true
            });
            await db.SaveChangesAsync();
        }

        private ApplicationDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_databaseName)
                .Options;
            return new ApplicationDbContext(options);
        }
    }
}
