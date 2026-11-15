namespace SmartNutrition.FoodAnalysis;

/// <summary>
/// Default when no vision-capable provider credentials are configured.
/// Never invents food detections.
/// </summary>
public sealed class UnconfiguredFoodPhotoAnalysisProvider : IFoodPhotoAnalysisProvider
{
    public bool IsConfigured => false;

    public Task<FoodPhotoAnalysisProviderResult> AnalyzeAsync(
        FoodPhotoAnalysisProviderRequest request,
        CancellationToken cancellationToken) =>
        throw new FoodPhotoAnalysisUnavailableException(
            "The food photo analysis provider is not configured.");
}
