using SmartNutrition.Models.Profile;

namespace SmartNutrition.Models.Sync;

// FR-003. One signed-in device reads the same server rows as any other device.
// The body never names a user. Meal plans, progress, and tracking stay empty
// until those features write rows for this account.
public sealed class SyncResponse
{
    public required DateTimeOffset SyncedAt { get; init; }
    public required AccountSync Account { get; init; }
    public ProfileResponse? Profile { get; init; }
    public MealPlanSync? CurrentMealPlan { get; init; }
    public ProgressSync? LatestProgress { get; init; }
    public required TrackingSync Tracking { get; init; }
    public DeletionRequestSync? DeletionRequest { get; init; }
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
