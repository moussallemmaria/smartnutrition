using SmartNutrition.Tracking;
using Xunit;

namespace SmartNutrition.Tests;

public class ActivityTrackingRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    [Fact]
    public void Valid_phone_sync_is_accepted()
    {
        var result = ActivityTrackingRules.ValidateSync("2026-12-04", 4500, "Phone", Today);
        Assert.True(result.Succeeded);
        Assert.Equal(4500, result.Value!.Value.Steps);
        Assert.Equal("Phone", result.Value.Value.Source);
    }

    [Fact]
    public void Future_dates_and_manual_source_are_rejected()
    {
        Assert.False(ActivityTrackingRules.ValidateSync("2026-12-05", 100, "Phone", Today).Succeeded);
        Assert.False(ActivityTrackingRules.ValidateSync("2026-12-04", 100, "Manual", Today).Succeeded);
        Assert.False(ActivityTrackingRules.ValidateSync("2026-12-04", -1, "Phone", Today).Succeeded);
        Assert.False(ActivityTrackingRules.ValidateSync("2026-12-04", ActivityTrackingRules.MaxStepsPerDay + 1, "Phone", Today).Succeeded);
        Assert.False(ActivityTrackingRules.ValidateSync("not-a-date", 10, "Phone", Today).Succeeded);
    }

    [Fact]
    public void Lookback_limit_is_enforced()
    {
        var tooOld = Today.AddDays(-(ActivityTrackingRules.MaxLookbackDays + 1));
        Assert.False(ActivityTrackingRules.ValidateSync(
            tooOld.ToString("yyyy-MM-dd"),
            10,
            "FitnessService",
            Today).Succeeded);
    }
}
