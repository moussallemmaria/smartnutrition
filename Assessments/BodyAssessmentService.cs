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
    StorageCleanupPending
}

public sealed class BodyAssessmentResult<T>
{
    private BodyAssessmentResult(BodyAssessmentOutcome outcome, T? value, BodyPhotoInvalidReason? invalidReason = null)
    {
        Outcome = outcome;
        Value = value;
        InvalidReason = invalidReason;
    }

    public BodyAssessmentOutcome Outcome { get; }
    public T? Value { get; }
    public BodyPhotoInvalidReason? InvalidReason { get; }

    public static BodyAssessmentResult<T> Ok(T value) => new(BodyAssessmentOutcome.Success, value);
    public static BodyAssessmentResult<T> PendingCleanup(T value) =>
        new(BodyAssessmentOutcome.StorageCleanupPending, value);
    public static BodyAssessmentResult<T> Fail(BodyAssessmentOutcome outcome) => new(outcome, default);
    public static BodyAssessmentResult<T> Invalid(BodyPhotoInvalidReason reason) =>
        new(BodyAssessmentOutcome.InvalidPhoto, default, reason);
}

// FR-006. Orchestrates Storage + DB. Simulated AI never reads photo bytes.
public sealed class BodyAssessmentService
{
    private readonly IUserDatabase _database;
    private readonly IBodyPhotoStorage _storage;
    private readonly IBodyAssessmentAiProvider _ai;
    private readonly TimeProvider _clock;
    private readonly ILogger<BodyAssessmentService> _logger;

    public BodyAssessmentService(
        IUserDatabase database,
        IBodyPhotoStorage storage,
        IBodyAssessmentAiProvider ai,
        TimeProvider clock,
        ILogger<BodyAssessmentService> logger)
    {
        _database = database;
        _storage = storage;
        _ai = ai;
        _clock = clock;
        _logger = logger;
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
            PhotoRetentionChoice = false
        };
        scope.Db.BodyAssessments.Add(row);
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return BodyAssessmentResult<BodyAssessmentResponse>.Ok(ToResponse(row, [], [], []));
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
                    "Orphan cleanup failed for storage path after DB failure. UserId={UserId} AssessmentId={AssessmentId} Bucket={Bucket} StoragePath={StoragePath} FailureCode={FailureCode}. Deletion was not confirmed.",
                    userId,
                    assessmentId,
                    MediaPathGuard.BucketName,
                    newPath,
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
                            "Previous body photo cleanup failed after replacement and could not be queued. UserId={UserId} AssessmentId={AssessmentId} Bucket={Bucket} StoragePath={StoragePath} FailureCode={FailureCode}. Deletion was not confirmed.",
                            userId,
                            assessmentId,
                            MediaPathGuard.BucketName,
                            previousPath,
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
                    "Previous body photo cleanup pending after successful replacement. UserId={UserId} AssessmentId={AssessmentId} CleanupId={CleanupId} Bucket={Bucket} StoragePath={StoragePath} FailureCode={FailureCode}.",
                    userId,
                    assessmentId,
                    cleanup.CleanupID,
                    MediaPathGuard.BucketName,
                    previousPath,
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

    public async Task<BodyAssessmentResult<BodyAssessmentAnalyzeResponse>> AnalyzeAsync(
        Guid userId,
        Guid assessmentId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var assessment = await OwnedAsync(scope.Db, userId, assessmentId, cancellationToken);
        if (assessment is null)
        {
            return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(BodyAssessmentOutcome.NotFound);
        }

        var views = await ViewsAsync(scope.Db, assessmentId, cancellationToken);
        if (views.Count == 0)
        {
            return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Fail(BodyAssessmentOutcome.NoPhotosForAnalyze);
        }

        var ai = await _ai.AnalyzeAsync(
            new BodyAssessmentAiRequest(assessmentId, userId, views),
            cancellationToken);
        assessment.EstimateSummary = ai.Summary;
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        return BodyAssessmentResult<BodyAssessmentAnalyzeResponse>.Ok(new BodyAssessmentAnalyzeResponse
        {
            BodyAssessmentId = assessmentId,
            EstimateSummary = ai.Summary,
            IsSimulated = ai.IsSimulated,
            UploadedViews = views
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
                "Body assessment storage cleanup completed. UserId={UserId} AssessmentId={AssessmentId} CleanupId={CleanupId} Bucket={Bucket} StoragePath={StoragePath} AttemptCount={AttemptCount}",
                userId,
                assessmentId,
                cleanupId,
                MediaPathGuard.BucketName,
                path,
                cleanup.AttemptCount);

            var complete = await BuildPhotoResponseAsync(
                userId,
                accessToken,
                assessmentId,
                view,
                path,
                cancellationToken,
                storageCleanupPending: false,
                cleanupId: cleanupId,
                cleanupStatus: BodyPhotoCleanupStatuses.Completed);
            return BodyAssessmentResult<BodyAssessmentPhotoResponse>.Ok(complete);
        }

        cleanup.LastFailureCode = deleted.FailureCode ?? "storage_delete_failed";
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        _logger.LogWarning(
            "Body assessment storage cleanup still pending. UserId={UserId} AssessmentId={AssessmentId} CleanupId={CleanupId} Bucket={Bucket} StoragePath={StoragePath} FailureCode={FailureCode} AttemptCount={AttemptCount} Status={Status}",
            userId,
            assessmentId,
            cleanupId,
            MediaPathGuard.BucketName,
            path,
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
        IReadOnlyList<BodyAssessmentPendingCleanup> pendingCleanups) =>
        new()
        {
            BodyAssessmentId = row.BodyAssessmentID,
            CreatedAt = row.CreatedAt,
            EstimateSummary = row.EstimateSummary,
            IsSimulated = !string.IsNullOrWhiteSpace(row.EstimateSummary)
                && row.EstimateSummary.Contains("SIMULATED", StringComparison.OrdinalIgnoreCase),
            UploadedViews = views,
            Photos = photos,
            PendingCleanups = pendingCleanups
        };
}
