using SmartNutrition.Tracking;
using Xunit;

namespace SmartNutrition.Tests;

public class WorkoutTrackingRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    [Theory]
    [InlineData("Cardio")]
    [InlineData("Legs")]
    [InlineData("UpperBody")]
    [InlineData("FullBody")]
    public void Required_srs_workout_types_are_accepted(string type)
    {
        var result = WorkoutTrackingRules.ValidateCreate("2026-12-04", type, Today);
        Assert.True(result.Succeeded);
        Assert.Equal(type, result.Value!.Value.WorkoutType);
    }

    [Fact]
    public void Invalid_type_future_date_and_steps_alias_are_rejected()
    {
        Assert.False(WorkoutTrackingRules.ValidateCreate("2026-12-04", "Steps", Today).Succeeded);
        Assert.False(WorkoutTrackingRules.ValidateCreate("2026-12-04", "Strength", Today).Succeeded);
        Assert.False(WorkoutTrackingRules.ValidateCreate("2026-12-05", "Cardio", Today).Succeeded);
        Assert.False(WorkoutTrackingRules.ValidateCreate("bad", "Cardio", Today).Succeeded);
    }

    [Fact]
    public void Lookback_limit_is_enforced()
    {
        var tooOld = Today.AddDays(-(WorkoutTrackingRules.MaxLookbackDays + 1));
        Assert.False(WorkoutTrackingRules.ValidateCreate(
            tooOld.ToString("yyyy-MM-dd"),
            "Legs",
            Today).Succeeded);
    }
}
