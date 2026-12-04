using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

public class WaterOccasionScheduleTests
{
    [Fact]
    public void Portions_sum_to_target_and_stay_within_glass_bounds()
    {
        var amounts = WaterOccasionSchedule.PortionAmountsMl(2000);
        Assert.Equal(8, amounts.Length);
        Assert.Equal(2000, amounts.Sum());
        Assert.All(amounts, amount => Assert.True(amount > 0));
    }

    [Fact]
    public void Resolve_prefers_plan_day_target_then_assessment_then_fallback()
    {
        Assert.Equal(1800, WaterOccasionSchedule.ResolveTargetMl(1800, 2200));
        Assert.Equal(2200, WaterOccasionSchedule.ResolveTargetMl(null, 2200));
        Assert.Equal(WaterOccasionSchedule.FallbackTargetMl, WaterOccasionSchedule.ResolveTargetMl(null, 0));
    }

    [Fact]
    public void Occasion_count_clamps_between_one_and_twelve()
    {
        Assert.Equal(1, WaterOccasionSchedule.OccasionCount(100));
        Assert.Equal(12, WaterOccasionSchedule.OccasionCount(10_000));
    }
}
