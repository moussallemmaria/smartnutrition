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

    [Theory]
    [InlineData(2000)]
    [InlineData(2275)]
    [InlineData(2775)]
    [InlineData(2800)]
    [InlineData(1999)]
    public void Non_divisible_targets_still_sum_exactly_to_target(int targetMl)
    {
        var amounts = WaterOccasionSchedule.PortionAmountsMl(targetMl);
        Assert.Equal(WaterOccasionSchedule.OccasionCount(targetMl), amounts.Length);
        Assert.Equal(targetMl, amounts.Sum());
    }

    [Fact]
    public void Planned_amounts_cover_only_remaining_target_after_completed_volume()
    {
        var planned = Enumerable.Range(0, 11)
            .Select(index => WaterOccasionSchedule.PlannedAmountForIndex(2800, 231, 11, index))
            .ToArray();
        Assert.Equal(2800 - 231, planned.Sum());
        Assert.All(planned, amount => Assert.True(amount >= 0));
    }
}
