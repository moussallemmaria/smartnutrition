using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-045. After a personalized water target is calculated, snapshot it onto today and
/// future plan days and reconcile FR-044 scheduled occasions without touching completed
/// intakes or their WaterLogs.
/// </summary>
public static class WaterTargetScheduleSync
{
    /// <summary>
    /// Updates Active plans ending on/after <paramref name="today"/>: sets
    /// <see cref="PlanDay.WaterTargetMl"/> for today and future days, then reconciles
    /// scheduled glass counts. Past days keep their historical target snapshot.
    /// </summary>
    public static async Task ApplyToActiveScheduleAsync(
        ApplicationDbContext db,
        Guid userId,
        int waterTargetMl,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        if (waterTargetMl <= 0)
        {
            return;
        }

        var planIds = await db.MealPlans
            .Where(plan => plan.UserID == userId
                && plan.Status == "Active"
                && plan.EndDate >= today)
            .Select(plan => plan.PlanID)
            .ToListAsync(cancellationToken);
        if (planIds.Count == 0)
        {
            return;
        }

        var days = await db.PlanDays
            .Where(day => planIds.Contains(day.PlanID) && day.PlanDate >= today)
            .ToListAsync(cancellationToken);

        foreach (var day in days)
        {
            day.WaterTargetMl = waterTargetMl;
            await ReconcileDayOccasionsAsync(db, day.PlanDayID, waterTargetMl, cancellationToken);
        }
    }

    /// <summary>
    /// Aligns Planned water occasions with <see cref="WaterOccasionSchedule.OccasionCount"/>.
    /// Completed intakes and linked WaterLogs are never deleted or rewritten.
    /// When completed glasses already exceed the new occasion count, they are all kept.
    /// </summary>
    public static async Task ReconcileDayOccasionsAsync(
        ApplicationDbContext db,
        Guid planDayId,
        int targetMl,
        CancellationToken cancellationToken)
    {
        var desired = WaterOccasionSchedule.OccasionCount(targetMl);
        var intakes = await db.ScheduledWaterIntakes
            .Where(item => item.PlanDayID == planDayId)
            .OrderBy(item => item.SortOrder)
            .ToListAsync(cancellationToken);

        if (intakes.Count == 0)
        {
            MealPlanService.SeedWaterOccasions(db, planDayId, targetMl);
            return;
        }

        var completed = intakes.Where(item => item.Status == "Completed").ToList();
        var planned = intakes.Where(item => item.Status != "Completed").ToList();
        var completedLogIds = completed
            .Where(item => item.WaterLogID is not null)
            .Select(item => item.WaterLogID!.Value)
            .ToList();
        var consumedCompletedMl = completedLogIds.Count == 0
            ? 0
            : await db.WaterLogs.AsNoTracking()
                .Where(item => completedLogIds.Contains(item.WaterLogID))
                .SumAsync(item => item.AmountMl, cancellationToken);
        // Drop Planned glasses when the logged completed volume already meets the target.
        var remainingMl = Math.Max(0, targetMl - consumedCompletedMl);
        var plannedNeeded = remainingMl == 0
            ? 0
            : Math.Max(0, desired - completed.Count);

        if (planned.Count > plannedNeeded)
        {
            foreach (var extra in planned.Skip(plannedNeeded).ToList())
            {
                db.ScheduledWaterIntakes.Remove(extra);
                planned.Remove(extra);
            }
        }

        while (planned.Count < plannedNeeded)
        {
            var row = new ScheduledWaterIntake
            {
                ScheduledWaterID = Guid.NewGuid(),
                PlanDayID = planDayId,
                SortOrder = 0,
                Status = "Planned"
            };
            db.ScheduledWaterIntakes.Add(row);
            planned.Add(row);
        }

        // Avoid unique (PlanDayID, SortOrder) collisions while renumbering.
        short temp = 1000;
        foreach (var item in completed.Concat(planned.Take(plannedNeeded)))
        {
            item.SortOrder = temp++;
        }

        await db.SaveChangesAsync(cancellationToken);

        short order = 1;
        foreach (var item in completed.Concat(planned.Take(plannedNeeded)))
        {
            item.SortOrder = order++;
        }
    }
}
