using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-043. Which FoodLogs count toward consumed nutrition tracking.
/// Manual and AI logs always count. Plan logs count only when the linked
/// MealSlot.Status is Completed — selection alone (FR-014) is not consumption.
/// </summary>
public static class ConsumedFoodLogFilter
{
    public static async Task<HashSet<Guid>> LoadCompletedPlanSlotIdsAsync(
        ApplicationDbContext db,
        Guid userId,
        IEnumerable<Guid?> mealSlotIds,
        CancellationToken cancellationToken)
    {
        var ids = mealSlotIds
            .Where(id => id is Guid)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var completed = await (
            from plan in db.MealPlans.AsNoTracking()
            join day in db.PlanDays.AsNoTracking() on plan.PlanID equals day.PlanID
            join slot in db.MealSlots.AsNoTracking() on day.PlanDayID equals slot.PlanDayID
            where plan.UserID == userId
                && ids.Contains(slot.SlotID)
                && slot.Status == "Completed"
            select slot.SlotID
        ).ToListAsync(cancellationToken);

        return completed.ToHashSet();
    }

    public static bool CountsTowardConsumed(FoodLog log, IReadOnlySet<Guid> completedPlanSlotIds)
    {
        if (!string.Equals(log.Source, DomainRules.FoodLogSources.Plan, StringComparison.Ordinal))
        {
            return true;
        }

        return log.MealSlotID is Guid slotId && completedPlanSlotIds.Contains(slotId);
    }

    public static IReadOnlyList<FoodLog> FilterCountable(
        IEnumerable<FoodLog> logs,
        IReadOnlySet<Guid> completedPlanSlotIds) =>
        logs.Where(log => CountsTowardConsumed(log, completedPlanSlotIds)).ToList();
}
