using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Assessments;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;

namespace SmartNutrition.Progress;

public enum ProgressPhotoOutcome
{
    Success,
    NotFound,
    UnsupportedRole,
    InvalidPhoto,
    LimitReached,
    StorageUnavailable,
}

public sealed record ProgressPhotoResult<T>(ProgressPhotoOutcome Outcome, T? Value, string? Message = null)
    where T : class
{
    public static ProgressPhotoResult<T> Ok(T value) => new(ProgressPhotoOutcome.Success, value);
    public static ProgressPhotoResult<T> Fail(ProgressPhotoOutcome outcome, string message) => new(outcome, null, message);
}

/// <summary>One saved progress photo. The URL is a short-lived signed URL to the private bucket, or null when unavailable.</summary>
public sealed class ProgressPhotoItem
{
    public Guid PhotoId { get; init; }
    public DateTime CreatedAt { get; init; }
    public string? Url { get; init; }
    public DateTimeOffset? UrlExpiresAt { get; init; }
}

public sealed class ProgressPhotoList
{
    public IReadOnlyList<ProgressPhotoItem> Photos { get; init; } = [];
    public int MaxPhotos { get; init; }
}

public sealed class ProgressPhotoDeleted
{
    public Guid PhotoId { get; init; }
}

/// <summary>
/// FR-080 Progress Photos: a Regular User saves, lists, views, compares and deletes their own progress photos.
/// <list type="bullet">
/// <item>Reuses <c>MediaFiles</c> with <c>MediaType = ProgressPhoto</c> (already allowed by CK_MediaFiles_MediaType), no
/// body assessment, progress record or body view. No new table, bucket or policy.</item>
/// <item>Bytes go to the existing private <c>nutrition-photos</c> bucket under <c>{userId}/progress-{guid}.ext</c>
/// through <see cref="IBodyPhotoStorage"/> with the user's own JWT (Storage RLS). Only short-lived signed URLs are
/// returned; never a public URL or the storage path.</item>
/// <item>The owner is the token's user. Every query filters by that user and by ProgressPhoto, on the user-scoped
/// database (RLS), so another user's photo is simply not found (404).</item>
/// <item>Image rules are the existing photo rules (JPEG, PNG or WebP, 5 MiB, content must match the type).</item>
/// <item>Body-assessment photos (FR-006/007) and their retention are untouched: those rows have a body view or an
/// assessment, and their queries filter on that.</item>
/// <item>Delete removes the storage object first (an already missing object counts as removed), then the row; if
/// storage cannot be reached, nothing is removed and the user can retry.</item>
/// </list>
/// </summary>
public sealed class ProgressPhotoService
{
    public const string MediaType = "ProgressPhoto";
    public const int MaxPhotos = 100;
    public const int MaxListed = 100;
    public const int SignedUrlSeconds = 900;

    public static class Messages
    {
        public const string UnsupportedRole = "Progress photos are available to regular users.";
        public const string NotFound = "This progress photo was not found.";
        public const string Empty = "Choose a photo first.";
        public const string TooLarge = "The photo is larger than 5 MB. Choose a smaller photo.";
        public const string UnsupportedType = "Use a JPEG, PNG or WebP photo.";
        public const string ContentMismatch = "This file is not a valid JPEG, PNG or WebP image.";
        public const string LimitReached = "You have saved 100 progress photos. Delete one before adding another.";
        public const string StorageUnavailable = "The photo could not be saved right now. Nothing was stored. Try again in a moment.";
        public const string DeleteUnavailable = "The photo could not be deleted right now. Nothing was removed. Try again in a moment.";
    }

    private readonly IUserDatabase _database;
    private readonly IBodyPhotoStorage _storage;
    private readonly TimeProvider _clock;

    public ProgressPhotoService(IUserDatabase database, IBodyPhotoStorage storage, TimeProvider clock)
    {
        _database = database;
        _storage = storage;
        _clock = clock;
    }

    /// <summary>The user's progress photos, newest first, each with a short-lived signed URL.</summary>
    public async Task<ProgressPhotoResult<ProgressPhotoList>> ListAsync(Guid userId, string accessToken, CancellationToken cancellationToken)
    {
        List<MediaFile> rows;
        await using (var scope = await _database.BeginAsync(userId, cancellationToken))
        {
            if (!await IsRegularUserAsync(scope.Db, userId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return ProgressPhotoResult<ProgressPhotoList>.Fail(ProgressPhotoOutcome.UnsupportedRole, Messages.UnsupportedRole);
            }

            rows = await Own(scope.Db, userId)
                .OrderByDescending(file => file.CreatedAt)
                .ThenByDescending(file => file.MediaID)
                .Take(MaxListed)
                .ToListAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }

        var items = new List<ProgressPhotoItem>(rows.Count);
        foreach (var row in rows)
        {
            var signed = await _storage.CreateSignedUrlAsync(userId, accessToken, row.StoragePath, SignedUrlSeconds, cancellationToken);
            var ok = signed.Status == BodyPhotoStorageStatus.Success && !string.IsNullOrWhiteSpace(signed.SignedUrl);
            items.Add(new ProgressPhotoItem
            {
                PhotoId = row.MediaID,
                CreatedAt = DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc),
                Url = ok ? signed.SignedUrl : null,
                UrlExpiresAt = ok ? signed.ExpiresAt : null,
            });
        }

        return ProgressPhotoResult<ProgressPhotoList>.Ok(new ProgressPhotoList { Photos = items, MaxPhotos = MaxPhotos });
    }

