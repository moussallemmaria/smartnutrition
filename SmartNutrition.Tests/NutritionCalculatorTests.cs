using SmartNutrition.Nutrition;
using Xunit;

namespace SmartNutrition.Tests;

public class NutritionCalculatorTests
{
    private readonly NutritionCalculator _calculator = new();

    [Fact]
    public void Bmi_bmr_tdee_macros_and_water_match_documented_defaults()
    {
        // Female, 30y, 165 cm, 65 kg, moderately active, lose weight.
        var outcome = _calculator.Calculate(new NutritionCalculationInput(
            AgeYears: 30,
            Gender: "Female",
            HeightCm: 165m,
            WeightKg: 65m,
            ActivityLevel: "ModeratelyActive",
            Goal: "LoseWeight",
            WorkoutType: "Mixed"));

        Assert.True(outcome.Succeeded);
        Assert.NotNull(outcome.Result);
        var result = outcome.Result!;
        Assert.Equal(23.9m, result.Bmi);
        Assert.Equal("Normal range", result.BmiCategory);
        Assert.Equal(1370m, result.BmrKcal);
        Assert.Equal(1.55m, result.ActivityFactor);
        Assert.Equal(2124m, result.TdeeKcal);
        Assert.Equal(1624m, result.CalorieTargetKcal);
        Assert.Equal(121.8m, result.ProteinTargetG);
        Assert.Equal(162.4m, result.CarbTargetG);
        Assert.Equal(54.1m, result.FatTargetG);
        // 65 kg × 35 + ModeratelyActive (+500) = 2775
        Assert.Equal(2775, result.WaterTargetMl);
        Assert.Contains("calorie deficit", result.NutritionalDirection, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("estimate", result.Disclaimer, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(NutritionAssessmentAssumptions.BmrEquation, result.BmrEquation);
    }

    [Fact]
    public void Male_mifflin_st_jeor_and_maintain_calories()
    {
        var outcome = _calculator.Calculate(new NutritionCalculationInput(
            25, "Male", 180m, 80m, "Sedentary", "MaintainWeight"));

        Assert.True(outcome.Succeeded);
        Assert.NotNull(outcome.Result);
        var result = outcome.Result!;
        Assert.Equal(1805m, result.BmrKcal);
        Assert.Equal(2166m, result.TdeeKcal);
        Assert.Equal(2166m, result.CalorieTargetKcal);
        // 80 kg × 35 + Sedentary (+0) = 2800
        Assert.Equal(2800, result.WaterTargetMl);
        Assert.Equal(24.7m, result.Bmi);
    }

    [Theory]
    [InlineData("Sedentary", 1.2)]
    [InlineData("LightlyActive", 1.375)]
    [InlineData("ModeratelyActive", 1.55)]
    [InlineData("VeryActive", 1.725)]
    [InlineData("ExtraActive", 1.9)]
    public void Activity_factors_are_applied(string activity, decimal factor)
    {
        var outcome = _calculator.Calculate(new NutritionCalculationInput(
            30, "Female", 165m, 65m, activity, "MaintainWeight"));
        Assert.True(outcome.Succeeded);
        Assert.Equal(factor, outcome.Result!.ActivityFactor);
        Assert.Equal(Math.Round(1370m * factor, 0, MidpointRounding.AwayFromZero), outcome.Result.TdeeKcal);
    }

    [Theory]
    [InlineData("Sedentary", 2275)]
    [InlineData("LightlyActive", 2525)]
    [InlineData("ModeratelyActive", 2775)]
    [InlineData("VeryActive", 3025)]
    [InlineData("ExtraActive", 3275)]
    public void Water_target_combines_weight_baseline_and_activity_extra(string activity, int expectedMl)
    {
        var outcome = _calculator.Calculate(new NutritionCalculationInput(
            30, "Female", 165m, 65m, activity, "MaintainWeight"));
        Assert.True(outcome.Succeeded);
        Assert.Equal(expectedMl, outcome.Result!.WaterTargetMl);
        Assert.Equal(
            NutritionCalculator.EstimateWaterMl(65m, activity),
            outcome.Result.WaterTargetMl);
    }

    [Fact]
    public void Calorie_safety_floor_prevents_extreme_restriction()
    {
        // Very small TDEE-like path: sedentary short female with large deficit request.
        var floored = NutritionCalculator.ApplyGoalAndSafetyFloor(1400m, "LoseWeight", "Female");
        Assert.Equal(1200m, floored);

        var maleFloor = NutritionCalculator.ApplyGoalAndSafetyFloor(1600m, "LoseWeight", "Male");
        Assert.Equal(1500m, maleFloor);
    }

    [Fact]
    public void Unit_conversion_height_cm_to_meters_for_bmi()
    {
        // 70 kg / (1.75 m)^2 = 22.857… → 22.9
        var outcome = _calculator.Calculate(new NutritionCalculationInput(
            28, "Male", 175m, 70m, "LightlyActive", "MaintainWeight"));
        Assert.Equal(22.9m, outcome.Result!.Bmi);
    }

    [Theory]
    [InlineData(17)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Underage_is_rejected(int age)
    {
        var outcome = _calculator.Calculate(new NutritionCalculationInput(
            age, "Female", 165m, 65m, "Sedentary", "MaintainWeight"));
        Assert.False(outcome.Succeeded);
        Assert.Equal(NutritionCalculationFailure.UnderAge, outcome.Failure);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(50)]
    [InlineData(300)]
    public void Invalid_height_is_rejected(decimal height)
    {
        var outcome = _calculator.Calculate(new NutritionCalculationInput(
            30, "Female", height, 65m, "Sedentary", "MaintainWeight"));
        Assert.False(outcome.Succeeded);
        Assert.Equal(NutritionCalculationFailure.MissingOrInvalidHeight, outcome.Failure);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(10)]
    [InlineData(400)]
    public void Invalid_weight_is_rejected(decimal weight)
    {
        var outcome = _calculator.Calculate(new NutritionCalculationInput(
            30, "Female", 165m, weight, "Sedentary", "MaintainWeight"));
        Assert.False(outcome.Succeeded);
        Assert.Equal(NutritionCalculationFailure.MissingOrInvalidWeight, outcome.Failure);
    }

    [Fact]
    public void Missing_activity_and_goal_are_rejected()
    {
        var badActivity = _calculator.Calculate(new NutritionCalculationInput(
            30, "Female", 165m, 65m, "Unknown", "MaintainWeight"));
        Assert.Equal(NutritionCalculationFailure.MissingOrInvalidActivity, badActivity.Failure);

        var badGoal = _calculator.Calculate(new NutritionCalculationInput(
            30, "Female", 165m, 65m, "Sedentary", "BulkHard"));
        Assert.Equal(NutritionCalculationFailure.MissingOrInvalidGoal, badGoal.Failure);

        var badGender = _calculator.Calculate(new NutritionCalculationInput(
            30, "Other", 165m, 65m, "Sedentary", "MaintainWeight"));
        Assert.Equal(NutritionCalculationFailure.MissingOrInvalidGender, badGender.Failure);
    }

    [Fact]
    public void Water_is_clamped_to_documented_bounds()
    {
        Assert.Equal(1500, NutritionCalculator.EstimateWaterMl(30m, "Sedentary")); // 1050 → clamp min
        Assert.Equal(5000, NutritionCalculator.EstimateWaterMl(200m, "ExtraActive")); // 7000+ → clamp max
        Assert.Equal(2450, NutritionCalculator.EstimateWaterMl(70m, "Sedentary"));
        Assert.Equal(2950, NutritionCalculator.EstimateWaterMl(70m, "ModeratelyActive"));
    }

    [Fact]
    public void Water_estimation_is_deterministic()
    {
        var first = NutritionCalculator.EstimateWaterMl(72.5m, "VeryActive");
        var second = NutritionCalculator.EstimateWaterMl(72.5m, "VeryActive");
        Assert.Equal(first, second);
        Assert.Equal(3288, first); // round(72.5×35)=2538 + 750
    }

    [Theory]
    [InlineData(17.0, "Underweight")]
    [InlineData(22.0, "Normal range")]
    [InlineData(27.0, "Overweight")]
    [InlineData(32.0, "Obese range")]
    public void Bmi_categories_follow_who_adult_bands(decimal bmi, string category)
    {
        Assert.Equal(category, NutritionCalculator.ClassifyBmi(bmi));
    }

    [Fact]
    public void Gain_and_composition_goals_adjust_calories_without_extreme_cuts()
    {
        // Age 30 male sedentary: BMR 1780, TDEE 2136.
        var gain = _calculator.Calculate(new NutritionCalculationInput(
            30, "Male", 180m, 80m, "Sedentary", "GainWeight"));
        Assert.Equal(2136m + 300m, gain.Result!.CalorieTargetKcal);

        var composition = _calculator.Calculate(new NutritionCalculationInput(
            30, "Male", 180m, 80m, "Sedentary", "ImproveBodyComposition"));
        Assert.Equal(2136m - 250m, composition.Result!.CalorieTargetKcal);
    }
}
