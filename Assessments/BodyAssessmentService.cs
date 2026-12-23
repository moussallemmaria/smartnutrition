using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Account;

namespace SmartNutrition.Assessments;

public enum BodyAssessmentOutcome
{
    Success,
    AccountMissing,
    NotFound,
    InvalidPhoto,
    NoPhotosForAnalyze,
    StorageUnavailable,
    DatabaseFailed,
    StorageCleanupPending,

    // FR-007. Save/Delete is offered only after the assessment demonstration has run.
    RetentionDecisionNotReady,

    // FR-008. Comparison requires two distinct completed assessments owned by the caller.
    ComparisonNotReady,
    ComparisonInvalidPair,

    // FR-006 real vision provider. Consent is required for each external analysis request.
    ExternalAiConsentRequired,
    AnalysisNotUsable,
    AnalysisUnavailable,
    PhotosChangedDuringAnalysis
}

public sealed class BodyAssessmentResult<T>
{
    private BodyAssessmentResult(
        BodyAssessmentOutcome outcome,
        T? value,
        BodyPhotoInvalidReason? invalidReason = null,
        string? message = null)
    {
        Outcome = outcome;
        Value = value;
        InvalidReason = invalidReason;
        Message = message;
    }

    public BodyAssessmentOutcome Outcome { get; }
    public T? Value { get; }
    public BodyPhotoInvalidReason? InvalidReason { get; }

    // FR-006. A user-safe explanation for analysis failures (no image data, no secrets).
    public string? Message { get; }

    public static BodyAssessmentResult<T> Ok(T value) => new(BodyAssessmentOutcome.Success, value);
    public static BodyAssessmentResult<T> PendingCleanup(T value) =>
        new(BodyAssessmentOutcome.StorageCleanupPending, value);
    public static BodyAssessmentResult<T> Fail(BodyAssessmentOutcome outcome) => new(outcome, default);
    public static BodyAssessmentResult<T> Fail(BodyAssessmentOutcome outcome, string message) =>
        new(outcome, default, message: message);
    public static BodyAssessmentResult<T> Invalid(BodyPhotoInvalidReason reason) =>
        new(BodyAssessmentOutcome.InvalidPhoto, default, reason);
}

// FR-006. Orchestrates Storage + DB. The simulated provider never reads photo bytes; a real
// vision provider gets them only after the user's explicit consent for that request.
public sealed class BodyAssessmentService
{
    private readonly IUserDatabase _database;
    private readonly IBodyPhotoStorage _storage;
    private readonly IBodyAssessmentAiProvider _ai;
    private readonly TimeProvider _clock;
    private readonly ILogger<BodyAssessmentService> _logger;
    private readonly string _providerDisplayName;
    private readonly string _providerCountry;

    public BodyAssessmentService(
        IUserDatabase database,
        IBodyPhotoStorage storage,
        IBodyAssessmentAiProvider ai,
        TimeProvider clock,
        ILogger<BodyAssessmentService> logger,
        Microsoft.Extensions.Options.IOptions<BodyAssessmentAnalysisOptions>? analysisOptions = null)
    {
        _database = database;
        _storage = storage;
        _ai = ai;
        _clock = clock;
        _logger = logger;
        _providerDisplayName = string.IsNullOrWhiteSpace(analysisOptions?.Value.ProviderDisplayName)
            ? "the AI provider"
            : analysisOptions!.Value.ProviderDisplayName.Trim();
        _providerCountry = string.IsNullOrWhiteSpace(analysisOptions?.Value.ProviderCountry)
            ? "the United States"
            : analysisOptions!.Value.ProviderCountry.Trim();
    }

    public async Task<BodyAssessmentResult<BodyAssessmentResponse>> CreateAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        if (!await UserExistsAsync(scope.Db, userId, cancellationToken))
        {
            return BodyAssessmentResult<BodyAssessmentResponse>.Fail(BodyAssessmentOutcome.AccountMissing);
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var row = new BodyAssessment
        {
            BodyAssessmentID = Guid.NewGuid(),
            UserID = userId,
            CreatedAt = now,
            PhotoRetentionChoice = false,
            PhotoRetentionDecidedAt = null
        };
        scope.Db.BodyAssessments.Add(row);
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return BodyAssessmentResult<BodyAssessmentResponse>.Ok(ToResponse(row, [], [], []));
    }

