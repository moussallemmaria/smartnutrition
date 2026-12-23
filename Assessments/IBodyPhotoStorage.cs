namespace SmartNutrition.Assessments;

public enum BodyPhotoStorageStatus
{
    Success,
    Unavailable,
    Rejected
}

public sealed record BodyPhotoStorageResult(
    BodyPhotoStorageStatus Status,
    string? StoragePath = null,
    string? FailureCode = null);

// FR-006. Photo bytes read back for the AI assessment. Never logged.
public sealed record BodyPhotoDownloadResult(
    BodyPhotoStorageStatus Status,
    byte[]? Content = null,
    string? FailureCode = null);

public sealed record BodyPhotoSignedUrlResult(
    BodyPhotoStorageStatus Status,
    string? SignedUrl = null,
    DateTimeOffset? ExpiresAt = null,
    string? FailureCode = null);

public interface IBodyPhotoStorage
{
    Task<BodyPhotoStorageResult> UploadAsync(
        Guid userId,
        string accessToken,
        string safeFileName,
        string contentType,
        Stream content,
        CancellationToken cancellationToken);

    Task<BodyPhotoStorageResult> DeleteAsync(
        Guid userId,
        string accessToken,
        string storagePath,
        CancellationToken cancellationToken);

    // Short-lived read URL using the signed-in user's JWT (RLS). Never uses a service-role key.
    Task<BodyPhotoSignedUrlResult> CreateSignedUrlAsync(
        Guid userId,
        string accessToken,
        string storagePath,
        int expiresInSeconds,
        CancellationToken cancellationToken);

    // FR-006. Reads one of the signed-in user's own objects with their JWT (RLS). Never uses a
    // service-role key. Storage without download support fails closed.
    Task<BodyPhotoDownloadResult> DownloadAsync(
        Guid userId,
        string accessToken,
        string storagePath,
        CancellationToken cancellationToken) =>
        Task.FromResult(new BodyPhotoDownloadResult(BodyPhotoStorageStatus.Unavailable, FailureCode: "download_unsupported"));
}
