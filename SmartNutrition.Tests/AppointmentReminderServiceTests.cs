using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Notifications;
using SmartNutrition.Notifications;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-066 appointment reminder preferences (BR-040: 24 h and 1 h, both on by default).</summary>
public class AppointmentReminderServiceTests
{
    [Fact]
    public async Task New_user_gets_both_reminders_enabled_by_default_without_writes()
    {
        var db = await FakeDatabase.CreateAsync();
        var result = await new AppointmentReminderService(db).GetAsync(db.UserId, CancellationToken.None);

        Assert.Equal(AppointmentReminderOutcome.Success, result.Outcome);
        Assert.True(result.Value!.Remind24Hours);
        Assert.True(result.Value.Remind1Hour);
        Assert.True(result.Value.IsDefault);
        Assert.Equal([1440, 60], result.Value.LeadMinutes);

        await using var check = db.CreateContext();
        Assert.Equal(0, await check.NotificationPreferences.CountAsync());
        Assert.Equal(0, await check.Notifications.CountAsync());
    }

    [Theory]
    [InlineData(true, true, new[] { 1440, 60 })]
    [InlineData(true, false, new[] { 1440 })]
    [InlineData(false, true, new[] { 60 })]
    [InlineData(false, false, new int[0])]
    public async Task Each_reminder_is_independent_and_round_trips(bool remind24, bool remind1, int[] lead)
    {
        var db = await FakeDatabase.CreateAsync();
        var service = new AppointmentReminderService(db);

        var saved = await service.SaveAsync(
            db.UserId,
            new AppointmentReminderPreferenceRequest { Remind24Hours = remind24, Remind1Hour = remind1 },
            CancellationToken.None);
        Assert.Equal(AppointmentReminderOutcome.Success, saved.Outcome);
        Assert.Equal(remind24, saved.Value!.Remind24Hours);
        Assert.Equal(remind1, saved.Value.Remind1Hour);
        Assert.Equal(lead, saved.Value.LeadMinutes);
        Assert.False(saved.Value.IsDefault);

        var loaded = await service.GetAsync(db.UserId, CancellationToken.None);
        Assert.Equal(remind24, loaded.Value!.Remind24Hours);
        Assert.Equal(remind1, loaded.Value.Remind1Hour);
        Assert.Equal(lead, loaded.Value.LeadMinutes);
        Assert.False(loaded.Value.IsDefault);

        await using var check = db.CreateContext();
        var row = await check.NotificationPreferences.SingleAsync();
        Assert.Equal("Appointment", row.NotificationType);
        Assert.Equal(remind24 || remind1, row.IsEnabled);
        Assert.Single(await check.Notifications.Where(item =>
            item.Message.StartsWith(AppointmentReminderService.SettingsPayloadPrefix)).ToListAsync());
    }

    [Fact]
    public async Task Saving_again_replaces_the_single_payload_row()
    {
        var db = await FakeDatabase.CreateAsync();
        var service = new AppointmentReminderService(db);
        await service.SaveAsync(db.UserId, Request(true, true), CancellationToken.None);
        await service.SaveAsync(db.UserId, Request(false, true), CancellationToken.None);
        await service.SaveAsync(db.UserId, Request(true, false), CancellationToken.None);

        await using var check = db.CreateContext();
        Assert.Equal(1, await check.NotificationPreferences.CountAsync());
        Assert.Equal(1, await check.Notifications.CountAsync());
        var loaded = await service.GetAsync(db.UserId, CancellationToken.None);
        Assert.True(loaded.Value!.Remind24Hours);
        Assert.False(loaded.Value.Remind1Hour);
    }

    [Fact]
    public async Task Dietitian_has_the_same_access_and_defaults()
    {
        var db = await FakeDatabase.CreateAsync();
        var dietitian = await db.AddUserAsync("Dietitian");
        var service = new AppointmentReminderService(db);

        var defaults = await service.GetAsync(dietitian, CancellationToken.None);
        Assert.Equal(AppointmentReminderOutcome.Success, defaults.Outcome);
        Assert.True(defaults.Value!.Remind24Hours && defaults.Value.Remind1Hour);

        var saved = await service.SaveAsync(dietitian, Request(false, true), CancellationToken.None);
        Assert.Equal(AppointmentReminderOutcome.Success, saved.Outcome);
        Assert.Equal([60], (await service.GetAsync(dietitian, CancellationToken.None)).Value!.LeadMinutes);
    }

