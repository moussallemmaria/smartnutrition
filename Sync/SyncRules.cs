using SmartNutrition.Data;

namespace SmartNutrition.Sync;

public static class SyncRules
{
    // The plan another device should see today: an active plan whose dates include today.
    // A later start date wins when two active plans overlap.
    public static MealPlan? SelectCurrentPlan(IEnumerable<MealPlan> plans, DateOnly today)
    {
        return plans
            .Where(plan =>
                plan.Status == "Active"
                && plan.StartDate <= today
                && plan.EndDate >= today)
            .OrderByDescending(plan => plan.StartDate)
            .ThenBy(plan => plan.PlanID)
            .FirstOrDefault();
    }

    public static ProgressRecord? SelectLatestProgress(IEnumerable<ProgressRecord> records)
    {
        return records
            .OrderByDescending(record => record.RecordedOn)
            .ThenBy(record => record.ProgressID)
            .FirstOrDefault();
    }
}
