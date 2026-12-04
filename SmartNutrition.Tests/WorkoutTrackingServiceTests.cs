using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Tracking;
using SmartNutrition.Tracking;
using Xunit;

namespace SmartNutrition.Tests;

public class WorkoutTrackingServiceTests
{
    private static readonly DateTimeOffset FixedUtc = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Create_records_each_srs_type_and_lists_history()
    {
        var database = await FakeDatabase.CreateAsync();
        var service = new WorkoutTrackingService(database, new FixedTimeProvider(FixedUtc));

        foreach (var type in new[] { "Cardio", "Legs", "UpperBody", "FullBody" })
        {
            var created = await service.CreateAsync(
                database.UserId,
                new WorkoutCreateRequest { WorkoutDate = "2026-12-04", WorkoutType = type },
                CancellationToken.None);
            Assert.Equal(WorkoutTrackingOutcome.Success, created.Outcome);
            Assert.Equal(type, created.Value!.WorkoutType);
            Assert.Equal("Manual", created.Value.Source);
        }

        var history = await service.GetHistoryAsync(database.UserId, 30, CancellationToken.None);
        Assert.Equal(4, history.Value!.Workouts.Count);
        Assert.All(history.Value.Workouts, item => Assert.Equal("Manual", item.Source));
    }

    [Fact]
    public async Task Multiple_workouts_same_day_remain_independent()
    {
        var database = await FakeDatabase.CreateAsync();
        var service = new WorkoutTrackingService(database, new FixedTimeProvider(FixedUtc));

        var first = await service.CreateAsync(
            database.UserId,
            new WorkoutCreateRequest { WorkoutDate = "2026-12-04", WorkoutType = "Cardio" },
            CancellationToken.None);
        var second = await service.CreateAsync(
            database.UserId,
            new WorkoutCreateRequest { WorkoutDate = "2026-12-04", WorkoutType = "Cardio" },
            CancellationToken.None);

        Assert.NotEqual(first.Value!.ActivityId, second.Value!.ActivityId);
        await using var db = database.CreateContext();
        Assert.Equal(2, await db.ActivityLogs.CountAsync(item =>
            item.UserID == database.UserId
            && item.ActivityDate == new DateOnly(2026, 12, 4)
            && item.ActivityType == "Cardio"
            && item.Source == "Manual"));
    }

    [Fact]
    public async Task Ownership_hides_other_users_and_rejects_foreign_delete()
    {
        var owner = await FakeDatabase.CreateAsync();
        var strangerId = await owner.AddUserAsync();
        var service = new WorkoutTrackingService(owner, new FixedTimeProvider(FixedUtc));

        var created = await service.CreateAsync(
            owner.UserId,
            new WorkoutCreateRequest { WorkoutDate = "2026-12-03", WorkoutType = "Legs" },
            CancellationToken.None);

        var strangerHistory = await service.GetHistoryAsync(strangerId, 30, CancellationToken.None);
        Assert.Empty(strangerHistory.Value!.Workouts);

        var denied = await service.DeleteAsync(strangerId, created.Value!.ActivityId, CancellationToken.None);
        Assert.Equal(WorkoutTrackingOutcome.NotFound, denied.Outcome);

        await using var db = owner.CreateContext();
        Assert.Equal(1, await db.ActivityLogs.CountAsync(item => item.ActivityID == created.Value.ActivityId));
    }

    [Fact]
    public async Task Update_and_delete_own_workout()
    {
        var database = await FakeDatabase.CreateAsync();
        var service = new WorkoutTrackingService(database, new FixedTimeProvider(FixedUtc));
        var created = await service.CreateAsync(
            database.UserId,
            new WorkoutCreateRequest { WorkoutDate = "2026-12-02", WorkoutType = "Cardio" },
            CancellationToken.None);

        var updated = await service.UpdateAsync(
            database.UserId,
            created.Value!.ActivityId,
            new WorkoutUpdateRequest { WorkoutDate = "2026-12-01", WorkoutType = "FullBody" },
            CancellationToken.None);
        Assert.Equal(WorkoutTrackingOutcome.Success, updated.Outcome);
        Assert.Equal("FullBody", updated.Value!.WorkoutType);
        Assert.Equal("2026-12-01", updated.Value.WorkoutDate);
        Assert.Equal("Full Body", updated.Value.WorkoutTypeLabel);

        var deleted = await service.DeleteAsync(database.UserId, created.Value.ActivityId, CancellationToken.None);
        Assert.Equal(WorkoutTrackingOutcome.Success, deleted.Outcome);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.ActivityLogs.CountAsync(item => item.ActivityID == created.Value.ActivityId));
    }

    [Fact]
    public async Task Step_rows_are_not_returned_as_workouts()
    {
        var database = await FakeDatabase.CreateAsync();
        await using (var db = database.CreateContext())
        {
            db.ActivityLogs.Add(new ActivityLog
            {
                ActivityID = Guid.NewGuid(),
                UserID = database.UserId,
                ActivityDate = new DateOnly(2026, 12, 4),
                ActivityType = "Steps",
                Source = "Phone",
                Steps = 636
            });
            await db.SaveChangesAsync();
        }

        var service = new WorkoutTrackingService(database, new FixedTimeProvider(FixedUtc));
        var history = await service.GetHistoryAsync(database.UserId, 30, CancellationToken.None);
        Assert.Empty(history.Value!.Workouts);
    }

    [Fact]
    public async Task Invalid_payload_writes_nothing()
    {
        var database = await FakeDatabase.CreateAsync();
        var service = new WorkoutTrackingService(database, new FixedTimeProvider(FixedUtc));
        var invalid = await service.CreateAsync(
            database.UserId,
            new WorkoutCreateRequest { WorkoutDate = "2026-12-04", WorkoutType = "Steps" },
            CancellationToken.None);
        Assert.Equal(WorkoutTrackingOutcome.InvalidRequest, invalid.Outcome);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.ActivityLogs.CountAsync());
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
                FullName = "Workout Tester",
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