    [Theory]
    [InlineData("ClinicAdmin")]
    [InlineData("Admin")]
    public async Task Other_roles_are_refused_without_writes(string role)
    {
        var db = await FakeDatabase.CreateAsync();
        var other = await db.AddUserAsync(role);
        var service = new AppointmentReminderService(db);

        Assert.Equal(AppointmentReminderOutcome.UnsupportedRole,
            (await service.GetAsync(other, CancellationToken.None)).Outcome);
        Assert.Equal(AppointmentReminderOutcome.UnsupportedRole,
            (await service.SaveAsync(other, Request(true, true), CancellationToken.None)).Outcome);
        await using var check = db.CreateContext();
        Assert.Equal(0, await check.NotificationPreferences.CountAsync());
    }

    [Fact]
    public async Task Unknown_account_is_not_found()
    {
        var db = await FakeDatabase.CreateAsync();
        var service = new AppointmentReminderService(db);
        Assert.Equal(AppointmentReminderOutcome.NotFound,
            (await service.GetAsync(Guid.NewGuid(), CancellationToken.None)).Outcome);
        Assert.Equal(AppointmentReminderOutcome.NotFound,
            (await service.SaveAsync(Guid.NewGuid(), Request(true, true), CancellationToken.None)).Outcome);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(true, null)]
    [InlineData(null, null)]
    public async Task Missing_switch_is_rejected_without_writes(bool? remind24, bool? remind1)
    {
        var db = await FakeDatabase.CreateAsync();
        var result = await new AppointmentReminderService(db).SaveAsync(
            db.UserId,
            new AppointmentReminderPreferenceRequest { Remind24Hours = remind24, Remind1Hour = remind1 },
            CancellationToken.None);
        Assert.Equal(AppointmentReminderOutcome.InvalidRequest, result.Outcome);
        await using var check = db.CreateContext();
        Assert.Equal(0, await check.NotificationPreferences.CountAsync());
        Assert.Equal(0, await check.Notifications.CountAsync());
    }

    [Fact]
    public async Task Ownership_one_user_never_sees_or_changes_another_users_preferences()
    {
        var db = await FakeDatabase.CreateAsync();
        var other = await db.AddUserAsync("User");
        var service = new AppointmentReminderService(db);

        await service.SaveAsync(other, Request(false, false), CancellationToken.None);
        var mine = await service.GetAsync(db.UserId, CancellationToken.None);
        Assert.True(mine.Value!.IsDefault);
        Assert.True(mine.Value.Remind24Hours && mine.Value.Remind1Hour);

        await service.SaveAsync(db.UserId, Request(true, false), CancellationToken.None);
        var theirs = await service.GetAsync(other, CancellationToken.None);
        Assert.False(theirs.Value!.Remind24Hours);
        Assert.False(theirs.Value.Remind1Hour);

        await using var check = db.CreateContext();
        Assert.All(await check.Notifications.ToListAsync(), item =>
            Assert.Contains(item.UserID, new[] { db.UserId, other }));
        Assert.Equal(2, await check.Notifications.CountAsync());
    }

    [Theory]
    [InlineData("APPOINTMENT_REMINDER_SETTINGS_V1:{not json")]
    [InlineData("APPOINTMENT_REMINDER_SETTINGS_V1:{\"leadMinutes\":\"often\"}")]
    [InlineData("APPOINTMENT_REMINDER_SETTINGS_V1:{\"leadMinutes\":[5, 99999]}")]
    [InlineData("APPOINTMENT_REMINDER_SETTINGS_V1:{\"leadMinutes\":[]}")]
    [InlineData("APPOINTMENT_REMINDER_SETTINGS_V1:null")]
    public async Task Malformed_payload_with_enabled_row_falls_back_to_both_reminders(string payload)
    {
        var db = await FakeDatabase.CreateAsync();
        await db.SeedAsync(enabled: true, payload);

        var result = await new AppointmentReminderService(db).GetAsync(db.UserId, CancellationToken.None);
        Assert.Equal(AppointmentReminderOutcome.Success, result.Outcome);
        Assert.True(result.Value!.Remind24Hours);
        Assert.True(result.Value.Remind1Hour);
        Assert.False(result.Value.IsDefault);
    }

