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

        // NFR-002: one database trip for the account, profile, plans, progress, counts and deletion request.
        var visibleStatuses = DeletionRequestStatuses.Active
            .Append(DeletionRequestStatuses.Unreviewed)
            .ToArray();
        var batch = new QueryBatch(db);
        var profileReads = new ProfileService.ProfileReads(batch, db, userId);
        var plansRead = batch.Add(db.MealPlans.AsNoTracking().Where(plan => plan.UserID == userId));
        var progressRead = batch.Add(db.ProgressRecords.AsNoTracking().Where(record => record.UserID == userId));
        var foodLogCount = AddCount(batch, db.FoodLogs.Where(log => log.UserID == userId).GroupBy(log => log.UserID));
        var waterLogCount = AddCount(batch, db.WaterLogs.Where(log => log.UserID == userId).GroupBy(log => log.UserID));
        var activityLogCount = AddCount(batch, db.ActivityLogs.Where(log => log.UserID == userId).GroupBy(log => log.UserID));
        var deletionRead = batch.Add(db.AccountDeletionRequests.AsNoTracking()
            .Where(request => request.UserID == userId && visibleStatuses.Contains(request.Status))
            .OrderBy(request => request.RequestedAt)
            .Take(1));
        await batch.ExecuteAsync(cancellationToken);

        var user = profileReads.User.Rows.SingleOrDefault();
        var profileResult = _profiles.Read(profileReads);
        if (profileResult.Outcome == ProfileOutcome.NotRegularUser)
        {
            await scope.CommitAsync(cancellationToken);
            return SyncResult.NotRegularUser();
        }

        var profile = profileResult.Outcome == ProfileOutcome.Success ? profileResult.Value : null;
        var plans = plansRead.Rows;
        var progress = progressRead.Rows;
        var deletion = deletionRead.Rows.SingleOrDefault();
        var tracking = new TrackingSync
        {
            FoodLogCount = foodLogCount.Rows.SingleOrDefault(),
            WaterLogCount = waterLogCount.Rows.SingleOrDefault(),
            ActivityLogCount = activityLogCount.Rows.SingleOrDefault()
        };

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

    // One row with the number of rows, or no row for none.
    private static QueryBatch.Result<int> AddCount<T>(QueryBatch batch, IQueryable<IGrouping<Guid, T>> rows) =>
        batch.Add(rows.Select(group => group.Count()), row => row.GetInt32(0));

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
