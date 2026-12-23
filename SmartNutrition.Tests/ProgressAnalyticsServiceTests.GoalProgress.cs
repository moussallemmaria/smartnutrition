using SmartNutrition.Data;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-081 Goal Progress: current and historical progress toward the selected goal, for Free and Premium users.
public partial class ProgressAnalyticsServiceTests
{
    [Fact]
    public async Task FR081_Free_users_get_current_goal_progress_without_goal_changes()
    {
        var database = await TestDb.CreateAsync();
        await database.AddProgressAsync(BeirutToday.AddDays(-40), 74m);
        await database.AddProgressAsync(BeirutToday.AddDays(-2), 71.5m);

        var result = await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None);

        Assert.False(result.Value!.Access.IsDetailed);
        var current = result.Value.GoalProgress!.Current;
        Assert.True(current.IsCurrent);
        Assert.Equal("LoseWeight", current.Goal);
        Assert.Null(current.StartedOn);
        Assert.Equal(74m, current.StartWeightKg);
        Assert.Equal(71.5m, current.LatestWeightKg);
        Assert.Equal(-2.5m, current.WeightChangeKg);
        Assert.Equal(2, current.WeightRecordCount);
        Assert.True(current.HasEnoughData);
        Assert.Contains("aligns with a lose-weight goal", current.Interpretation);
        Assert.Empty(result.Value.GoalProgress.History);
    }

    [Fact]
    public async Task FR081_no_progress_records_says_more_weights_are_needed_and_invents_nothing()
    {
        var database = await TestDb.CreateAsync();

        var goal = (await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None)).Value!.GoalProgress!;

        Assert.False(goal.Current.HasEnoughData);
        Assert.Null(goal.Current.StartWeightKg);
        Assert.Null(goal.Current.LatestWeightKg);
        Assert.Null(goal.Current.WeightChangeKg);
        Assert.Equal(0, goal.Current.WeightRecordCount);
        Assert.Equal("At least two recorded progress weights are needed to interpret goal progress.", goal.Current.Interpretation);
    }

    [Fact]
    public async Task FR081_goal_changes_split_history_into_periods_newest_first()
    {
        var database = await TestDb.CreateAsync();
        await database.AddProgressAsync(BeirutToday.AddDays(-60), 68m);
        await database.AddProgressAsync(BeirutToday.AddDays(-45), 69.5m);
        await database.AddProgressAsync(BeirutToday.AddDays(-30), 72m);   // day of the change → new goal
        await database.AddProgressAsync(BeirutToday.AddDays(-5), 70m);
        await using (var db = database.CreateContext())
        {
            db.GoalChanges.Add(new GoalChange
            {
                GoalChangeID = Guid.NewGuid(),
                UserID = database.UserId,
                PreviousGoal = "GainWeight",
                NewGoal = "LoseWeight",
                ChangedAt = BeirutToday.AddDays(-30).ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc),
            });
            // Another user's change must never appear.
            db.GoalChanges.Add(new GoalChange
            {
                GoalChangeID = Guid.NewGuid(),
                UserID = Guid.NewGuid(),
                PreviousGoal = "MaintainWeight",
                NewGoal = "ImproveBodyComposition",
                ChangedAt = BeirutToday.AddDays(-10).ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc),
            });
            await db.SaveChangesAsync();
        }

        var goal = (await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None)).Value!.GoalProgress!;

        Assert.Equal("LoseWeight", goal.Current.Goal);
        Assert.Equal(BeirutToday.AddDays(-30), goal.Current.StartedOn);
        Assert.Null(goal.Current.EndedOn);
        // Starts from the last weight before the goal began (69.5), latest 70.
        Assert.Equal(69.5m, goal.Current.StartWeightKg);
        Assert.Equal(70m, goal.Current.LatestWeightKg);
        Assert.Equal(0.5m, goal.Current.WeightChangeKg);
        Assert.Equal(2, goal.Current.WeightRecordCount);

        var earlier = Assert.Single(goal.History);
        Assert.False(earlier.IsCurrent);
        Assert.Equal("GainWeight", earlier.Goal);
        Assert.Null(earlier.StartedOn);
        Assert.Equal(BeirutToday.AddDays(-31), earlier.EndedOn);
        Assert.Equal(68m, earlier.StartWeightKg);
        Assert.Equal(69.5m, earlier.LatestWeightKg);
        Assert.Equal(1.5m, earlier.WeightChangeKg);
        Assert.Contains("aligns with a gain-weight goal", earlier.Interpretation);
        Assert.DoesNotContain(goal.History, period => period.Goal == "ImproveBodyComposition" || period.Goal == "MaintainWeight");
    }

    [Fact]
    public void FR081_change_dates_use_the_local_calendar_and_same_day_changes_collapse()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Beirut");
        var user = Guid.NewGuid();
        var lateUtc = new DateTime(2026, 11, 9, 23, 30, 0, DateTimeKind.Utc); // 2026-11-10 01:30 in Beirut
        var changes = new[]
        {
            new GoalChange { GoalChangeID = Guid.NewGuid(), UserID = user, PreviousGoal = "MaintainWeight", NewGoal = "GainWeight", ChangedAt = lateUtc },
            new GoalChange { GoalChangeID = Guid.NewGuid(), UserID = user, PreviousGoal = "GainWeight", NewGoal = "LoseWeight", ChangedAt = lateUtc.AddHours(2) },
        };

        var goal = ProgressAnalyticsService.BuildGoalProgress("LoseWeight", changes, [], zone);

        Assert.Equal(new DateOnly(2026, 11, 10), goal.Current.StartedOn);
        // The GainWeight period had no day of its own, so only MaintainWeight remains in history.
        var earlier = Assert.Single(goal.History);
        Assert.Equal("MaintainWeight", earlier.Goal);
        Assert.Equal(new DateOnly(2026, 11, 9), earlier.EndedOn);
    }

    [Fact]
    public async Task FR081_Premium_keeps_Detailed_and_also_gets_goal_progress()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.AddProgressAsync(BeirutToday.AddDays(-20), 75m);
        await database.AddProgressAsync(BeirutToday.AddDays(-1), 74m);

        var value = (await database.CreateService(Now).GetAnalyticsAsync(database.UserId, 7, CancellationToken.None)).Value!;

        Assert.NotNull(value.Detailed!.GoalProgress);
        Assert.Equal(-1m, value.GoalProgress!.Current.WeightChangeKg);
        Assert.Equal(value.Detailed.GoalProgress.WeightChangeKg, value.GoalProgress.Current.WeightChangeKg);
    }
}
