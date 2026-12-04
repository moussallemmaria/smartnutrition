using SmartNutrition.Profiles;

namespace SmartNutrition.Nutrition;

public sealed record NutritionCalculationInput(
    int AgeYears,
    string Gender,
    decimal HeightCm,
    decimal WeightKg,
    string ActivityLevel,
    string Goal,
    string? WorkoutType = null);

public sealed record NutritionCalculationResult(
    decimal Bmi,
    string BmiCategory,
    decimal BmrKcal,
    decimal TdeeKcal,
    decimal CalorieTargetKcal,
    decimal ProteinTargetG,
    decimal CarbTargetG,
    decimal FatTargetG,
    int WaterTargetMl,
    string NutritionalDirection,
    string BmrEquation,
    decimal ActivityFactor,
    string Disclaimer);

public enum NutritionCalculationFailure
{
    UnderAge,
    MissingOrInvalidGender,
    MissingOrInvalidHeight,
    MissingOrInvalidWeight,
    MissingOrInvalidActivity,
    MissingOrInvalidGoal,
    UnrealisticAnthropometrics
}

public sealed class NutritionCalculationOutcome
{
    private NutritionCalculationOutcome(
        bool succeeded,
        NutritionCalculationResult? result,
        NutritionCalculationFailure? failure,
        string? message)
    {
        Succeeded = succeeded;
        Result = result;
        Failure = failure;
        Message = message;
    }

    public bool Succeeded { get; }
    public NutritionCalculationResult? Result { get; }
    public NutritionCalculationFailure? Failure { get; }
    public string? Message { get; }

    public static NutritionCalculationOutcome Ok(NutritionCalculationResult result) =>
        new(true, result, null, null);

    public static NutritionCalculationOutcome Fail(NutritionCalculationFailure failure, string message) =>
        new(false, null, failure, message);
}

/// <summary>
/// Pure FR-005 nutrition estimates. No I/O. Independently unit-testable.
/// </summary>
public sealed class NutritionCalculator
{
    public NutritionCalculationOutcome Calculate(NutritionCalculationInput input)
    {
        if (input.AgeYears < ProfileValues.MinimumAge)
        {
            return NutritionCalculationOutcome.Fail(
                NutritionCalculationFailure.UnderAge,
                $"SmartNutrition nutritional equations apply only to adults aged {ProfileValues.MinimumAge} and over.");
        }

        if (!ProfileValues.IsOneOf(ProfileValues.Genders, input.Gender))
        {
            return NutritionCalculationOutcome.Fail(
                NutritionCalculationFailure.MissingOrInvalidGender,
                "Choose a supported gender for the BMR equation.");
        }

        if (input.HeightCm < ProfileValues.MinHeightCm || input.HeightCm > ProfileValues.MaxHeightCm)
        {
            return NutritionCalculationOutcome.Fail(
                NutritionCalculationFailure.MissingOrInvalidHeight,
                $"Height must be between {ProfileValues.MinHeightCm:0} and {ProfileValues.MaxHeightCm:0} cm.");
        }

        if (input.WeightKg < ProfileValues.MinWeightKg || input.WeightKg > ProfileValues.MaxWeightKg)
        {
            return NutritionCalculationOutcome.Fail(
                NutritionCalculationFailure.MissingOrInvalidWeight,
                $"Weight must be between {ProfileValues.MinWeightKg:0} and {ProfileValues.MaxWeightKg:0} kg.");
        }

        if (!NutritionAssessmentAssumptions.ActivityFactors.TryGetValue(input.ActivityLevel, out var activityFactor))
        {
            return NutritionCalculationOutcome.Fail(
                NutritionCalculationFailure.MissingOrInvalidActivity,
                "Choose a supported activity level.");
        }

        if (!NutritionAssessmentAssumptions.MacroSplits.TryGetValue(input.Goal, out var macros)
            || !ProfileValues.IsOneOf(ProfileValues.Goals, input.Goal))
        {
            return NutritionCalculationOutcome.Fail(
                NutritionCalculationFailure.MissingOrInvalidGoal,
                "Choose a supported nutrition goal.");
        }

        var heightM = input.HeightCm / 100m;
        var bmi = Round1(input.WeightKg / (heightM * heightM));
        if (bmi < NutritionAssessmentAssumptions.MinRealisticBmi
            || bmi > NutritionAssessmentAssumptions.MaxRealisticBmi)
        {
            return NutritionCalculationOutcome.Fail(
                NutritionCalculationFailure.UnrealisticAnthropometrics,
                "Height and weight produce an unrealistic BMI for automatic estimation.");
        }

        var bmr = Round0(EstimateBmr(input.Gender, input.WeightKg, input.HeightCm, input.AgeYears));
        var tdee = Round0(bmr * activityFactor);
        var calorieTarget = Round0(ApplyGoalAndSafetyFloor(tdee, input.Goal, input.Gender));
        var protein = Round1(calorieTarget * macros.ProteinFraction / 4m);
        var carbs = Round1(calorieTarget * macros.CarbFraction / 4m);
        var fat = Round1(calorieTarget * macros.FatFraction / 9m);
        var water = EstimateWaterMl(input.WeightKg, input.ActivityLevel);
        var category = ClassifyBmi(bmi);
        var direction = BuildDirection(input.Goal, category, input.WorkoutType);

        return NutritionCalculationOutcome.Ok(new NutritionCalculationResult(
            Bmi: bmi,
            BmiCategory: category,
            BmrKcal: bmr,
            TdeeKcal: tdee,
            CalorieTargetKcal: calorieTarget,
            ProteinTargetG: protein,
            CarbTargetG: carbs,
            FatTargetG: fat,
            WaterTargetMl: water,
            NutritionalDirection: direction,
            BmrEquation: NutritionAssessmentAssumptions.BmrEquation,
            ActivityFactor: activityFactor,
            Disclaimer:
                "These values are estimates for general wellness planning, not medical or laboratory measurements. They are not a diagnosis."));
    }

