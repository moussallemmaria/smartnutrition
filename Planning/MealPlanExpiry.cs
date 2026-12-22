using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Nutrition;

namespace SmartNutrition.Planning;

/// <summary>
/// FR-082. When a recalculation after a recorded goal change saves new targets, the active
/// plan built from the earlier assessment expires. Nothing is deleted: days, slots, options,
/// FoodLogs, WaterLogs, EndDate and AssessmentID stay as history. Runs inside the caller's
/// assessment transaction, so a failure rolls the assessment and the expiry back together.
/// </summary>
public static class MealPlanExpiry
{
    public const string TargetsChangedReason = "TargetsChanged";

    public const string TargetsChangedMessage =
        "Your previous meal plan has expired because your nutritional targets changed. "
        + "Generate a new meal plan to follow your updated goal.";

    public const string ProfileChangedReason = "ProfileChanged";

    public const string ProfileChangedMessage =
        "Your meal plan needs updating because you changed your meals per day, budget or cuisine "
        + "preferences. Generate a new meal plan to use your updated profile.";

    /// <summary>The saved profile values that shape a plan but can't be applied to it in place.</summary>
    public static string PlanInputs(short? mealsPerDay, decimal? dailyBudget, string? budgetCurrency, IEnumerable<Guid> cuisineIds) =>
        string.Join(
            "|",
            mealsPerDay?.ToString() ?? "",
            dailyBudget is null ? "" : dailyBudget.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            dailyBudget is null ? "" : (budgetCurrency ?? "").Trim().ToUpperInvariant(),
            string.Join(",", cuisineIds.Distinct().Order()));

    /// <summary>
    /// A profile change to meals per day, budget or cuisines expires the active plan (still running
    /// today or later). Same rules as a goal change: nothing is deleted. ExpiredByAssessmentID is the
    /// plan's own assessment, which marks a profile change (the assessment itself did not change).
    /// </summary>
    public static async Task ExpireAfterProfileChangeAsync(
        ApplicationDbContext db,
        Guid userId,
        DateOnly today,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var plans = await db.MealPlans.AsNoTracking()
            .Where(plan => plan.UserID == userId && plan.Status == "Active" && plan.EndDate >= today)
            .Select(plan => new { plan.PlanID, plan.AssessmentID })
            .ToListAsync(cancellationToken);
        foreach (var plan in plans)
        {
            await ExpireOnceAsync(db, plan.PlanID, today, nowUtc, plan.AssessmentID, cancellationToken);
        }
    }

    public static async Task<ExpiredMealPlanNotice?> ExpireAfterGoalChangeAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid newAssessmentId,
        string? currentGoal,
        DateOnly today,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        // Active plans still running today or later, with the time of the assessment they use.
        var candidates = await (
            from plan in db.MealPlans.AsNoTracking()
            join assessment in db.NutritionAssessments.AsNoTracking()
                on plan.AssessmentID equals assessment.AssessmentID
            where plan.UserID == userId
                && plan.Status == "Active"
                && plan.EndDate >= today
                && plan.AssessmentID != newAssessmentId
            select new { plan.PlanID, plan.StartDate, plan.EndDate, assessment.AssessedAt }
        ).ToListAsync(cancellationToken);

        ExpiredMealPlanNotice? notice = null;
        foreach (var candidate in candidates.OrderByDescending(item => item.StartDate))
        {
            // The goal the plan was built with is the PreviousGoal of the first change after its
            // assessment (ProfileService is the only writer of the goal and records every change).
            var firstChange = await db.GoalChanges.AsNoTracking()
                .Where(change => change.UserID == userId && change.ChangedAt > candidate.AssessedAt)
                .OrderBy(change => change.ChangedAt)
                .FirstOrDefaultAsync(cancellationToken);
            if (firstChange is null || !GoalDiffers(firstChange.PreviousGoal, currentGoal))
            {
                continue;
            }

            if (!await ExpireOnceAsync(db, candidate.PlanID, today, nowUtc, newAssessmentId, cancellationToken))
            {
                continue;
            }

            notice ??= new ExpiredMealPlanNotice
            {
                PlanId = candidate.PlanID,
                StartDate = candidate.StartDate,
                EndDate = candidate.EndDate,
                ExpiredOn = today,
                Reason = TargetsChangedReason,
                Message = TargetsChangedMessage
            };
        }

