namespace SmartNutrition.Assessments;

// FR-006. Swap this implementation later without changing the HTTP API or Expo client.
public sealed record BodyAssessmentAiRequest(
    Guid AssessmentId,
    Guid UserId,
    IReadOnlyList<string> UploadedViews);

public sealed record BodyAssessmentAiResult(
    string Summary,
    bool IsSimulated);

public interface IBodyAssessmentAiProvider
{
    // View names only. Implementations must not require or inspect photo bytes.
    Task<BodyAssessmentAiResult> AnalyzeAsync(
        BodyAssessmentAiRequest request,
        CancellationToken cancellationToken);
}