    public static decimal EstimateBmr(string gender, decimal weightKg, decimal heightCm, int ageYears)
    {
        // Mifflin–St Jeor
        var baseValue = (10m * weightKg) + (6.25m * heightCm) - (5m * ageYears);
        return string.Equals(gender, "Male", StringComparison.Ordinal)
            ? baseValue + 5m
            : baseValue - 161m;
    }

    public static decimal ApplyGoalAndSafetyFloor(decimal tdee, string goal, string gender)
    {
        var delta = goal switch
        {
            "LoseWeight" => NutritionAssessmentAssumptions.LoseWeightDeltaKcal,
            "GainWeight" => NutritionAssessmentAssumptions.GainWeightDeltaKcal,
            "ImproveBodyComposition" => NutritionAssessmentAssumptions.ImproveBodyCompositionDeltaKcal,
            _ => NutritionAssessmentAssumptions.MaintainWeightDeltaKcal
        };

        var target = tdee + delta;
        var floor = string.Equals(gender, "Male", StringComparison.Ordinal)
            ? NutritionAssessmentAssumptions.MinDailyCaloriesMale
            : NutritionAssessmentAssumptions.MinDailyCaloriesFemale;
        return Math.Max(target, floor);
    }

    /// <summary>
    /// FR-045. Personalized daily water target in ml: round(weightKg × 35) + activity extra, clamped.
    /// Caller must pass a validated ActivityLevel key; unknown levels add 0 extra (Calculate rejects them first).
    /// </summary>
    public static int EstimateWaterMl(decimal weightKg, string activityLevel)
    {
        var baseline = (int)Math.Round(
            weightKg * NutritionAssessmentAssumptions.WaterMlPerKg,
            MidpointRounding.AwayFromZero);
        var extra = NutritionAssessmentAssumptions.WaterActivityExtraMl.TryGetValue(activityLevel, out var add)
            ? add
            : 0;
        return Math.Clamp(
            baseline + extra,
            NutritionAssessmentAssumptions.MinWaterMl,
            NutritionAssessmentAssumptions.MaxWaterMl);
    }

    public static string ClassifyBmi(decimal bmi) =>
        bmi switch
        {
            < 18.5m => "Underweight",
            < 25m => "Normal range",
            < 30m => "Overweight",
            _ => "Obese range"
        };

    public static string BuildDirection(string goal, string bmiCategory, string? workoutType)
    {
        var goalPhrase = goal switch
        {
            "LoseWeight" => "a gentle calorie deficit with adequate protein to support gradual weight loss",
            "GainWeight" => "a modest calorie surplus emphasizing nutrient-dense foods to support healthy weight gain",
            "ImproveBodyComposition" => "a slight calorie deficit with higher protein to support body-composition goals",
            _ => "calorie intake near maintenance to support stable weight"
        };

        var workoutHint = workoutType switch
        {
            "Strength" => " Pair meals with strength training recovery where possible.",
            "Cardio" => " Support cardio sessions with steady carbohydrate availability.",
            "Mixed" => " Balance protein and carbohydrates around mixed training days.",
            "Sports" => " Align fueling with training and competition days.",
            _ => string.Empty
        };

        return
            $"Based on your profile (BMI category: {bmiCategory}), the suggested nutritional direction is {goalPhrase}.{workoutHint} " +
            "Respect recorded allergies and dietary preferences when choosing foods. " +
            "This is an estimate for planning, not medical advice.";
    }

    private static decimal Round0(decimal value) =>
        Math.Round(value, 0, MidpointRounding.AwayFromZero);

    private static decimal Round1(decimal value) =>
        Math.Round(value, 1, MidpointRounding.AwayFromZero);
}
