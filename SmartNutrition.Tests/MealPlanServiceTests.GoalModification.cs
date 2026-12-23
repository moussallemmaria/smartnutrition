using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Profile;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Profiles;
using Xunit;

namespace SmartNutrition.Tests;

// FR-082 Goal Modification: the real ProfileService, NutritionAssessmentService and MealPlanService on the
// in-memory fixture. A goal change is saved, recorded in GoalChanges, makes the assessment outdated (plan blocked),
// and a recalculated assessment then allows a new plan built from the new targets.
public partial class MealPlanServiceTests
{
    private static ProfileRequest GoalRequest(string? goal) => new()
    {
        FullName = "Plan Tester",
        DateOfBirth = new DateOnly(1996, 5, 1),
        Gender = "Female",
        HeightCm = 165m,
        WeightKg = 65m,
        ActivityLevel = "ModeratelyActive",
        WorkoutType = "Mixed",
        Goal = goal,
        PreferredMealsPerDay = 3,
        TimeZone = "Asia/Beirut",
        AllergenIds = [],
        DietaryPreferenceIds = [],
        CuisineIds = [],
        FoodDislikes = [],
        MedicalConditions = [],
    };

    private static ProfileService Profiles(TestDatabase database) => new(database, new FixedTimeProvider(ClockNow));

    [Fact]
    public async Task FR082_changing_the_goal_saves_it_and_records_one_goal_change()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);

        var saved = await Profiles(database).SaveAsync(database.UserId, null, GoalRequest("GainWeight"), CancellationToken.None);

        Assert.Equal(ProfileOutcome.Success, saved.Outcome);
        Assert.Equal("GainWeight", saved.Value!.Goal);
        await using var db = database.CreateContext();
        Assert.Equal("GainWeight", (await db.UserProfiles.SingleAsync(item => item.UserID == database.UserId)).Goal);
        var change = await db.GoalChanges.SingleAsync();
        Assert.Equal(database.UserId, change.UserID);
        Assert.Equal("LoseWeight", change.PreviousGoal);
        Assert.Equal("GainWeight", change.NewGoal);
        Assert.Equal(ClockNow.UtcDateTime, change.ChangedAt);
    }

    [Fact]
    public async Task FR082_saving_the_same_goal_records_nothing_and_history_is_kept_across_changes()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var profiles = Profiles(database);

        await profiles.SaveAsync(database.UserId, null, GoalRequest("LoseWeight"), CancellationToken.None);
        await using (var db = database.CreateContext())
        {
            Assert.Equal(0, await db.GoalChanges.CountAsync());
        }

        await profiles.SaveAsync(database.UserId, null, GoalRequest("MaintainWeight"), CancellationToken.None);
        await profiles.SaveAsync(database.UserId, null, GoalRequest("ImproveBodyComposition"), CancellationToken.None);

        await using var read = database.CreateContext();
        var history = await read.GoalChanges.OrderBy(item => item.NewGoal == "MaintainWeight" ? 0 : 1).ToListAsync();
        Assert.Equal(2, history.Count);
        Assert.Equal(("LoseWeight", "MaintainWeight"), (history[0].PreviousGoal, history[0].NewGoal));
        Assert.Equal(("MaintainWeight", "ImproveBodyComposition"), (history[1].PreviousGoal, history[1].NewGoal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("BecomeFamous")]
    public void FR082_an_unsupported_goal_is_refused_by_request_validation(string? goal)
    {
        var request = GoalRequest(goal);
        var results = new List<ValidationResult>();

        var valid = Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);

        Assert.False(valid);
        Assert.Contains(results, result => result.MemberNames.Contains("goal") && result.ErrorMessage == "Choose your goal.");
    }

    [Fact]
    public async Task FR082_one_users_goal_change_never_touches_another_user()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var otherUser = await database.AddUserAsync();

        await Profiles(database).SaveAsync(database.UserId, null, GoalRequest("GainWeight"), CancellationToken.None);

        await using var db = database.CreateContext();
        Assert.Equal("LoseWeight", (await db.UserProfiles.SingleAsync(item => item.UserID == otherUser)).Goal);
        Assert.DoesNotContain(await db.GoalChanges.ToListAsync(), item => item.UserID == otherUser);
    }

    [Fact]
    public async Task FR082_goal_change_updates_planning_inputs_and_allows_a_new_assessment_and_plan()
    {
        var database = await TestDatabase.CreateAsync(withAssessment: true);
        var assessments = new NutritionAssessmentService(database, new FixedTimeProvider(ClockNow), new NutritionCalculator());
        var before = (await assessments.GetLatestAsync(database.UserId, CancellationToken.None)).Value!;

        await Profiles(database).SaveAsync(database.UserId, null, GoalRequest("GainWeight"), CancellationToken.None);

        // The old assessment no longer matches the profile, so automatic planning waits for a new one.
        var outdated = (await assessments.GetLatestAsync(database.UserId, CancellationToken.None)).Value!;
        Assert.True(outdated.IsOutdated);
        Assert.Contains(outdated.Changes, change => change.Metric == "calorieTarget");
        var blocked = await database.CreateService().GenerateAsync(database.UserId, 7, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Blocked, blocked.Outcome);
        Assert.Contains(blocked.Blockers, blocker => blocker.Code == "AssessmentOutdated");

        // A new assessment uses the new goal, then a new plan is generated from it. A minute later, as on a device,
        // so "latest" is unambiguous with the fixed test clock.
        var later = ClockNow.AddMinutes(1);
        var recalculated = await new NutritionAssessmentService(database, new FixedTimeProvider(later), new NutritionCalculator()).CalculateAndPersistAsync(database.UserId, CancellationToken.None);
        Assert.Equal(NutritionAssessmentOutcome.Success, recalculated.Outcome);
        Assert.True(recalculated.Value!.CalorieTarget > before.CalorieTarget);

        var plan = await database.CreateService(later).GenerateAsync(database.UserId, 7, CancellationToken.None);
        Assert.True(plan.Outcome == MealPlanOutcome.Success, string.Join("; ", plan.Blockers.Select(item => item.Code + ": " + item.Message)));
        await using var db = database.CreateContext();
        var stored = await db.MealPlans.SingleAsync(item => item.UserID == database.UserId);
        Assert.Equal(recalculated.Value.AssessmentId, stored.AssessmentID);
        // The earlier assessment and the goal history stay available.
        Assert.Equal(2, await db.NutritionAssessments.CountAsync(item => item.UserID == database.UserId));
        Assert.Equal(1, await db.GoalChanges.CountAsync(item => item.UserID == database.UserId));
    }
}
