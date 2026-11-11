namespace SmartNutrition.Assessments;

public sealed class UnconfiguredBodyPhotoStorage : IBodyPhotoStorage
{
    public Task<BodyPhotoStorageResult> UploadAsync(
        Guid userId,
        string accessToken,
        string safeFileName,
        string contentType,
        Stream content,
        CancellationToken cancellationToken) =>
        Task.FromResult(new BodyPhotoStorageResult(
            BodyPhotoStorageStatus.Unavailable,
            FailureCode: "storage_unavailable"));

    public Task<BodyPhotoStorageResult> DeleteAsync(
        Guid userId,
        string accessToken,
        string storagePath,
        CancellationToken cancellationToken) =>
        Task.FromResult(new BodyPhotoStorageResult(
            BodyPhotoStorageStatus.Unavailable,
            FailureCode: "storage_unavailable"));

    public Task<BodyPhotoSignedUrlResult> CreateSignedUrlAsync(
        Guid userId,
        string accessToken,
        string storagePath,
        int expiresInSeconds,
        CancellationToken cancellationToken) =>
        Task.FromResult(new BodyPhotoSignedUrlResult(
            BodyPhotoStorageStatus.Unavailable,
            FailureCode: "storage_unavailable"));
}
