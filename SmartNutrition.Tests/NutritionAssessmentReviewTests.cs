using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using Xunit;

namespace SmartNutrition.Tests;

// FR-009 pure review rules.
public class NutritionAssessmentReviewTests
{
    private static readonly NutritionCalculationInput BaseInput = new(
        AgeYears: 30,
        Gender: "Female",
        HeightCm: 165m,
        WeightKg: 65m,
        ActivityLevel: "ModeratelyActive",
        Goal: "LoseWeight",
        WorkoutType: "Mixed");

    [Fact]
    public void Same_inputs_produce_no_changes()
    {
        var result = Calculate(BaseInput);
        var changes = NutritionAssessmentReview.Compare(Store(result), result);
        Assert.NotNull(changes);
        Assert.Empty(changes!);
    }

    [Fact]
    public void Different_inputs_list_previous_and_current_values()
    {
        var stored = Store(Calculate(BaseInput));
        var current = Calculate(BaseInput with { WeightKg = 75m });

        var changes = NutritionAssessmentReview.Compare(stored, current)!;

        var bmi = Assert.Single(changes, change => change.Metric == "estimatedBmi");
        Assert.Equal(stored.EstimatedBMI, bmi.Previous);
        Assert.Equal(current.Bmi, bmi.Current);
        Assert.Null(bmi.Unit);
        Assert.Equal("kcal", Assert.Single(changes, change => change.Metric == "calorieTarget").Unit);
    }

    [Fact]
    public void Uncalculable_current_profile_returns_null()
    {
        Assert.Null(NutritionAssessmentReview.Compare(Store(Calculate(BaseInput)), null));
    }

    [Fact]
    public void No_blockers_when_everything_is_ready()
    {
        Assert.Empty(NutritionAssessmentReview.FindPlanBlockers(true, true, false, false));
    }

    [Fact]
    public void Each_blocker_is_reported()
    {
        var codes = NutritionAssessmentReview.FindPlanBlockers(false, true, true, true)
            .Select(blocker => blocker.Code)
            .ToList();

        Assert.Equal(
            [
                NutritionAssessmentReview.BlockerCodes.ProfileIncomplete,
                NutritionAssessmentReview.BlockerCodes.AssessmentOutdated,
                NutritionAssessmentReview.BlockerCodes.DietitianReviewRequired
            ],
            codes);
    }

    [Fact]
    public void Missing_assessment_replaces_the_outdated_blocker()
    {
        var blocker = Assert.Single(NutritionAssessmentReview.FindPlanBlockers(true, false, true, false));
        Assert.Equal(NutritionAssessmentReview.BlockerCodes.NoAssessment, blocker.Code);
    }

    private static NutritionCalculationResult Calculate(NutritionCalculationInput input) =>
        new NutritionCalculator().Calculate(input).Result!;

    private static NutritionAssessment Store(NutritionCalculationResult result) => new()
    {
        AssessmentID = Guid.NewGuid(),
        UserID = Guid.NewGuid(),
        EstimatedBMI = result.Bmi,
        EstimatedBMR = result.BmrKcal,
        EstimatedTDEE = result.TdeeKcal,
        CalorieTarget = result.CalorieTargetKcal,
        ProteinTargetG = result.ProteinTargetG,
        CarbTargetG = result.CarbTargetG,
        FatTargetG = result.FatTargetG,
        WaterTargetMl = result.WaterTargetMl,
        NutritionalDirection = result.NutritionalDirection
    };
}
