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
}
