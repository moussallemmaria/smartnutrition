using SmartNutrition.Data;
using SmartNutrition.Models.Nutrition;

namespace SmartNutrition.Nutrition;

/// <summary>
/// FR-009 review rules. Pure functions: no I/O, no clock.
/// The calculator is deterministic and rounds to the same scale the database
/// stores (0 or 1 decimal places), so exact comparison is reliable.
/// </summary>
public static class NutritionAssessmentReview
{
    public static class BlockerCodes
    {
        public const string ProfileIncomplete = "ProfileIncomplete";
        public const string NoAssessment = "NoAssessment";
        public const string AssessmentOutdated = "AssessmentOutdated";
        public const string DietitianReviewRequired = "DietitianReviewRequired";
    }

    /// <summary>
    /// Differences between a stored assessment and what the current profile produces.
    /// Returns null when the current profile cannot be calculated at all.
    /// </summary>
    public static IReadOnlyList<NutritionAssessmentChange>? Compare(
        NutritionAssessment stored,
        NutritionCalculationResult? current)
    {
        if (current is null)
        {
            return null;
        }

        var changes = new List<NutritionAssessmentChange>();
        AddIfChanged(changes, "estimatedBmi", "BMI", null, stored.EstimatedBMI, current.Bmi);
        AddIfChanged(changes, "estimatedBmr", "BMR", "kcal", stored.EstimatedBMR, current.BmrKcal);
        AddIfChanged(changes, "estimatedTdee", "TDEE", "kcal", stored.EstimatedTDEE, current.TdeeKcal);
        AddIfChanged(changes, "calorieTarget", "Daily calories", "kcal", stored.CalorieTarget, current.CalorieTargetKcal);
        AddIfChanged(changes, "proteinTargetG", "Protein", "g", stored.ProteinTargetG, current.ProteinTargetG);
        AddIfChanged(changes, "carbTargetG", "Carbohydrates", "g", stored.CarbTargetG, current.CarbTargetG);
        AddIfChanged(changes, "fatTargetG", "Fat", "g", stored.FatTargetG, current.FatTargetG);
        AddIfChanged(changes, "waterTargetMl", "Daily water", "ml", stored.WaterTargetMl, current.WaterTargetMl);

        if (!string.Equals(
                stored.NutritionalDirection ?? string.Empty,
                current.NutritionalDirection,
                StringComparison.Ordinal))
        {
            changes.Add(new NutritionAssessmentChange
            {
                Metric = "nutritionalDirection",
                Label = "Nutritional direction"
            });
        }

        return changes;
    }

    public static IReadOnlyList<PlanGenerationBlocker> FindPlanBlockers(
        bool profileComplete,
        bool hasAssessment,
        bool assessmentOutdated,
        bool requiresDietitianConsultation)
    {
        var blockers = new List<PlanGenerationBlocker>();

        if (!profileComplete)
        {
            blockers.Add(Blocker(
                BlockerCodes.ProfileIncomplete,
                "Complete the required profile information."));
        }

        if (!hasAssessment)
        {
            blockers.Add(Blocker(
                BlockerCodes.NoAssessment,
                "Generate your nutrition assessment."));
        }
        else if (assessmentOutdated)
        {
            blockers.Add(Blocker(
                BlockerCodes.AssessmentOutdated,
                "Your profile changed since this assessment. Recalculate it before creating a plan."));
        }

        if (requiresDietitianConsultation)
        {
            blockers.Add(Blocker(
                BlockerCodes.DietitianReviewRequired,
                "A dietitian must review your medical conditions before automatic meal planning."));
        }

        return blockers;
    }

    private static void AddIfChanged(
        List<NutritionAssessmentChange> changes,
        string metric,
        string label,
        string? unit,
        decimal previous,
        decimal current)
    {
        if (previous != current)
        {
            changes.Add(new NutritionAssessmentChange
            {
                Metric = metric,
                Label = label,
                Unit = unit,
                Previous = previous,
                Current = current
            });
        }
    }

    private static PlanGenerationBlocker Blocker(string code, string message) =>
        new() { Code = code, Message = message };
}
