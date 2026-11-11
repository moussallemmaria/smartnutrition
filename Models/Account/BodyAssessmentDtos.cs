namespace SmartNutrition.Models.Account;

public sealed class BodyAssessmentPhotoPreview
{
    public required string View { get; init; }
    public required string PreviewUrl { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
}

public sealed class BodyAssessmentPendingCleanup
{
    public required Guid CleanupId { get; init; }
    public required Guid BodyAssessmentId { get; init; }
    public required string View { get; init; }
    public required string Bucket { get; init; }
    public required string StoragePath { get; init; }
    public required string Status { get; init; }
    public string? LastFailureCode { get; init; }
    public required int AttemptCount { get; init; }
    public required DateTime CreatedAt { get; init; }
    public DateTime? LastAttemptAt { get; init; }
}

public sealed class BodyAssessmentResponse
{
    public required Guid BodyAssessmentId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public string? EstimateSummary { get; init; }
    public bool IsSimulated { get; init; }
    public required IReadOnlyList<string> UploadedViews { get; init; }
    public required IReadOnlyList<BodyAssessmentPhotoPreview> Photos { get; init; }
    public required IReadOnlyList<BodyAssessmentPendingCleanup> PendingCleanups { get; init; }
}

public sealed class BodyAssessmentAnalyzeResponse
{
    public required Guid BodyAssessmentId { get; init; }
    public required string EstimateSummary { get; init; }
    public required bool IsSimulated { get; init; }
    public required IReadOnlyList<string> UploadedViews { get; init; }
}

public sealed class BodyAssessmentPhotoResponse
{
    public required Guid BodyAssessmentId { get; init; }
    public required string View { get; init; }
    public required string StoragePath { get; init; }
    public string? PreviewUrl { get; init; }
    public DateTimeOffset? PreviewExpiresAt { get; init; }
    public required IReadOnlyList<string> UploadedViews { get; init; }
    public required IReadOnlyList<BodyAssessmentPhotoPreview> Photos { get; init; }
    public bool StorageCleanupPending { get; init; }
    public Guid? CleanupId { get; init; }
    public string? CleanupStatus { get; init; }
    public string? CleanupFailureCode { get; init; }
    public required IReadOnlyList<BodyAssessmentPendingCleanup> PendingCleanups { get; init; }
}