        return notice;
    }

    // Changed and then changed back: the plan's goal still matches, so it stays Active. A missing
    // previous goal can't be compared, so the recorded change counts (no value is invented).
    internal static bool GoalDiffers(string? planGoal, string? currentGoal) =>
        planGoal is null || !string.Equals(planGoal, currentGoal, StringComparison.Ordinal);

    // Exactly once: the update only matches a row that is still Active. On PostgreSQL two racing
    // recalculations queue on the row lock and the second re-checks the condition and updates 0 rows.
    private static async Task<bool> ExpireOnceAsync(
        ApplicationDbContext db,
        Guid planId,
        DateOnly today,
        DateTime nowUtc,
        Guid assessmentId,
        CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            var updated = await db.MealPlans
                .Where(plan => plan.PlanID == planId && plan.Status == "Active")
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(plan => plan.Status, DomainRules.PlanStatuses.Expired)
                        .SetProperty(plan => plan.ExpiredAt, nowUtc)
                        .SetProperty(plan => plan.ExpiredOn, today)
                        .SetProperty(plan => plan.ExpiredByAssessmentID, assessmentId),
                    cancellationToken);
            return updated == 1;
        }

        // In-memory test provider: no ExecuteUpdate, same rule on a tracked row.
        var tracked = await db.MealPlans.SingleOrDefaultAsync(
            plan => plan.PlanID == planId && plan.Status == "Active",
            cancellationToken);
        if (tracked is null)
        {
            return false;
        }

        tracked.Status = DomainRules.PlanStatuses.Expired;
        tracked.ExpiredAt = nowUtc;
        tracked.ExpiredOn = today;
        tracked.ExpiredByAssessmentID = assessmentId;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// The expired-plan state Home and the plan screen show after navigating away: the newest
    /// plan expired by the latest assessment, while no newer plan uses that assessment.
    /// </summary>
    public static async Task<ExpiredMealPlanNotice?> FindPendingReplacementAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid latestAssessmentId,
        CancellationToken cancellationToken)
    {
        var expired = await db.MealPlans.AsNoTracking()
            .Where(plan => plan.UserID == userId
                && plan.Status == DomainRules.PlanStatuses.Expired
                && plan.ExpiredByAssessmentID == latestAssessmentId)
            .OrderByDescending(plan => plan.ExpiredAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (expired is null)
        {
            return null;
        }

        // A profile change leaves the plan on its own assessment; only a plan starting on or after
        // the expiry day replaces it then (an earlier plan on the same assessment does not).
        var profileChange = expired.ExpiredByAssessmentID == expired.AssessmentID;
        var expiredOn = expired.ExpiredOn ?? expired.EndDate;
        var replaced = await db.MealPlans.AsNoTracking()
            .AnyAsync(
                plan => plan.UserID == userId
                    && plan.AssessmentID == latestAssessmentId
                    && plan.Status != DomainRules.PlanStatuses.Expired
                    && (!profileChange || plan.StartDate >= expiredOn),
                cancellationToken);
        return replaced
            ? null
            : new ExpiredMealPlanNotice
            {
                PlanId = expired.PlanID,
                StartDate = expired.StartDate,
                EndDate = expired.EndDate,
                ExpiredOn = expired.ExpiredOn ?? expired.EndDate,
                Reason = profileChange ? ProfileChangedReason : TargetsChangedReason,
                Message = profileChange ? ProfileChangedMessage : TargetsChangedMessage
            };
    }
}
