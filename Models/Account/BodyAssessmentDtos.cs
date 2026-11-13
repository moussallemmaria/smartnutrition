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

    // FR-007 / BR-024. Per-assessment photo retention.
    public required bool PhotoRetentionChoice { get; init; }
    public DateTime? PhotoRetentionDecidedAt { get; init; }
    public required bool PhotoRetentionDecisionRequired { get; init; }
    public required string PhotoRetentionStatus { get; init; }
}

public sealed class BodyAssessmentPhotoRetentionRequest
{
    public bool RetainPhotos { get; init; }
}

// FR-008. List/compare payloads never include photographs or Storage URLs.
public sealed class BodyAssessmentComparisonItem
{
    public required Guid BodyAssessmentId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required string EstimateSummary { get; init; }
    public required bool IsSimulated { get; init; }
    public required string PhotoRetentionStatus { get; init; }
    public required bool PhotosRetained { get; init; }
    public required bool HasBodyPhotos { get; init; }
}

public sealed class BodyAssessmentComparisonListResponse
{
    public required IReadOnlyList<BodyAssessmentComparisonItem> Items { get; init; }
    public required int TotalAssessmentCount { get; init; }
    public required int ComparableCount { get; init; }
}

public sealed class BodyAssessmentComparisonResponse
{
    public required BodyAssessmentComparisonItem Earlier { get; init; }
    public required BodyAssessmentComparisonItem Newer { get; init; }
    public required IReadOnlyList<BodyAssessmentComparisonRow> Rows { get; init; }
    public required string LimitationNotice { get; init; }
}

public sealed class BodyAssessmentComparisonRow
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public required string Earlier { get; init; }
    public required string Newer { get; init; }
    public required string Change { get; init; }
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
