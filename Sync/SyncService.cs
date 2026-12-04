using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Profile;
using SmartNutrition.Models.Sync;
using SmartNutrition.Nutrition;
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
// Server is the source of truth: this snapshot indexes account data; feature
// APIs supply full meal plans, logs, grocery lists, and photos. No conflict
// resolution and no offline write queue.
public sealed class SyncService
{
    private readonly IUserDatabase _database;
    private readonly ProfileService _profiles;
    private readonly INutritionAssessmentService _assessments;
    private readonly TimeProvider _clock;

    public SyncService(
        IUserDatabase database,
        ProfileService profiles,
        INutritionAssessmentService assessments,
        TimeProvider clock)
    {
        _database = database;
        _profiles = profiles;
        _assessments = assessments;
        _clock = clock;
    }

    public async Task<SyncResult> GetAsync(Guid userId, string? tokenEmail, CancellationToken cancellationToken)
    {
        // One user-scoped session for the whole snapshot. Nested BeginAsync calls
        // previously made Home sync exceed the mobile client timeout on cold pooler.
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);

        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is not null && !string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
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

        ProfileResponse? profile = null;
        if (hasProfile)
        {
            var profileResult = await _profiles.GetAsync(db, userId, cancellationToken);
            if (profileResult.Outcome == ProfileOutcome.NotRegularUser)
            {
                await scope.CommitAsync(cancellationToken);
                return SyncResult.NotRegularUser();
            }

            if (profileResult.Outcome == ProfileOutcome.Success)
            {
                profile = profileResult.Value;
            }
        }

        var nutrition = await LoadNutritionSummaryAsync(db, userId, cancellationToken);
        if (nutrition is null)
        {
            await scope.CommitAsync(cancellationToken);
            return SyncResult.NotRegularUser();
        }

        await scope.CommitAsync(cancellationToken);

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
                },
            Nutrition = nutrition
        });
    }

    private async Task<NutritionSync?> LoadNutritionSummaryAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var readiness = await _assessments.GetReadinessAsync(db, userId, cancellationToken);
        if (readiness.Outcome == NutritionAssessmentOutcome.NotRegularUser)
        {
            return null;
        }

        if (readiness.Outcome != NutritionAssessmentOutcome.Success || readiness.Value is null)
        {
            // Incomplete/other outcomes still yield an index so another device can see
            // that nutrition is not ready; never invent assessment numbers.
            return new NutritionSync
            {
                HasAssessment = false,
                CanGeneratePlan = false,
                RequiresDietitianConsultationBeforeMealPlanning = false,
                IsReady = false
            };
        }

        var value = readiness.Value;
        var latest = value.LatestAssessment;
        return new NutritionSync
        {
            HasAssessment = latest is not null,
            AssessmentId = latest?.AssessmentId,
            AssessedAt = latest?.AssessedAt,
            CalorieTarget = latest?.CalorieTarget,
            WaterTargetMl = latest?.WaterTargetMl,
            IsOutdated = latest?.IsOutdated,
            CanGeneratePlan = value.CanGeneratePlan,
            RequiresDietitianConsultationBeforeMealPlanning =
                value.RequiresDietitianConsultationBeforeMealPlanning,
            IsReady = value.IsReady
        };
    }
}
