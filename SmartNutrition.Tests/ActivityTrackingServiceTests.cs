using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Tracking;
using SmartNutrition.Tracking;
using Xunit;

namespace SmartNutrition.Tests;

public class ActivityTrackingServiceTests
{
    private static readonly DateTimeOffset FixedUtc = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Sync_upserts_same_day_phone_steps_without_duplicates()
    {
        var database = await FakeDatabase.CreateAsync();
        var service = new ActivityTrackingService(database, new FixedTimeProvider(FixedUtc));

        var first = await service.SyncAsync(
            database.UserId,
            new ActivityTrackingSyncRequest
            {
                ActivityDate = "2026-12-04",
                Steps = 1200,
                Source = "Phone"
            },
            CancellationToken.None);
        Assert.Equal(ActivityTrackingOutcome.Success, first.Outcome);
        Assert.Equal(1200, first.Value!.Steps);

        var second = await service.SyncAsync(
            database.UserId,
            new ActivityTrackingSyncRequest
            {
                ActivityDate = "2026-12-04",
                Steps = 3400,
                Source = "Phone"
            },
            CancellationToken.None);
        Assert.Equal(ActivityTrackingOutcome.Success, second.Outcome);
        Assert.Equal(3400, second.Value!.Steps);

        await using var db = database.CreateContext();
        Assert.Equal(1, await db.ActivityLogs.CountAsync(item =>
            item.UserID == database.UserId
            && item.ActivityType == "Steps"
            && item.Source == "Phone"));
        Assert.Equal(3400, await db.ActivityLogs
            .Where(item => item.UserID == database.UserId)
            .Select(item => item.Steps)
            .SingleAsync());
    }

    [Fact]
    public async Task Summary_associates_steps_with_user_window_and_hides_other_users()
    {
        var owner = await FakeDatabase.CreateAsync();
        var strangerId = await owner.AddUserAsync();
        var service = new ActivityTrackingService(owner, new FixedTimeProvider(FixedUtc));

        await service.SyncAsync(
            owner.UserId,
            new ActivityTrackingSyncRequest
            {
                ActivityDate = "2026-12-04",
                Steps = 5000,
                Source = "Phone"
            },
            CancellationToken.None);
        await service.SyncAsync(
            strangerId,
            new ActivityTrackingSyncRequest
            {
                ActivityDate = "2026-12-04",
                Steps = 9999,
                Source = "Phone"
            },
            CancellationToken.None);

        var summary = await service.GetSummaryAsync(owner.UserId, 7, CancellationToken.None);
        Assert.Equal(ActivityTrackingOutcome.Success, summary.Outcome);
        Assert.Equal(5000, summary.Value!.TodaySteps!.Steps);
        Assert.Equal(5000, summary.Value.TotalStepsInWindow);
        Assert.DoesNotContain(summary.Value.RecentDays, item => item.Steps == 9999);

        var stranger = await service.GetSummaryAsync(strangerId, 7, CancellationToken.None);
        Assert.Equal(9999, stranger.Value!.TodaySteps!.Steps);
    }

    [Fact]
    public async Task Invalid_and_manual_payloads_are_rejected_without_writes()
    {
        var database = await FakeDatabase.CreateAsync();
        var service = new ActivityTrackingService(database, new FixedTimeProvider(FixedUtc));

        var invalid = await service.SyncAsync(
            database.UserId,
            new ActivityTrackingSyncRequest
            {
                ActivityDate = "2026-12-04",
                Steps = 10,
                Source = "Manual"
            },
            CancellationToken.None);
        Assert.Equal(ActivityTrackingOutcome.InvalidRequest, invalid.Outcome);

        await using var db = database.CreateContext();
        Assert.Equal(0, await db.ActivityLogs.CountAsync());
    }

    [Fact]
    public async Task Non_user_role_is_forbidden()
    {
        var database = await FakeDatabase.CreateAsync(role: "Dietitian");
        var service = new ActivityTrackingService(database, new FixedTimeProvider(FixedUtc));
        var result = await service.SyncAsync(
            database.UserId,
            new ActivityTrackingSyncRequest
            {
                ActivityDate = "2026-12-04",
                Steps = 10,
                Source = "Phone"
            },
            CancellationToken.None);
        Assert.Equal(ActivityTrackingOutcome.NotRegularUser, result.Outcome);
    }

    [Fact]
    public async Task Workout_typed_rows_are_not_returned_as_fr047_steps()
    {
        var database = await FakeDatabase.CreateAsync();
        await using (var db = database.CreateContext())
        {
            db.ActivityLogs.Add(new ActivityLog
            {
                ActivityID = Guid.NewGuid(),
                UserID = database.UserId,
                ActivityDate = new DateOnly(2026, 12, 4),
                ActivityType = "Cardio",
                Source = "Manual",
                DurationMinutes = 30,
                Steps = null
            });
            await db.SaveChangesAsync();
        }

        var service = new ActivityTrackingService(database, new FixedTimeProvider(FixedUtc));
        var summary = await service.GetSummaryAsync(database.UserId, 7, CancellationToken.None);
        Assert.Null(summary.Value!.TodaySteps);
        Assert.Equal(0, summary.Value.TotalStepsInWindow);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;
        public FixedTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class FakeDatabase : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<FakeDatabase> CreateAsync(string role = "User")
        {
            var database = new FakeDatabase();
            await using var db = database.CreateContext();
            await db.Database.EnsureCreatedAsync();
            db.Users.Add(new User
            {
                UserID = database.UserId,
                FullName = "Activity Tester",
                Email = $"{database.UserId:N}@example.test",
                Role = role,
                CreatedAt = DateTime.UtcNow
            });
            db.UserProfiles.Add(new UserProfile
            {
                UserID = database.UserId,
                TimeZone = "Asia/Beirut"
            });
            await db.SaveChangesAsync();
            return database;
        }

        public async Task<Guid> AddUserAsync()
        {
            var userId = Guid.NewGuid();
            await using var db = CreateContext();
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "Other",
                Email = $"{userId:N}@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            db.UserProfiles.Add(new UserProfile { UserID = userId, TimeZone = "Asia/Beirut" });
            await db.SaveChangesAsync();
            return userId;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }
}