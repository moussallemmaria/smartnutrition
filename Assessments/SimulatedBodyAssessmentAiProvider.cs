namespace SmartNutrition.Assessments;

// Demonstration only. Does not inspect photographs or estimate body composition.
// FR-006 fallback when no real vision provider is enabled (BodyAssessmentAnalysis:Enabled).
public sealed class SimulatedBodyAssessmentAiProvider : IBodyAssessmentAiProvider
{
    public bool SendsPhotosToExternalProvider => false;

    public Task<BodyAssessmentAiResult> AnalyzeAsync(
        BodyAssessmentAiRequest request,
        CancellationToken cancellationToken)
    {
        var views = request.UploadedViews.Count == 0
            ? "none"
            : string.Join(", ", request.UploadedViews);

        var summary =
            "SIMULATED DEMONSTRATION — not a genuine AI body assessment. "
            + "This result does not analyze photographs, estimate body composition, "
            + "predict weight, diagnose conditions, or judge appearance. "
            + "Views recorded for this session: "
            + views
            + ". "
            + "For personalized nutrition guidance, use your profile and questionnaire answers "
            + "(FR-005), not photo evaluation.";

        return Task.FromResult(new BodyAssessmentAiResult(summary, IsSimulated: true) { ProviderName = "Simulated" });
    }
}
