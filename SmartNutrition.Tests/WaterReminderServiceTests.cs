using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Notifications;
using SmartNutrition.Notifications;
using Xunit;

namespace SmartNutrition.Tests;

public class WaterReminderServiceTests
{
    [Fact]
    public async Task Save_and_get_round_trip_for_authenticated_user()
    {
        var database = await FakeDatabase.CreateAsync();
        var service = new WaterReminderService(database);

        var saved = await service.SaveAsync(
            database.UserId,
            new WaterReminderPreferenceRequest
            {
                Enabled = true,
                StartTime = "09:00",
                EndTime = "15:00",
                IntervalMinutes = 120
            },
            CancellationToken.None);

        Assert.Equal(WaterReminderOutcome.Success, saved.Outcome);
        Assert.True(saved.Value!.Enabled);
        Assert.Equal("09:00", saved.Value.StartTime);
        Assert.Equal("15:00", saved.Value.EndTime);
        Assert.Equal(120, saved.Value.IntervalMinutes);
        Assert.Equal(["09:00", "11:00", "13:00", "15:00"], saved.Value.ReminderTimes);

        var loaded = await service.GetAsync(database.UserId, CancellationToken.None);
        Assert.Equal(WaterReminderOutcome.Success, loaded.Outcome);
        Assert.Equal(saved.Value.ReminderTimes, loaded.Value!.ReminderTimes);

        await using var db = database.CreateContext();
        Assert.Equal(1, await db.NotificationPreferences.CountAsync(item =>
            item.UserID == database.UserId && item.NotificationType == "Water" && item.IsEnabled));
        Assert.Equal(1, await db.Notifications.CountAsync(item =>
            item.UserID == database.UserId
            && item.Message.StartsWith(WaterReminderService.SchedulePayloadPrefix)));
    }

    [Fact]
    public async Task Invalid_window_is_rejected_without_writes()
    {
        var database = await FakeDatabase.CreateAsync();
        var service = new WaterReminderService(database);
        var result = await service.SaveAsync(
            database.UserId,
            new WaterReminderPreferenceRequest
            {
                Enabled = true,
                StartTime = "20:00",
                EndTime = "08:00",
                IntervalMinutes = 60
            },
            CancellationToken.None);
        Assert.Equal(WaterReminderOutcome.InvalidRequest, result.Outcome);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.NotificationPreferences.CountAsync());
    }

    [Fact]
    public async Task Disable_clears_enabled_flag_and_keeps_schedule_payload()
    {
        var database = await FakeDatabase.CreateAsync();
        var service = new WaterReminderService(database);
        await service.SaveAsync(
            database.UserId,
            new WaterReminderPreferenceRequest
            {
                Enabled = true,
                StartTime = "09:00",
                EndTime = "21:00",
                IntervalMinutes = 180
            },
            CancellationToken.None);

        var disabled = await service.SaveAsync(
            database.UserId,
            new WaterReminderPreferenceRequest
            {
                Enabled = false,
                StartTime = "09:00",
                EndTime = "21:00",
                IntervalMinutes = 180
            },
            CancellationToken.None);

        Assert.False(disabled.Value!.Enabled);
        await using var db = database.CreateContext();
        Assert.False(await db.NotificationPreferences
            .Where(item => item.UserID == database.UserId)
            .Select(item => item.IsEnabled)
            .SingleAsync());
    }

    [Fact]
    public async Task Ownership_isolation_hides_other_users_preferences()
    {
        var owner = await FakeDatabase.CreateAsync();
        var strangerId = await owner.AddUserAsync();
        var service = new WaterReminderService(owner);
        await service.SaveAsync(
            owner.UserId,
            new WaterReminderPreferenceRequest
            {
                Enabled = true,
                StartTime = "10:00",
                EndTime = "18:00",
                IntervalMinutes = 120
            },
            CancellationToken.None);

        var strangerView = await service.GetAsync(strangerId, CancellationToken.None);
        Assert.Equal(WaterReminderOutcome.Success, strangerView.Outcome);
        Assert.False(strangerView.Value!.Enabled);
        Assert.DoesNotContain("10:00", strangerView.Value.ReminderTimes);
    }

    private sealed class FakeDatabase : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<FakeDatabase> CreateAsync()
        {
            var database = new FakeDatabase();
            await using var db = database.CreateContext();
            await db.Database.EnsureCreatedAsync();
            db.Users.Add(new User
            {
                UserID = database.UserId,
                FullName = "Water Reminder Tester",
                Email = $"{database.UserId:N}@example.test",
                Role = "User",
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
            db.UserProfiles.Add(new UserProfile { UserID = userId, TimeZone = "UTC" });
            await db.SaveChangesAsync();
            return userId;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }
}