    // FR-007 / BR-024. Records Save or Delete for this assessment's photographs only.
    public async Task<BodyAssessmentResult<BodyAssessmentResponse>> SetPhotoRetentionAsync(
        Guid userId,
        string accessToken,
        Guid assessmentId,
        bool retainPhotos,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var assessment = await OwnedAsync(scope.Db, userId, assessmentId, cancellationToken);
        if (assessment is null)
        {
            return BodyAssessmentResult<BodyAssessmentResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        if (string.IsNullOrWhiteSpace(assessment.EstimateSummary))
        {
            return BodyAssessmentResult<BodyAssessmentResponse>.Fail(
                BodyAssessmentOutcome.RetentionDecisionNotReady);
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var media = await scope.Db.MediaFiles
            .Where(file => file.BodyAssessmentID == assessmentId
                && file.UserID == userId
                && file.BodyView != null)
            .OrderBy(file => file.BodyView)
            .ToListAsync(cancellationToken);

        if (retainPhotos)
        {
            // Do not flip a completed delete back to Retained; photographs are already gone.
            if (assessment.PhotoRetentionDecidedAt is not null && !assessment.PhotoRetentionChoice)
            {
                var pendingAfterDelete = await PendingCleanupsAsync(
                    scope.Db, userId, assessmentId, cancellationToken);
                await scope.CommitAsync(cancellationToken);
                var photosAfterDelete = await SignPhotosAsync(userId, accessToken, [], cancellationToken);
                return BodyAssessmentResult<BodyAssessmentResponse>.Ok(
                    ToResponse(assessment, [], photosAfterDelete, ToPendingDtos(pendingAfterDelete)));
            }

            assessment.PhotoRetentionChoice = true;
            assessment.PhotoRetentionDecidedAt = now;
            await scope.Db.SaveChangesAsync(cancellationToken);
            var retainedMedia = await MediaAsync(scope.Db, assessmentId, cancellationToken);
            var retainedPending = await PendingCleanupsAsync(scope.Db, userId, assessmentId, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            var retainedPhotos = await SignPhotosAsync(userId, accessToken, retainedMedia, cancellationToken);
            return BodyAssessmentResult<BodyAssessmentResponse>.Ok(
                ToResponse(assessment, ViewsFrom(retainedMedia), retainedPhotos, ToPendingDtos(retainedPending)));
        }

        // Delete photographs for this assessment. Keep EstimateSummary / assessment row.
        assessment.PhotoRetentionChoice = false;
        assessment.PhotoRetentionDecidedAt = now;

        var queued = new List<(string View, string Path, Guid CleanupId)>();
        foreach (var existing in media)
        {
            string path;
            try
            {
                path = MediaPathGuard.RequireOwnedPath(userId, existing.StoragePath);
            }
            catch (Exception)
            {
                continue;
            }

            var cleanup = new BodyPhotoStorageCleanup
            {
                CleanupID = Guid.NewGuid(),
                UserID = userId,
                BodyAssessmentID = assessmentId,
                Bucket = MediaPathGuard.BucketName,
                StoragePath = path,
                BodyView = existing.BodyView,
                Status = BodyPhotoCleanupStatuses.Pending,
                AttemptCount = 0,
                CreatedAt = now
            };
            scope.Db.MediaFiles.Remove(existing);
            scope.Db.BodyPhotoStorageCleanups.Add(cleanup);
            queued.Add((existing.BodyView ?? string.Empty, path, cleanup.CleanupID));
        }

        try
        {
            await scope.Db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Body assessment photo retention delete failed for assessment {AssessmentId}; leaving media rows intact. UserId={UserId}",
                assessmentId,
                userId);
            return BodyAssessmentResult<BodyAssessmentResponse>.Fail(BodyAssessmentOutcome.DatabaseFailed);
        }

        var anyPending = false;
        foreach (var item in queued)
        {
            var cleanupResult = await AttemptCleanupAsync(
                userId,
                accessToken,
                assessmentId,
                item.View,
                item.Path,
                item.CleanupId,
                cancellationToken);
            if (cleanupResult.Outcome == BodyAssessmentOutcome.StorageCleanupPending)
            {
                anyPending = true;
            }
        }

        await using var readScope = await _database.BeginAsync(userId, cancellationToken);
        var refreshed = await OwnedAsync(readScope.Db, userId, assessmentId, cancellationToken);
        if (refreshed is null)
        {
            return BodyAssessmentResult<BodyAssessmentResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        var remainingMedia = await MediaAsync(readScope.Db, assessmentId, cancellationToken);
        var pending = await PendingCleanupsAsync(readScope.Db, userId, assessmentId, cancellationToken);
        await readScope.CommitAsync(cancellationToken);
        var photos = await SignPhotosAsync(userId, accessToken, remainingMedia, cancellationToken);
        var response = ToResponse(refreshed, ViewsFrom(remainingMedia), photos, ToPendingDtos(pending));
        return anyPending || pending.Count > 0
            ? BodyAssessmentResult<BodyAssessmentResponse>.PendingCleanup(response)
            : BodyAssessmentResult<BodyAssessmentResponse>.Ok(response);
    }

    // FR-008. Completed assessments only (non-empty EstimateSummary). No photos or signed URLs.
    public async Task<BodyAssessmentResult<BodyAssessmentComparisonListResponse>> ListComparableAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        if (!await UserExistsAsync(scope.Db, userId, cancellationToken))
        {
            return BodyAssessmentResult<BodyAssessmentComparisonListResponse>.Fail(
                BodyAssessmentOutcome.AccountMissing);
        }

        var rows = await scope.Db.BodyAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderBy(item => item.CreatedAt)
            .ToListAsync(cancellationToken);

        var mediaCounts = await scope.Db.MediaFiles.AsNoTracking()
            .Where(file => file.UserID == userId
                && file.BodyAssessmentID != null
                && file.BodyView != null)
            .GroupBy(file => file.BodyAssessmentID!.Value)
            .Select(group => new { AssessmentId = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var mediaByAssessment = mediaCounts.ToDictionary(item => item.AssessmentId, item => item.Count);

        var items = rows
            .Where(row => !string.IsNullOrWhiteSpace(row.EstimateSummary))
            .Select(row => ToComparisonItem(row, mediaByAssessment.GetValueOrDefault(row.BodyAssessmentID)))
            .ToList();

        await scope.CommitAsync(cancellationToken);
        return BodyAssessmentResult<BodyAssessmentComparisonListResponse>.Ok(
            new BodyAssessmentComparisonListResponse
            {
                Items = items,
                TotalAssessmentCount = rows.Count,
                ComparableCount = items.Count
            });
    }

    public async Task<BodyAssessmentResult<BodyAssessmentComparisonResponse>> CompareAsync(
        Guid userId,
        Guid earlierId,
        Guid newerId,
        CancellationToken cancellationToken)
    {
        if (earlierId == newerId)
        {
            return BodyAssessmentResult<BodyAssessmentComparisonResponse>.Fail(
                BodyAssessmentOutcome.ComparisonInvalidPair);
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        if (!await UserExistsAsync(scope.Db, userId, cancellationToken))
        {
            return BodyAssessmentResult<BodyAssessmentComparisonResponse>.Fail(
                BodyAssessmentOutcome.AccountMissing);
        }

        var earlier = await OwnedAsync(scope.Db, userId, earlierId, cancellationToken);
        var newer = await OwnedAsync(scope.Db, userId, newerId, cancellationToken);
        if (earlier is null || newer is null)
        {
            return BodyAssessmentResult<BodyAssessmentComparisonResponse>.Fail(
                BodyAssessmentOutcome.NotFound);
        }

        if (string.IsNullOrWhiteSpace(earlier.EstimateSummary)
            || string.IsNullOrWhiteSpace(newer.EstimateSummary))
        {
            return BodyAssessmentResult<BodyAssessmentComparisonResponse>.Fail(
                BodyAssessmentOutcome.ComparisonNotReady);
        }

        // Normalize chronological order so "earlier" is always the older CreatedAt.
        if (earlier.CreatedAt > newer.CreatedAt)
        {
            (earlier, newer) = (newer, earlier);
        }

        var earlierPhotoCount = await scope.Db.MediaFiles.AsNoTracking()
            .CountAsync(
                file => file.UserID == userId
                    && file.BodyAssessmentID == earlier.BodyAssessmentID
                    && file.BodyView != null,
                cancellationToken);
        var newerPhotoCount = await scope.Db.MediaFiles.AsNoTracking()
            .CountAsync(
                file => file.UserID == userId
                    && file.BodyAssessmentID == newer.BodyAssessmentID
                    && file.BodyView != null,
                cancellationToken);

        await scope.CommitAsync(cancellationToken);

        var earlierItem = ToComparisonItem(earlier, earlierPhotoCount);
        var newerItem = ToComparisonItem(newer, newerPhotoCount);
        return BodyAssessmentResult<BodyAssessmentComparisonResponse>.Ok(
            new BodyAssessmentComparisonResponse
            {
                Earlier = earlierItem,
                Newer = newerItem,
                Rows =
                [
                    new BodyAssessmentComparisonRow
                    {
                        Id = "estimate-summary",
                        Label = "Assessment result",
                        Earlier = earlierItem.EstimateSummary,
                        Newer = newerItem.EstimateSummary,
                        Change =
                            "Stored assessment summaries are shown side by side. No numerical measurements are stored for automatic percentage or metric change calculations."
                    }
                ],
                LimitationNotice =
                    "Body assessments currently store a text estimate summary only. Numerical comparisons (for example BMI, circumference, or body-composition deltas) need structured measurement fields that are not present in the database yet. Photographs are never included in Comparison."
            });
    }

    public async Task<BodyAssessmentResult<BodyAssessmentResponse>> GetLatestAsync(
        Guid userId,
        string accessToken,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        if (!await UserExistsAsync(scope.Db, userId, cancellationToken))
        {
            return BodyAssessmentResult<BodyAssessmentResponse>.Fail(BodyAssessmentOutcome.AccountMissing);
        }

        var row = await scope.Db.BodyAssessments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            await scope.CommitAsync(cancellationToken);
            return BodyAssessmentResult<BodyAssessmentResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        var media = await MediaAsync(scope.Db, row.BodyAssessmentID, cancellationToken);
        var pending = await PendingCleanupsAsync(scope.Db, userId, row.BodyAssessmentID, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        var photos = await SignPhotosAsync(userId, accessToken, media, cancellationToken);
        return BodyAssessmentResult<BodyAssessmentResponse>.Ok(
            ToResponse(row, ViewsFrom(media), photos, ToPendingDtos(pending)));
    }

    public async Task<BodyAssessmentResult<BodyAssessmentResponse>> GetAsync(
        Guid userId,
        string accessToken,
        Guid assessmentId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var row = await OwnedAsync(scope.Db, userId, assessmentId, cancellationToken);
        if (row is null)
        {
            return BodyAssessmentResult<BodyAssessmentResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        var media = await MediaAsync(scope.Db, row.BodyAssessmentID, cancellationToken);
        var pending = await PendingCleanupsAsync(scope.Db, userId, row.BodyAssessmentID, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        var photos = await SignPhotosAsync(userId, accessToken, media, cancellationToken);
        return BodyAssessmentResult<BodyAssessmentResponse>.Ok(
            ToResponse(row, ViewsFrom(media), photos, ToPendingDtos(pending)));
    }

    public async Task<BodyAssessmentResult<BodyAssessmentPhotoResponse>> UploadPhotoAsync(
        Guid userId,
        string accessToken,
        Guid assessmentId,
        string? view,
        string? contentType,
        string? fileName,
        byte[] content,
        CancellationToken cancellationToken)
    {
        if (!BodyPhotoValidation.TryValidate(
                view,
                contentType,
                fileName,
                content,
                out var normalizedView,
                out var normalizedContentType,
                out var safeFileName,
                out var reason))
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Invalid(reason);
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var assessment = await OwnedAsync(scope.Db, userId, assessmentId, cancellationToken);
        if (assessment is null)
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        var existing = await scope.Db.MediaFiles
            .Where(file => file.BodyAssessmentID == assessmentId
                && file.UserID == userId
                && file.BodyView == normalizedView)
            .OrderByDescending(file => file.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var previousPath = existing?.StoragePath;

        await using var uploadStream = new MemoryStream(content, writable: false);
        var uploaded = await _storage.UploadAsync(
            userId,
            accessToken,
            safeFileName,
            normalizedContentType,
            uploadStream,
            cancellationToken);
        if (uploaded.Status != BodyPhotoStorageStatus.Success || string.IsNullOrWhiteSpace(uploaded.StoragePath))
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.StorageUnavailable);
        }

        var newPath = uploaded.StoragePath;
        try
        {
            if (existing is null)
            {
                scope.Db.MediaFiles.Add(new MediaFile
                {
                    MediaID = Guid.NewGuid(),
                    UserID = userId,
                    BodyAssessmentID = assessmentId,
                    StoragePath = newPath,
                    MediaType = "BodyPhoto",
                    BodyView = normalizedView,
                    CreatedAt = _clock.GetUtcNow().UtcDateTime
                });
            }
            else
            {
                existing.StoragePath = newPath;
                existing.CreatedAt = _clock.GetUtcNow().UtcDateTime;
            }

            await scope.Db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Body assessment photo DB write failed for assessment {AssessmentId}; removing new storage object.",
                assessmentId);
            var cleanup = await _storage.DeleteAsync(userId, accessToken, newPath, cancellationToken);
            if (cleanup.Status != BodyPhotoStorageStatus.Success)
            {
                _logger.LogError(
                    "Orphan cleanup failed for storage path after DB failure. AssessmentId={AssessmentId} Bucket={Bucket} ObjectName={ObjectName} FailureCode={FailureCode}. Deletion was not confirmed.",
                    assessmentId,
                    MediaPathGuard.BucketName,
                    StorageObjectName(newPath),
                    cleanup.FailureCode ?? "unknown");
            }

            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.DatabaseFailed);
        }

        if (!string.IsNullOrWhiteSpace(previousPath) && !string.Equals(previousPath, newPath, StringComparison.Ordinal))
        {
            var removed = await _storage.DeleteAsync(userId, accessToken, previousPath, cancellationToken);
            if (removed.Status != BodyPhotoStorageStatus.Success)
            {
                // Replacement already committed the new MediaFile path. Queue the old
                // object so RetryPhotoCleanupAsync can finish Storage deletion later.
                var now = _clock.GetUtcNow().UtcDateTime;
                var cleanup = new BodyPhotoStorageCleanup
                {
                    CleanupID = Guid.NewGuid(),
                    UserID = userId,
                    BodyAssessmentID = assessmentId,
                    Bucket = MediaPathGuard.BucketName,
                    StoragePath = previousPath,
                    BodyView = normalizedView,
                    Status = BodyPhotoCleanupStatuses.Pending,
                    LastFailureCode = removed.FailureCode ?? "storage_delete_failed",
                    AttemptCount = 1,
                    CreatedAt = now,
                    LastAttemptAt = now
                };

                await using (var cleanupScope = await _database.BeginAsync(userId, cancellationToken))
                {
                    cleanupScope.Db.BodyPhotoStorageCleanups.Add(cleanup);
                    try
                    {
                        await cleanupScope.Db.SaveChangesAsync(cancellationToken);
                        await cleanupScope.CommitAsync(cancellationToken);
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError(
                            exception,
                            "Previous body photo cleanup failed after replacement and could not be queued. AssessmentId={AssessmentId} Bucket={Bucket} ObjectName={ObjectName} FailureCode={FailureCode}. Deletion was not confirmed.",
                            assessmentId,
                            MediaPathGuard.BucketName,
                            StorageObjectName(previousPath),
                            removed.FailureCode ?? "unknown");
                        return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Ok(
                            await BuildPhotoResponseAsync(
                                userId,
                                accessToken,
                                assessmentId,
                                normalizedView,
                                newPath,
                                cancellationToken));
                    }
                }

                _logger.LogWarning(
                    "Previous body photo cleanup pending after successful replacement. AssessmentId={AssessmentId} CleanupId={CleanupId} FailureCode={FailureCode}.",
                    assessmentId,
                    cleanup.CleanupID,
                    cleanup.LastFailureCode);

                return BodyAssessmentResult<BodyAssessmentPhotoResponse>.PendingCleanup(
                    await BuildPhotoResponseAsync(
                        userId,
                        accessToken,
                        assessmentId,
                        normalizedView,
                        newPath,
                        cancellationToken,
                        storageCleanupPending: true,
                        cleanupId: cleanup.CleanupID,
                        cleanupStatus: BodyPhotoCleanupStatuses.Pending,
                        cleanupFailureCode: cleanup.LastFailureCode));
            }
        }

        return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Ok(
            await BuildPhotoResponseAsync(userId, accessToken, assessmentId, normalizedView, newPath, cancellationToken));
    }

    public async Task<BodyAssessmentResult<BodyAssessmentPhotoResponse>> RemovePhotoAsync(
        Guid userId,
        string accessToken,
        Guid assessmentId,
        string? view,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(view)
            || !DomainRules.BodyViews.All.Contains(view, StringComparer.Ordinal))
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Invalid(BodyPhotoInvalidReason.InvalidView);
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var assessment = await OwnedAsync(scope.Db, userId, assessmentId, cancellationToken);
        if (assessment is null)
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        var existing = await scope.Db.MediaFiles
            .Where(file => file.BodyAssessmentID == assessmentId
                && file.UserID == userId
                && file.BodyView == view)
            .OrderByDescending(file => file.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        string path;
        try
        {
            path = MediaPathGuard.RequireOwnedPath(userId, existing.StoragePath);
        }
        catch (Exception)
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var cleanup = new BodyPhotoStorageCleanup
        {
            CleanupID = Guid.NewGuid(),
            UserID = userId,
            BodyAssessmentID = assessmentId,
            Bucket = MediaPathGuard.BucketName,
            StoragePath = path,
            BodyView = view,
            Status = BodyPhotoCleanupStatuses.Pending,
            AttemptCount = 0,
            CreatedAt = now
        };

        scope.Db.MediaFiles.Remove(existing);
        scope.Db.BodyPhotoStorageCleanups.Add(cleanup);
        try
        {
            await scope.Db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Body assessment photo DB remove failed for assessment {AssessmentId}; leaving storage object and row intact. UserId={UserId}",
                assessmentId,
                userId);
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.DatabaseFailed);
        }

        return await AttemptCleanupAsync(
            userId,
            accessToken,
            assessmentId,
            view,
            path,
            cleanup.CleanupID,
            cancellationToken);
    }

    public async Task<BodyAssessmentResult<BodyAssessmentPhotoResponse>> RetryPhotoCleanupAsync(
        Guid userId,
        string accessToken,
        Guid assessmentId,
        Guid cleanupId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var assessment = await OwnedAsync(scope.Db, userId, assessmentId, cancellationToken);
        if (assessment is null)
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        var cleanup = await scope.Db.BodyPhotoStorageCleanups
            .FirstOrDefaultAsync(
                item => item.CleanupID == cleanupId
                    && item.UserID == userId
                    && item.BodyAssessmentID == assessmentId,
                cancellationToken);
        if (cleanup is null)
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        string path;
        try
        {
            path = MediaPathGuard.RequireOwnedPath(userId, cleanup.StoragePath);
        }
        catch (Exception)
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        if (!string.Equals(cleanup.Bucket, MediaPathGuard.BucketName, StringComparison.Ordinal))
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        var view = cleanup.BodyView ?? string.Empty;
        await scope.CommitAsync(cancellationToken);

        if (string.Equals(cleanup.Status, BodyPhotoCleanupStatuses.Completed, StringComparison.Ordinal))
        {
            var completed = await BuildPhotoResponseAsync(
                userId,
                accessToken,
                assessmentId,
                view,
                path,
                cancellationToken,
                storageCleanupPending: false,
                cleanupId: cleanup.CleanupID,
                cleanupStatus: BodyPhotoCleanupStatuses.Completed);
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Ok(completed);
        }

        return await AttemptCleanupAsync(
            userId,
            accessToken,
            assessmentId,
            view,
            path,
            cleanup.CleanupID,
            cancellationToken);
    }

    // FR-006. Whether analysis sends photographs to an external AI provider (drives the consent step).
    // Log-safe identifier for a Storage object: only the generated object name ({view}-{guid}.{ext}), never the
    // full path, which starts with the user's ID. The path itself stays in the database and cleanup rows.
    internal static string StorageObjectName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "unknown";
        }

        var slash = path.LastIndexOf('/');
        return slash >= 0 ? path[(slash + 1)..] : path;
    }

    public BodyAssessmentProviderResponse DescribeProvider() => new()
    {
        Mode = _ai.SendsPhotosToExternalProvider ? "External" : "Simulated",
        ExternalAiConsentRequired = _ai.SendsPhotosToExternalProvider,
        ProviderDisplayName = _ai.SendsPhotosToExternalProvider ? _providerDisplayName : null,
        ProviderCountry = _ai.SendsPhotosToExternalProvider ? _providerCountry : null,
        ConsentVersion = _ai.SendsPhotosToExternalProvider ? BodyAssessmentConsent.CurrentVersion : null
    };

    // accessToken is the caller's JWT for reading their own Storage objects; externalAiConsent is the
    // user's explicit agreement, for this request, to send the photos to an external AI provider, given
    // to the consent wording named by consentVersion. None of them is needed by the simulated provider.
    public async Task<BodyAssessmentResult<BodyAssessmentAnalyzeResponse>> AnalyzeAsync(
        Guid userId,
        Guid assessmentId,
        CancellationToken cancellationToken,
        string? accessToken = null,
        bool externalAiConsent = false,
        string? consentVersion = null)
    {
        IReadOnlyList<MediaFile> media;
        await using (var read = await _database.BeginAsync(userId, cancellationToken))
        {
            var owned = await OwnedAsync(read.Db, userId, assessmentId, cancellationToken);
            if (owned is null)
            {
                return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(BodyAssessmentOutcome.NotFound);
            }

            media = (await MediaAsync(read.Db, assessmentId, cancellationToken))
                .Where(file => file.UserID == userId)
                .ToList();
            await read.CommitAsync(cancellationToken);
        }

        var views = ViewsFrom(media);
        if (views.Count == 0)
        {
            return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(BodyAssessmentOutcome.NoPhotosForAnalyze);
        }

        var photos = new List<BodyAssessmentPhoto>();
        if (_ai.SendsPhotosToExternalProvider)
        {
            // Nothing leaves the server, and nothing is downloaded, without consent for this request
            // to the current consent wording.
            if (!externalAiConsent)
            {
                return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(
                    BodyAssessmentOutcome.ExternalAiConsentRequired,
                    "Agree to send your photos to the AI provider before running the AI assessment.");
            }

            if (!BodyAssessmentConsent.IsCurrent(consentVersion))
            {
                return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(
                    BodyAssessmentOutcome.ExternalAiConsentRequired,
                    "The consent information has been updated. Review it and agree again before your photos are sent.");
            }

            if (string.IsNullOrWhiteSpace(accessToken))
            {
                return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(BodyAssessmentOutcome.StorageUnavailable);
            }

            foreach (var file in media.Where(file => file.BodyView is not null))
            {
                var downloaded = await _storage.DownloadAsync(userId, accessToken, file.StoragePath, cancellationToken);
                if (downloaded.Status != BodyPhotoStorageStatus.Success || downloaded.Content is null)
                {
                    _logger.LogWarning(
                        "Body assessment photo could not be read for analysis. AssessmentId={AssessmentId} View={View} Failure={FailureCode}",
                        assessmentId,
                        file.BodyView,
                        downloaded.FailureCode ?? "(none)");
                    return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(BodyAssessmentOutcome.StorageUnavailable);
                }

                var contentType = BodyPhotoValidation.DetectContentType(downloaded.Content);
                if (contentType is null)
                {
                    return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(
                        BodyAssessmentOutcome.AnalysisNotUsable,
                        $"The {file.BodyView} photo is not a readable JPEG, PNG or WebP image. Replace it and try again.");
                }

                photos.Add(new BodyAssessmentPhoto(file.BodyView!, contentType, downloaded.Content));
            }
        }

        BodyAssessmentAiResult ai;
        try
        {
            ai = await _ai.AnalyzeAsync(
                new BodyAssessmentAiRequest(assessmentId, userId, views, photos),
                cancellationToken);
        }
        catch (BodyAssessmentAnalysisNotUsableException exception)
        {
            return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(BodyAssessmentOutcome.AnalysisNotUsable, exception.Message);
        }
        catch (BodyAssessmentAnalysisUnavailableException exception)
        {
            return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(BodyAssessmentOutcome.AnalysisUnavailable, exception.Message);
        }

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var assessment = await OwnedAsync(scope.Db, userId, assessmentId, cancellationToken);
        if (assessment is null)
        {
            return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        // The estimate must describe the photos that were analyzed.
        var current = await MediaAsync(scope.Db, assessmentId, cancellationToken);
        if (!current.Select(file => file.MediaID).OrderBy(id => id)
                .SequenceEqual(media.Select(file => file.MediaID).OrderBy(id => id)))
        {
            return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(
                BodyAssessmentOutcome.PhotosChangedDuringAnalysis,
                "Your photos changed while the assessment was running. Run it again.");
        }

        assessment.EstimateSummary = ai.Summary;
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Ok(new BodyAssessmentAnalyzeResponse
        {
            BodyAssessmentId = assessmentId,
            EstimateSummary = ai.Summary,
            IsSimulated = ai.IsSimulated,
            UploadedViews = views,
            Estimate = ai.Estimate is null ? null : BodyAssessmentEstimateDto.From(ai.Estimate)
        });
    }

    private async Task<BodyAssessmentResult<BodyAssessmentPhotoResponse>> AttemptCleanupAsync(
        Guid userId,
        string accessToken,
        Guid assessmentId,
        string view,
        string path,
        Guid cleanupId,
        CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var deleted = await _storage.DeleteAsync(userId, accessToken, path, cancellationToken);

        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var cleanup = await scope.Db.BodyPhotoStorageCleanups
            .FirstOrDefaultAsync(
                item => item.CleanupID == cleanupId && item.UserID == userId,
                cancellationToken);
        if (cleanup is null)
        {
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        cleanup.AttemptCount += 1;
        cleanup.LastAttemptAt = now;

        if (deleted.Status == BodyPhotoStorageStatus.Success)
        {
            cleanup.Status = BodyPhotoCleanupStatuses.Completed;
            cleanup.CompletedAt = now;
            cleanup.LastFailureCode = null;
            await scope.Db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);

            _logger.LogInformation(
                "Body assessment storage cleanup completed. AssessmentId={AssessmentId} CleanupId={CleanupId} AttemptCount={AttemptCount}",
                assessmentId,
                cleanupId,
                cleanup.AttemptCount);

            BodyAssessmentPhotoResponse complete;
            try
            {
                complete = await BuildPhotoResponseAsync(
                    userId,
                    accessToken,
                    assessmentId,
                    view,
                    path,
                    cancellationToken,
                    storageCleanupPending: false,
                    cleanupId: cleanupId,
                    cleanupStatus: BodyPhotoCleanupStatuses.Completed);
            }
            catch (UserDatabaseUnavailableException exception)
            {
                // The removal and the Storage cleanup are already committed. Reporting a failure here made the
                // client repeat a change that had succeeded, so report the success and ask it to reload.
                _logger.LogWarning(
                    "Body assessment photo cleanup completed but the follow-up read failed; returning success with refresh needed. AssessmentId={AssessmentId} CleanupId={CleanupId} Reason={Reason}",
                    assessmentId,
                    cleanupId,
                    (exception.InnerException ?? exception).GetType().Name);
                complete = new BodyAssessmentPhotoResponse
                {
                    BodyAssessmentId = assessmentId,
                    View = view,
                    StoragePath = path,
                    UploadedViews = [],
                    Photos = [],
                    StorageCleanupPending = false,
                    CleanupId = cleanupId,
                    CleanupStatus = BodyPhotoCleanupStatuses.Completed,
                    PendingCleanups = [],
                    RefreshNeeded = true
                };
            }

            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Ok(complete);
        }

        cleanup.LastFailureCode = deleted.FailureCode ?? "storage_delete_failed";
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        _logger.LogWarning(
            "Body assessment storage cleanup still pending. AssessmentId={AssessmentId} CleanupId={CleanupId} FailureCode={FailureCode} AttemptCount={AttemptCount} Status={Status}",
            assessmentId,
            cleanupId,
            cleanup.LastFailureCode,
            cleanup.AttemptCount,
            cleanup.Status);

        var pending = await BuildPhotoResponseAsync(
            userId,
            accessToken,
            assessmentId,
            view,
            path,
            cancellationToken,
            storageCleanupPending: true,
            cleanupId: cleanupId,
            cleanupStatus: BodyPhotoCleanupStatuses.Pending,
            cleanupFailureCode: cleanup.LastFailureCode);
        return BodyAssessmentResult<BodyAssessmentPhotoResponse>.PendingCleanup(pending);
    }

    private async Task<BodyAssessmentPhotoResponse> BuildPhotoResponseAsync(
        Guid userId,
        string accessToken,
        Guid assessmentId,
        string view,
        string storagePath,
        CancellationToken cancellationToken,
        bool storageCleanupPending = false,
        Guid? cleanupId = null,
        string? cleanupStatus = null,
        string? cleanupFailureCode = null)
    {
        await using var readScope = await _database.BeginAsync(userId, cancellationToken);
        var media = await MediaAsync(readScope.Db, assessmentId, cancellationToken);
        var pendingRows = await PendingCleanupsAsync(readScope.Db, userId, assessmentId, cancellationToken);
        await readScope.CommitAsync(cancellationToken);
        var photos = await SignPhotosAsync(userId, accessToken, media, cancellationToken);
        var preview = photos.FirstOrDefault(item => item.View == view);

        return new BodyAssessmentPhotoResponse
        {
            BodyAssessmentId = assessmentId,
            View = view,
            StoragePath = storagePath,
            PreviewUrl = preview?.PreviewUrl,
            PreviewExpiresAt = preview?.ExpiresAt,
            UploadedViews = ViewsFrom(media),
            Photos = photos,
            StorageCleanupPending = storageCleanupPending,
            CleanupId = cleanupId,
            CleanupStatus = cleanupStatus,
            CleanupFailureCode = cleanupFailureCode,
            PendingCleanups = ToPendingDtos(pendingRows)
        };
    }

    private async Task<IReadOnlyList<BodyAssessmentPhotoPreview>> SignPhotosAsync(
        Guid userId,
        string accessToken,
        IReadOnlyList<MediaFile> media,
        CancellationToken cancellationToken)
    {
        var photos = new List<BodyAssessmentPhotoPreview>();
        foreach (var file in media)
        {
            if (string.IsNullOrWhiteSpace(file.BodyView) || string.IsNullOrWhiteSpace(file.StoragePath))
            {
                continue;
            }

            var signed = await _storage.CreateSignedUrlAsync(
                userId,
                accessToken,
                file.StoragePath,
                SupabaseBodyPhotoStorage.DefaultSignedUrlSeconds,
                cancellationToken);
            if (signed.Status != BodyPhotoStorageStatus.Success || string.IsNullOrWhiteSpace(signed.SignedUrl))
            {
                _logger.LogWarning(
                    "Could not create a preview URL for body view {View}. UserId={UserId} FailureCode={FailureCode}.",
                    file.BodyView,
                    userId,
                    signed.FailureCode ?? "unknown");
                continue;
            }

            photos.Add(new BodyAssessmentPhotoPreview
            {
                View = file.BodyView,
                PreviewUrl = signed.SignedUrl,
                ExpiresAt = signed.ExpiresAt
            });
        }

        return photos;
    }

    private static async Task<bool> UserExistsAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking().AnyAsync(user => user.UserID == userId, cancellationToken);

    private static async Task<BodyAssessment?> OwnedAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid assessmentId,
        CancellationToken cancellationToken) =>
        await db.BodyAssessments
            .FirstOrDefaultAsync(
                item => item.BodyAssessmentID == assessmentId && item.UserID == userId,
                cancellationToken);

    private static async Task<IReadOnlyList<MediaFile>> MediaAsync(
        ApplicationDbContext db,
        Guid assessmentId,
        CancellationToken cancellationToken) =>
        await db.MediaFiles.AsNoTracking()
            .Where(file => file.BodyAssessmentID == assessmentId && file.BodyView != null)
            .OrderBy(file => file.BodyView)
            .ToListAsync(cancellationToken);

    private static async Task<IReadOnlyList<BodyPhotoStorageCleanup>> PendingCleanupsAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid assessmentId,
        CancellationToken cancellationToken) =>
        await db.BodyPhotoStorageCleanups.AsNoTracking()
            .Where(item => item.UserID == userId
                && item.BodyAssessmentID == assessmentId
                && item.Status == BodyPhotoCleanupStatuses.Pending)
            .OrderBy(item => item.CreatedAt)
            .ToListAsync(cancellationToken);

