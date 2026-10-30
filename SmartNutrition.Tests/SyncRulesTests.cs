using SmartNutrition.Data;
using SmartNutrition.Sync;
using Xunit;

namespace SmartNutrition.Tests;

public class SyncRulesTests
{
    private static readonly DateOnly Today = new(2026, 10, 30);

    [Fact]
    public void Current_plan_is_the_active_plan_covering_today()
    {
        var older = Plan(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), "Active");
        var newer = Plan(new DateOnly(2026, 10, 20), new DateOnly(2026, 11, 20), "Active");
        var draft = Plan(new DateOnly(2026, 10, 28), new DateOnly(2026, 11, 28), "Draft");
        var finished = Plan(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), "Active");

        var selected = SyncRules.SelectCurrentPlan([draft, finished, older, newer], Today);

        Assert.Equal(newer.PlanID, selected?.PlanID);
    }

    [Fact]
    public void No_plan_covers_today()
    {
        var selected = SyncRules.SelectCurrentPlan(
            [Plan(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), "Active")],
            Today);

        Assert.Null(selected);
    }

    [Fact]
    public void Latest_progress_is_the_newest_recorded_day()
    {
        var older = new ProgressRecord { ProgressID = Guid.NewGuid(), RecordedOn = new DateOnly(2026, 10, 1) };
        var newer = new ProgressRecord { ProgressID = Guid.NewGuid(), RecordedOn = new DateOnly(2026, 10, 29) };

        var selected = SyncRules.SelectLatestProgress([older, newer]);

        Assert.Equal(newer.ProgressID, selected?.ProgressID);
    }

    private static MealPlan Plan(DateOnly start, DateOnly end, string status) => new()
    {
        PlanID = Guid.NewGuid(),
        StartDate = start,
        EndDate = end,
        Status = status
    };
}
