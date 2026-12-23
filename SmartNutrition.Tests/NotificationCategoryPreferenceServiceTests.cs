using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Notifications;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-079 meal, drink, new-plan and progress notification preferences. In-memory fixtures only.</summary>
public class NotificationCategoryPreferenceServiceTests
{
    private static NotificationCategoryPreferenceRequest Request(bool meal, bool drink, bool plan, bool progress) =>
        new() { MealReminders = meal, DrinkReminders = drink, NewPlanNotices = plan, ProgressNotices = progress };

    [Fact]
    public async Task New_user_gets_the_defaults_without_any_write()
    {
        var db = await FakeDatabase.CreateAsync();

        var result = await new NotificationCategoryPreferenceService(db).GetAsync(db.UserId, CancellationToken.None);

        Assert.Equal(NotificationCategoryOutcome.Success, result.Outcome);
        Assert.False(result.Value!.MealReminders);
        Assert.False(result.Value.DrinkReminders);
        Assert.True(result.Value.NewPlanNotices);
        Assert.True(result.Value.ProgressNotices);
        Assert.True(result.Value.IsDefault);
        await using var check = db.CreateContext();
        Assert.Equal(0, await check.NotificationPreferences.CountAsync());
    }

    [Fact]
    public async Task Saving_enables_and_disables_each_category_and_reads_back()
    {
        var db = await FakeDatabase.CreateAsync();
        var service = new NotificationCategoryPreferenceService(db);

        var saved = await service.SaveAsync(db.UserId, Request(true, true, false, false), CancellationToken.None);
        Assert.Equal(NotificationCategoryOutcome.Success, saved.Outcome);
        var read = (await service.GetAsync(db.UserId, CancellationToken.None)).Value!;
        Assert.True(read.MealReminders);
        Assert.True(read.DrinkReminders);
        Assert.False(read.NewPlanNotices);
        Assert.False(read.ProgressNotices);
        Assert.False(read.IsDefault);

        // Saving again updates the same four rows (no duplicates).
        await service.SaveAsync(db.UserId, Request(false, true, true, false), CancellationToken.None);
        await using var check = db.CreateContext();
        var rows = await check.NotificationPreferences.AsNoTracking().OrderBy(item => item.NotificationType).ToListAsync();
        Assert.Equal(["Drink", "Meal", "PlanGenerated", "Progress"], rows.Select(item => item.NotificationType));
        Assert.Equal([true, false, true, false], rows.Select(item => item.IsEnabled));
        Assert.All(rows, row => Assert.Contains(row.NotificationType, DomainRules.NotificationTypes.All));
    }

    [Fact]
    public async Task Existing_water_appointment_and_planning_rows_are_never_touched()
    {
        var db = await FakeDatabase.CreateAsync();
        await using (var seed = db.CreateContext())
        {
            seed.NotificationPreferences.Add(new NotificationPreference { UserID = db.UserId, NotificationType = "Water", IsEnabled = true, PreferredTime = new TimeOnly(9, 0) });
            seed.NotificationPreferences.Add(new NotificationPreference { UserID = db.UserId, NotificationType = "Appointment", IsEnabled = false });
            seed.NotificationPreferences.Add(new NotificationPreference { UserID = db.UserId, NotificationType = "PlanningReview", IsEnabled = true });
            await seed.SaveChangesAsync();
        }

        await new NotificationCategoryPreferenceService(db).SaveAsync(db.UserId, Request(true, false, false, true), CancellationToken.None);

        await using var check = db.CreateContext();
        var water = await check.NotificationPreferences.SingleAsync(item => item.NotificationType == "Water");
        Assert.True(water.IsEnabled);
        Assert.Equal(new TimeOnly(9, 0), water.PreferredTime);
        Assert.False((await check.NotificationPreferences.SingleAsync(item => item.NotificationType == "Appointment")).IsEnabled);
        Assert.True((await check.NotificationPreferences.SingleAsync(item => item.NotificationType == "PlanningReview")).IsEnabled);
        Assert.Equal(7, await check.NotificationPreferences.CountAsync());
    }