    private static async Task<IReadOnlyList<string>> ViewsAsync(
        ApplicationDbContext db,
        Guid assessmentId,
        CancellationToken cancellationToken) =>
        ViewsFrom(await MediaAsync(db, assessmentId, cancellationToken));

    private static IReadOnlyList<string> ViewsFrom(IReadOnlyList<MediaFile> media) =>
        media
            .Where(file => file.BodyView != null)
            .Select(file => file.BodyView!)
            .Distinct()
            .OrderBy(view => view)
            .ToList();

    private static IReadOnlyList<BodyAssessmentPendingCleanup> ToPendingDtos(
        IReadOnlyList<BodyPhotoStorageCleanup> rows) =>
        rows.Select(row => new BodyAssessmentPendingCleanup
        {
            CleanupId = row.CleanupID,
            BodyAssessmentId = row.BodyAssessmentID,
            View = row.BodyView ?? string.Empty,
            Bucket = row.Bucket,
            StoragePath = row.StoragePath,
            Status = row.Status,
            LastFailureCode = row.LastFailureCode,
            AttemptCount = row.AttemptCount,
            CreatedAt = row.CreatedAt,
            LastAttemptAt = row.LastAttemptAt
        }).ToList();

    private static BodyAssessmentResponse ToResponse(
        BodyAssessment row,
        IReadOnlyList<string> views,
        IReadOnlyList<BodyAssessmentPhotoPreview> photos,
        IReadOnlyList<BodyAssessmentPendingCleanup> pendingCleanups)
    {
        var status = BodyPhotoRetentionStatuses.Resolve(row, views.Count, pendingCleanups.Count);
        return new BodyAssessmentResponse
        {
            BodyAssessmentId = row.BodyAssessmentID,
            CreatedAt = row.CreatedAt,
            EstimateSummary = row.EstimateSummary,
            IsSimulated = !string.IsNullOrWhiteSpace(row.EstimateSummary)
                && row.EstimateSummary.Contains("SIMULATED", StringComparison.OrdinalIgnoreCase),
            UploadedViews = views,
            Photos = photos,
            PendingCleanups = pendingCleanups,
            PhotoRetentionChoice = row.PhotoRetentionChoice,
            PhotoRetentionDecidedAt = row.PhotoRetentionDecidedAt,
            PhotoRetentionDecisionRequired = status == BodyPhotoRetentionStatuses.DecisionRequired,
            PhotoRetentionStatus = status
        };
    }

    private static BodyAssessmentComparisonItem ToComparisonItem(BodyAssessment row, int mediaCount)
    {
        var status = BodyPhotoRetentionStatuses.Resolve(row, mediaCount, pendingCleanupCount: 0);
        var summary = row.EstimateSummary?.Trim() ?? string.Empty;
        return new BodyAssessmentComparisonItem
        {
            BodyAssessmentId = row.BodyAssessmentID,
            CreatedAt = row.CreatedAt,
            EstimateSummary = summary,
            IsSimulated = summary.Contains("SIMULATED", StringComparison.OrdinalIgnoreCase),
            PhotoRetentionStatus = status,
            PhotosRetained = status == BodyPhotoRetentionStatuses.Retained,
            HasBodyPhotos = mediaCount > 0
        };
    }
}