    /// <summary>Validates and saves one photo: storage first, then the row; the object is removed again if the row fails.</summary>
    public async Task<ProgressPhotoResult<ProgressPhotoItem>> UploadAsync(
        Guid userId,
        string accessToken,
        string? contentType,
        string? fileName,
        byte[] content,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        if (!await IsRegularUserAsync(scope.Db, userId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return ProgressPhotoResult<ProgressPhotoItem>.Fail(ProgressPhotoOutcome.UnsupportedRole, Messages.UnsupportedRole);
        }

        if (!FoodPhotoValidation.TryValidate(contentType, fileName, content, out var normalizedType, out var validatedName, out var reason))
        {
            await scope.CommitAsync(cancellationToken);
            return ProgressPhotoResult<ProgressPhotoItem>.Fail(ProgressPhotoOutcome.InvalidPhoto, reason switch
            {
                FoodPhotoInvalidReason.EmptyFile => Messages.Empty,
                FoodPhotoInvalidReason.TooLarge => Messages.TooLarge,
                FoodPhotoInvalidReason.ContentMismatch => Messages.ContentMismatch,
                _ => Messages.UnsupportedType,
            });
        }

        if (await Own(scope.Db, userId).CountAsync(cancellationToken) >= MaxPhotos)
        {
            await scope.CommitAsync(cancellationToken);
            return ProgressPhotoResult<ProgressPhotoItem>.Fail(ProgressPhotoOutcome.LimitReached, Messages.LimitReached);
        }

        var safeFileName = $"progress-{Guid.NewGuid():N}{Path.GetExtension(validatedName)}";
        await using var uploadStream = new MemoryStream(content, writable: false);
        var uploaded = await _storage.UploadAsync(userId, accessToken, safeFileName, normalizedType, uploadStream, cancellationToken);
        if (uploaded.Status != BodyPhotoStorageStatus.Success || string.IsNullOrWhiteSpace(uploaded.StoragePath))
        {
            await scope.CommitAsync(cancellationToken);
            return ProgressPhotoResult<ProgressPhotoItem>.Fail(ProgressPhotoOutcome.StorageUnavailable, Messages.StorageUnavailable);
        }

        var row = new MediaFile
        {
            MediaID = Guid.NewGuid(),
            UserID = userId,
            BodyAssessmentID = null,
            ProgressRecordID = null,
            StoragePath = MediaPathGuard.RequireOwnedPath(userId, uploaded.StoragePath),
            MediaType = MediaType,
            BodyView = null,
            CreatedAt = _clock.GetUtcNow().UtcDateTime,
        };
        try
        {
            scope.Db.MediaFiles.Add(row);
            await scope.Db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is DbUpdateException or NpgsqlException or InvalidOperationException)
        {
            // Never leave an object without its row.
            await _storage.DeleteAsync(userId, accessToken, uploaded.StoragePath, CancellationToken.None);
            return ProgressPhotoResult<ProgressPhotoItem>.Fail(ProgressPhotoOutcome.StorageUnavailable, Messages.StorageUnavailable);
        }

        var signed = await _storage.CreateSignedUrlAsync(userId, accessToken, row.StoragePath, SignedUrlSeconds, cancellationToken);
        var ok = signed.Status == BodyPhotoStorageStatus.Success && !string.IsNullOrWhiteSpace(signed.SignedUrl);
        return ProgressPhotoResult<ProgressPhotoItem>.Ok(new ProgressPhotoItem
        {
            PhotoId = row.MediaID,
            CreatedAt = DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc),
            Url = ok ? signed.SignedUrl : null,
            UrlExpiresAt = ok ? signed.ExpiresAt : null,
        });
    }

    /// <summary>Deletes one of the user's own progress photos: the private object, then its row.</summary>
    public async Task<ProgressPhotoResult<ProgressPhotoDeleted>> DeleteAsync(
        Guid userId,
        string accessToken,
        Guid photoId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        if (!await IsRegularUserAsync(scope.Db, userId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return ProgressPhotoResult<ProgressPhotoDeleted>.Fail(ProgressPhotoOutcome.UnsupportedRole, Messages.UnsupportedRole);
        }

        var row = await Own(scope.Db, userId).SingleOrDefaultAsync(file => file.MediaID == photoId, cancellationToken);
        if (row is null)
        {
            await scope.CommitAsync(cancellationToken);
            return ProgressPhotoResult<ProgressPhotoDeleted>.Fail(ProgressPhotoOutcome.NotFound, Messages.NotFound);
        }

        var removed = await _storage.DeleteAsync(userId, accessToken, row.StoragePath, cancellationToken);
        if (removed.Status != BodyPhotoStorageStatus.Success)
        {
            await scope.CommitAsync(cancellationToken);
            return ProgressPhotoResult<ProgressPhotoDeleted>.Fail(ProgressPhotoOutcome.StorageUnavailable, Messages.DeleteUnavailable);
        }

        scope.Db.MediaFiles.Remove(row);
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ProgressPhotoResult<ProgressPhotoDeleted>.Ok(new ProgressPhotoDeleted { PhotoId = photoId });
    }

    private static IQueryable<MediaFile> Own(ApplicationDbContext db, Guid userId) =>
        db.MediaFiles.Where(file =>
            file.UserID == userId
            && file.MediaType == MediaType
            && file.BodyAssessmentID == null
            && file.BodyView == null);

    private static Task<bool> IsRegularUserAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().AnyAsync(user => user.UserID == userId && user.Role == DomainRules.Roles.User, cancellationToken);
}