    [Fact]
    public async Task Each_user_sees_and_changes_only_their_own_preferences()
    {
        var db = await FakeDatabase.CreateAsync();
        var other = await db.AddUserAsync("User");
        var service = new NotificationCategoryPreferenceService(db);

        await service.SaveAsync(other, Request(true, true, false, false), CancellationToken.None);

        var mine = (await service.GetAsync(db.UserId, CancellationToken.None)).Value!;
        Assert.True(mine.IsDefault);
        Assert.False(mine.MealReminders);
        await using var check = db.CreateContext();
        Assert.Equal(0, await check.NotificationPreferences.CountAsync(item => item.UserID == db.UserId));
        Assert.Equal(4, await check.NotificationPreferences.CountAsync(item => item.UserID == other));
    }

    [Theory]
    [InlineData(null, true, true, true)]
    [InlineData(true, null, true, true)]
    [InlineData(true, true, null, true)]
    [InlineData(true, true, true, null)]
    public async Task Every_category_must_be_given(bool? meal, bool? drink, bool? plan, bool? progress)
    {
        var db = await FakeDatabase.CreateAsync();

        var result = await new NotificationCategoryPreferenceService(db).SaveAsync(
            db.UserId,
            new NotificationCategoryPreferenceRequest { MealReminders = meal, DrinkReminders = drink, NewPlanNotices = plan, ProgressNotices = progress },
            CancellationToken.None);

        Assert.Equal(NotificationCategoryOutcome.InvalidRequest, result.Outcome);
        Assert.Equal(NotificationCategoryPreferenceService.InvalidMessage, result.Message);
        await using var check = db.CreateContext();
        Assert.Equal(0, await check.NotificationPreferences.CountAsync());
    }

    [Fact]
    public async Task A_missing_body_and_unknown_fields_are_refused()
    {
        var db = await FakeDatabase.CreateAsync();
        Assert.Equal(NotificationCategoryOutcome.InvalidRequest, (await new NotificationCategoryPreferenceService(db).SaveAsync(db.UserId, null, CancellationToken.None)).Outcome);

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NotificationCategoryPreferenceRequest>(
            """{"mealReminders":true,"drinkReminders":true,"newPlanNotices":true,"progressNotices":true,"userId":"x"}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    [Theory]
    [InlineData("Dietitian")]
    [InlineData("ClinicAdmin")]
    [InlineData("Admin")]
    public async Task Only_regular_users_have_these_preferences(string role)
    {
        var db = await FakeDatabase.CreateAsync();
        var userId = await db.AddUserAsync(role);
        var service = new NotificationCategoryPreferenceService(db);

        Assert.Equal(NotificationCategoryOutcome.UnsupportedRole, (await service.GetAsync(userId, CancellationToken.None)).Outcome);
        Assert.Equal(NotificationCategoryOutcome.UnsupportedRole, (await service.SaveAsync(userId, Request(true, true, true, true), CancellationToken.None)).Outcome);
        Assert.Equal(NotificationCategoryOutcome.NotFound, (await service.GetAsync(Guid.NewGuid(), CancellationToken.None)).Outcome);
        await using var check = db.CreateContext();
        Assert.Equal(0, await check.NotificationPreferences.CountAsync());
    }

    [Fact]
    public void Controller_requires_authentication_and_takes_identity_only_from_the_token()
    {
        Assert.NotNull(typeof(NotificationPreferencesController).GetCustomAttribute<AuthorizeAttribute>());
        Assert.Equal("api/account/notification-preferences", typeof(NotificationPreferencesController).GetCustomAttribute<RouteAttribute>()!.Template);
        var save = typeof(NotificationPreferencesController).GetMethod(nameof(NotificationPreferencesController.Save))!;
        Assert.DoesNotContain(save.GetParameters(), parameter => parameter.ParameterType == typeof(Guid));
        Assert.NotNull(typeof(NotificationCategoryPreferenceRequest).GetCustomAttribute<JsonUnmappedMemberHandlingAttribute>());
        Assert.Equal(["Meal", "Drink", "PlanGenerated", "Progress"], NotificationCategoryPreferenceService.Categories);
    }

    private sealed class FakeDatabase : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<FakeDatabase> CreateAsync()
        {
            var database = new FakeDatabase();
            await database.AddUserAsync("User", database.UserId);
            return database;
        }

        public async Task<Guid> AddUserAsync(string role, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = CreateContext();
            db.Users.Add(new User { UserID = userId, FullName = role + " account", Email = $"{userId:N}@example.test", Role = role, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            return userId;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }
}