    [Fact]
    public async Task Enabled_row_without_payload_falls_back_to_both_and_unknown_minutes_are_ignored()
    {
        var db = await FakeDatabase.CreateAsync();
        await db.SeedAsync(enabled: true, payload: null);
        var service = new AppointmentReminderService(db);
        Assert.Equal([1440, 60], (await service.GetAsync(db.UserId, CancellationToken.None)).Value!.LeadMinutes);

        var other = await FakeDatabase.CreateAsync();
        await other.SeedAsync(enabled: true, "APPOINTMENT_REMINDER_SETTINGS_V1:{\"leadMinutes\":[60, 5, 60]}");
        var onlyHour = await new AppointmentReminderService(other).GetAsync(other.UserId, CancellationToken.None);
        Assert.False(onlyHour.Value!.Remind24Hours);
        Assert.True(onlyHour.Value.Remind1Hour);
    }

    [Fact]
    public async Task Disabled_row_means_both_off_even_with_a_stale_payload()
    {
        var db = await FakeDatabase.CreateAsync();
        await db.SeedAsync(enabled: false, "APPOINTMENT_REMINDER_SETTINGS_V1:{\"leadMinutes\":[1440,60]}");
        var result = await new AppointmentReminderService(db).GetAsync(db.UserId, CancellationToken.None);
        Assert.False(result.Value!.Remind24Hours);
        Assert.False(result.Value.Remind1Hour);
        Assert.Empty(result.Value.LeadMinutes);
    }

    [Fact]
    public async Task Water_reminder_rows_are_untouched_by_appointment_reminders()
    {
        var db = await FakeDatabase.CreateAsync();
        await new WaterReminderService(db).SaveAsync(
            db.UserId,
            new WaterReminderPreferenceRequest { Enabled = true, StartTime = "09:00", EndTime = "15:00", IntervalMinutes = 120 },
            CancellationToken.None);
        var service = new AppointmentReminderService(db);
        await service.SaveAsync(db.UserId, Request(false, true), CancellationToken.None);
        await service.SaveAsync(db.UserId, Request(true, true), CancellationToken.None);

        var water = await new WaterReminderService(db).GetAsync(db.UserId, CancellationToken.None);
        Assert.True(water.Value!.Enabled);
        Assert.Equal(["09:00", "11:00", "13:00", "15:00"], water.Value.ReminderTimes);
        await using var check = db.CreateContext();
        Assert.Equal(1, await check.Notifications.CountAsync(item => item.NotificationType == "Water"));
        Assert.Equal(1, await check.Notifications.CountAsync(item => item.NotificationType == "Appointment"));
    }

    [Fact]
    public void Parse_lead_minutes_handles_foreign_prefixes_and_null()
    {
        Assert.Null(AppointmentReminderService.ParseLeadMinutes(null));
        Assert.Null(AppointmentReminderService.ParseLeadMinutes("WATER_REMINDER_SCHEDULE_V1:{}"));
        Assert.Equal([1440], AppointmentReminderService.ParseLeadMinutes(
            "APPOINTMENT_REMINDER_SETTINGS_V1:{\"leadMinutes\":[1440]}"));
    }

    private static AppointmentReminderPreferenceRequest Request(bool remind24, bool remind1) =>
        new() { Remind24Hours = remind24, Remind1Hour = remind1 };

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
                FullName = "Appointment Reminder Tester",
                Email = $"{database.UserId:N}@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            db.UserProfiles.Add(new UserProfile { UserID = database.UserId, TimeZone = "Asia/Beirut" });
            await db.SaveChangesAsync();
            return database;
        }

        public async Task<Guid> AddUserAsync(string role)
        {
            var userId = Guid.NewGuid();
            await using var db = CreateContext();
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = role + " account",
                Email = $"{userId:N}@example.test",
                Role = role,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return userId;
        }

        public async Task SeedAsync(bool enabled, string? payload)
        {
            await using var db = CreateContext();
            db.NotificationPreferences.Add(new NotificationPreference
            {
                UserID = UserId,
                NotificationType = "Appointment",
                IsEnabled = enabled
            });
            if (payload is not null)
            {
                db.Notifications.Add(new Notification
                {
                    NotificationID = Guid.NewGuid(),
                    UserID = UserId,
                    NotificationType = "Appointment",
                    Message = payload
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
