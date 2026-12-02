using SmartNutrition.Models.Profile;

namespace SmartNutrition.Models.Sync;

// FR-003. One signed-in device reads the same server rows as any other device.
// The body never names a user. Meal plans, progress, and tracking stay empty
// until those features write rows for this account. Full plan days, logs,
// grocery lists, and photos stay on their feature APIs (server-truth refresh).
public sealed class SyncResponse
{
    public required DateTimeOffset SyncedAt { get; init; }
    public required AccountSync Account { get; init; }
    public ProfileResponse? Profile { get; init; }
    public MealPlanSync? CurrentMealPlan { get; init; }
    public ProgressSync? LatestProgress { get; init; }
    public required TrackingSync Tracking { get; init; }
    public DeletionRequestSync? DeletionRequest { get; init; }

    /// <summary>
    /// FR-003 additive nutrition index. Built from existing assessment/readiness
    /// data — never recalculated here. Successful sync responses always set this
    /// to a non-null summary (including HasAssessment = false when none exists).
    /// Non-regular users never receive a SyncResponse (403), so Nutrition is not
    /// returned for those callers.
    /// </summary>
    public NutritionSync? Nutrition { get; init; }
}

public sealed class AccountSync
{
    public required Guid UserId { get; init; }
    public string? Email { get; init; }
    public string? FullName { get; init; }

    // False until the account row exists. Sign-in alone does not create it.
    public bool Stored { get; init; }
}

public sealed class MealPlanSync
{
    public required Guid PlanId { get; init; }
    public required DateOnly StartDate { get; init; }
    public required DateOnly EndDate { get; init; }
    public required string Status { get; init; }
}

public sealed class ProgressSync
{
    public required Guid ProgressId { get; init; }
    public required DateOnly RecordedOn { get; init; }
    public decimal? WeightKg { get; init; }
}

public sealed class DeletionRequestSync
{
    public required Guid DeletionRequestId { get; init; }
    public required DateTime RequestedAt { get; init; }
    public required string Status { get; init; }
    public DateTime? ScheduledDeletionAt { get; init; }
}

public sealed class TrackingSync
{
    public int FoodLogCount { get; init; }
    public int WaterLogCount { get; init; }
    public int ActivityLogCount { get; init; }
}

/// <summary>
/// Lightweight nutrition snapshot for cross-device bootstrap. Detail screens still
/// call /api/account/nutrition-assessments/*.
/// </summary>
public sealed class NutritionSync
{
    public required bool HasAssessment { get; init; }
    public Guid? AssessmentId { get; init; }
    public DateTime? AssessedAt { get; init; }
    public decimal? CalorieTarget { get; init; }
    public int? WaterTargetMl { get; init; }
    public bool? IsOutdated { get; init; }
    public required bool CanGeneratePlan { get; init; }
    public required bool RequiresDietitianConsultationBeforeMealPlanning { get; init; }
    public required bool IsReady { get; init; }
}
