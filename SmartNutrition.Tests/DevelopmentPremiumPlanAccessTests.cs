using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// Development-only Premium allowlist for PlanAccess. Uses in-memory DB only.
/// </summary>
public class DevelopmentPremiumPlanAccessTests
{
    private static readonly DateOnly Today = new(2026, 11, 19);
    private static readonly Guid FreePlanId = Guid.Parse("f0000001-0000-4000-8000-000000000000");
    private static readonly Guid PremiumPlanId = Guid.Parse("f0000002-0000-4000-8000-000000000000");

    [Fact]
    public async Task Development_enabled_allowlisted_userId_gets_Premium_entitlements()
    {
        var (db, userId) = await CreateDbAsync("tester@example.test");
        var gate = Gate(
            Environments.Development,
            enabled: true,
            userIds: [userId.ToString("D")],
            emails: []);

        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None, gate);

        Assert.True(access.IsPremium);
        Assert.Equal("Premium", access.PlanCode);
        Assert.Equal("Advanced", access.For("RestaurantRecommendations").AccessMode);
        Assert.Equal("Optimized", access.For("GroceryList").AccessMode);
        Assert.Equal("Included", access.For("MultiDayPlanEditing").AccessMode);
        Assert.Empty(await db.Subscriptions.Where(item => item.UserID == userId).ToListAsync());
    }

    [Fact]
    public async Task Development_enabled_non_allowlisted_user_stays_Free()
    {
        var (db, userId) = await CreateDbAsync("tester@example.test");
        var otherId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");
        var gate = Gate(Environments.Development, true, [otherId.ToString("D")], ["other@example.test"]);

        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None, gate);

        Assert.False(access.IsPremium);
        Assert.Equal("Free", access.PlanCode);
        Assert.Equal("Limited", access.For("RestaurantRecommendations").AccessMode);
    }

    [Fact]
    public async Task Development_disabled_stays_Free_even_when_allowlisted()
    {
        var (db, userId) = await CreateDbAsync("tester@example.test");
        var gate = Gate(Environments.Development, enabled: false, userIds: [userId.ToString()], emails: ["tester@example.test"]);

        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None, gate);

        Assert.False(access.IsPremium);
        Assert.Equal("Free", access.PlanCode);
    }

    [Fact]
    public async Task Production_enabled_allowlisted_never_overrides()
    {
        var (db, userId) = await CreateDbAsync("tester@example.test");
        var gate = Gate("Production", enabled: true, userIds: [userId.ToString("D")], emails: ["tester@example.test"]);

        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None, gate);

        Assert.False(access.IsPremium);
        Assert.Equal("Free", access.PlanCode);
    }

    [Fact]
    public async Task Staging_enabled_allowlisted_never_overrides()
    {
        var (db, userId) = await CreateDbAsync("tester@example.test");
        var gate = Gate("Staging", enabled: true, userIds: [userId.ToString("D")], emails: ["tester@example.test"]);

        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None, gate);

        Assert.False(access.IsPremium);
        Assert.Equal("Free", access.PlanCode);
    }

    [Fact]
    public async Task Email_allowlist_matches_case_insensitively_exact_only()
    {
        var (db, userId) = await CreateDbAsync("Tester@Example.Test");
        var gate = Gate(Environments.Development, true, userIds: [], emails: ["tester@example.test"]);

        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None, gate);

        Assert.True(access.IsPremium);
        Assert.Equal("Advanced", access.For("RestaurantRecommendations").AccessMode);
    }

    [Fact]
    public async Task Partial_email_or_userId_does_not_match()
    {
        var (db, userId) = await CreateDbAsync("tester@example.test");
        var partialId = userId.ToString("D")[..8];
        var gate = Gate(
            Environments.Development,
            true,
            userIds: [partialId],
            emails: ["tester@", "example.test", "tester@example"]);

        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None, gate);

        Assert.False(access.IsPremium);
        Assert.False(PlanAccess.IsAllowlistedUserId(userId, [partialId]));
        Assert.False(await PlanAccess.IsAllowlistedEmailAsync(
            db, userId, ["tester@", "example.test"], CancellationToken.None));
    }

    [Fact]
    public async Task Missing_Premium_entitlements_fail_closed_to_Free()
    {
        var name = "dev-premium-missing-" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name).Options;
        await using var db = new ApplicationDbContext(options);
        var userId = Guid.NewGuid();
        db.Users.Add(new User
        {
            UserID = userId,
            FullName = "No Premium Rows",
            Email = "nopremium@example.test",
            Role = "User",
        });
        // Seed only Free plan + Free entitlements (no Premium plan/entitlements).
        db.SubscriptionPlans.Add(new SubscriptionPlan
        {
            SubscriptionPlanID = FreePlanId,
            Code = "Free",
            Name = "Free",
        });
        db.PlanEntitlements.Add(new PlanEntitlement
        {
            EntitlementID = Guid.NewGuid(),
            SubscriptionPlanID = FreePlanId,
            FeatureCode = "RestaurantRecommendations",
            AccessMode = "Limited",
            UsageLimit = null,
        });
        await db.SaveChangesAsync();

        var gate = Gate(Environments.Development, true, [userId.ToString("D")], []);
        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None, gate);

        Assert.False(access.IsPremium);
        Assert.Equal("Free", access.PlanCode);
    }

    [Fact]
    public async Task Real_Premium_subscription_still_works_without_override()
    {
        var (db, userId) = await CreateDbAsync("subscriber@example.test");
        db.Subscriptions.Add(new Subscription
        {
            SubscriptionID = Guid.NewGuid(),
            UserID = userId,
            SubscriptionPlanID = PremiumPlanId,
            StartDate = Today.AddDays(-1),
            EndDate = Today.AddDays(30),
            Status = "Active",
        });
        await db.SaveChangesAsync();

        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None);

        Assert.True(access.IsPremium);
        Assert.Equal("Advanced", access.For("RestaurantRecommendations").AccessMode);
        Assert.Equal("Advanced", access.For("AdaptiveMealPlan").AccessMode);
        Assert.Equal("Included", access.For("AiAssistant").AccessMode);
    }

    [Fact]
    public async Task Development_override_does_not_replace_existing_Premium_subscription_resolution()
    {
        var (db, userId) = await CreateDbAsync("subscriber@example.test");
        db.Subscriptions.Add(new Subscription
        {
            SubscriptionID = Guid.NewGuid(),
            UserID = userId,
            SubscriptionPlanID = PremiumPlanId,
            StartDate = Today.AddDays(-1),
            EndDate = Today.AddDays(30),
            Status = "Active",
        });
        await db.SaveChangesAsync();

        // Even with override disabled / empty allowlist, real Premium remains.
        var gate = Gate(Environments.Development, enabled: false, userIds: [], emails: []);
        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None, gate);
        Assert.True(access.IsPremium);
    }

    [Fact]
    public async Task All_Premium_feature_modes_match_seeded_PlanEntitlements()
    {
        var (db, userId) = await CreateDbAsync("full@example.test");
        var gate = Gate(Environments.Development, true, [userId.ToString("D")], []);
        var access = await PlanAccess.LoadAsync(db, userId, Today, CancellationToken.None, gate);

        Assert.Equal("Included", access.For("NutritionAssessment").AccessMode);
        Assert.Equal("Included", access.For("BasicMealPlan").AccessMode);
        Assert.Equal("Included", access.For("DailyMealSwap").AccessMode);
        Assert.Equal("Included", access.For("MultipleMealSwaps").AccessMode);
        Assert.Equal("Included", access.For("MultiDayPlanEditing").AccessMode);
        Assert.Equal("Included", access.For("AiAssistant").AccessMode);
        Assert.Equal("Included", access.For("FoodPhotoAnalysis").AccessMode);
        Assert.Equal("Advanced", access.For("AdaptiveMealPlan").AccessMode);
        Assert.Equal("Optimized", access.For("GroceryList").AccessMode);
        Assert.Equal("Advanced", access.For("RestaurantRecommendations").AccessMode);
        Assert.Equal("Advanced", access.For("BudgetOptimization").AccessMode);
        Assert.Equal("Detailed", access.For("ProgressAnalytics").AccessMode);
        Assert.Equal("Included", access.For("WeeklyNutritionReport").AccessMode);
    }

    private static DevelopmentPremiumGate Gate(
        string environment,
        bool enabled,
        IEnumerable<string> userIds,
        IEnumerable<string> emails) =>
        new(
            environment,
            new DevelopmentPremiumOptions
            {
                Enabled = enabled,
                AllowedUserIds = userIds.ToList(),
                AllowedEmails = emails.ToList(),
            });

    private static async Task<(ApplicationDbContext Db, Guid UserId)> CreateDbAsync(string email)
    {
        var name = "dev-premium-" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name).Options;
        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var userId = Guid.NewGuid();
        db.Users.Add(new User
        {
            UserID = userId,
            FullName = "Dev Premium Tester",
            Email = email,
            Role = "User",
        });
        await db.SaveChangesAsync();
        return (db, userId);
    }
}
