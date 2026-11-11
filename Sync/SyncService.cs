using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Profile;
using SmartNutrition.Models.Sync;
using SmartNutrition.Profiles;

namespace SmartNutrition.Sync;

public enum SyncOutcome
{
    Success,
    NotRegularUser
}

public sealed class SyncResult
{
    private SyncResult(SyncOutcome outcome, SyncResponse? value)
    {
        Outcome = outcome;
        Value = value;
    }

    public SyncOutcome Outcome { get; }
    public SyncResponse? Value { get; }

    public static SyncResult Success(SyncResponse value) => new(SyncOutcome.Success, value);
    public static SyncResult NotRegularUser() => new(SyncOutcome.NotRegularUser, null);
}

// FR-003. Reads only the caller's rows through the user-scoped session.
public sealed class SyncService
{
    private readonly IUserDatabase _database;
    private readonly ProfileService _profiles;
    private readonly TimeProvider _clock;

    public SyncService(IUserDatabase database, ProfileService profiles, TimeProvider clock)
    {
        _database = database;
        _profiles = profiles;
        _clock = clock;
    }

    public async Task<SyncResult> GetAsync(Guid userId, string? tokenEmail, CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);

        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is not null && !string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return SyncResult.NotRegularUser();
        }

        var plans = await db.MealPlans.AsNoTracking()
            .Where(plan => plan.UserID == userId)
            .ToListAsync(cancellationToken);
        var progress = await db.ProgressRecords.AsNoTracking()
            .Where(record => record.UserID == userId)
            .ToListAsync(cancellationToken);
        var tracking = new TrackingSync
        {
            FoodLogCount = await db.FoodLogs.CountAsync(log => log.UserID == userId, cancellationToken),
            WaterLogCount = await db.WaterLogs.CountAsync(log => log.UserID == userId, cancellationToken),
            ActivityLogCount = await db.ActivityLogs.CountAsync(log => log.UserID == userId, cancellationToken)
        };
        var hasProfile = user is not null && await db.UserProfiles.AsNoTracking()
            .AnyAsync(profile => profile.UserID == userId, cancellationToken);
        var visibleStatuses = DeletionRequestStatuses.Active
            .Append(DeletionRequestStatuses.Unreviewed)
            .ToArray();
        var deletion = await db.AccountDeletionRequests.AsNoTracking()
            .Where(request => request.UserID == userId && visibleStatuses.Contains(request.Status))
            .OrderBy(request => request.RequestedAt)
            .FirstOrDefaultAsync(cancellationToken);

        await scope.CommitAsync(cancellationToken);

        ProfileResponse? profile = null;
        if (hasProfile)
        {
            var profileResult = await _profiles.GetAsync(userId, cancellationToken);
            if (profileResult.Outcome == ProfileOutcome.NotRegularUser)
            {
                return SyncResult.NotRegularUser();
            }

            if (profileResult.Outcome == ProfileOutcome.Success)
            {
                profile = profileResult.Value;
            }
        }

        var currentPlan = SyncRules.SelectCurrentPlan(plans, today);
        var latestProgress = SyncRules.SelectLatestProgress(progress);

        return SyncResult.Success(new SyncResponse
        {
            SyncedAt = _clock.GetUtcNow(),
            Account = new AccountSync
            {
                UserId = userId,
                Email = user?.Email ?? tokenEmail,
                FullName = user?.FullName,
                Stored = user is not null
            },
            Profile = profile,
            CurrentMealPlan = currentPlan is null
                ? null
                : new MealPlanSync
                {
                    PlanId = currentPlan.PlanID,
                    StartDate = currentPlan.StartDate,
                    EndDate = currentPlan.EndDate,
                    Status = currentPlan.Status
                },
            LatestProgress = latestProgress is null
                ? null
                : new ProgressSync
                {
                    ProgressId = latestProgress.ProgressID,
                    RecordedOn = latestProgress.RecordedOn,
                    WeightKg = latestProgress.WeightKg
                },
            Tracking = tracking,
            DeletionRequest = deletion is null
                ? null
                : new DeletionRequestSync
                {
                    DeletionRequestId = deletion.DeletionRequestID,
                    RequestedAt = deletion.RequestedAt,
                    Status = deletion.Status,
                    ScheduledDeletionAt = deletion.ScheduledDeletionAt
                }
        });
    }
}
