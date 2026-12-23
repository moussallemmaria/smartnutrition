namespace SmartNutrition.Assessments;

// FR-006. One uploaded body photograph, read from the signed-in user's private Storage folder.
// The bytes stay in memory for the request only and are never logged or persisted elsewhere.
public sealed record BodyAssessmentPhoto(string View, string ContentType, ReadOnlyMemory<byte> Bytes);

// Photos is empty for the simulated provider, which never needs image bytes.
public sealed record BodyAssessmentAiRequest(
    Guid AssessmentId,
    Guid UserId,
    IReadOnlyList<string> UploadedViews,
    IReadOnlyList<BodyAssessmentPhoto>? Photos = null);

// Structured, validated estimate from a real vision provider. Every value is optional:
// a value the model could not support stays null and is never filled in by the server.
public sealed record BodyAssessmentEstimate
{
    public double? BodyFatPercentLow { get; init; }
    public double? BodyFatPercentHigh { get; init; }
    public string? BodyCompositionNotes { get; init; }
    public IReadOnlyList<string> VisibleCharacteristics { get; init; } = [];
    public string Confidence { get; init; } = "low";
    public IReadOnlyList<string> Limitations { get; init; } = [];
    public IReadOnlyList<BodyAssessmentViewQuality> ImageQuality { get; init; } = [];
}

public sealed record BodyAssessmentViewQuality(string View, bool Usable, string? Issue);

public sealed record BodyAssessmentAiResult(
    string Summary,
    bool IsSimulated)
{
    public BodyAssessmentEstimate? Estimate { get; init; }
    public string? ProviderName { get; init; }
}

public interface IBodyAssessmentAiProvider
{
    // True when AnalyzeAsync sends photographs to an external AI service. The service then
    // requires the user's explicit consent for that request and passes the photo bytes.
    bool SendsPhotosToExternalProvider => false;

    Task<BodyAssessmentAiResult> AnalyzeAsync(
        BodyAssessmentAiRequest request,
        CancellationToken cancellationToken);
}

// The provider could not be reached, timed out, or answered with something unusable.
// Message is safe to show to the user; it never contains image data or provider secrets.
public sealed class BodyAssessmentAnalysisUnavailableException(string message) : Exception(message);

// The model declined, or the photographs are not suitable. Nothing is saved.
public sealed class BodyAssessmentAnalysisNotUsableException(string message) : Exception(message);
