namespace SmartNutrition.FoodAnalysis;

public sealed record FoodPhotoDetectedItem(
    string Description,
    decimal? QuantityGrams,
    decimal? EstimatedCalories,
    decimal? ProteinG,
    decimal? CarbsG,
    decimal? FatG);

public sealed record FoodPhotoAnalysisProviderRequest(
    Guid UserId,
    string ContentType,
    ReadOnlyMemory<byte> ImageBytes,
    string? Model = null,
    int? TimeoutSeconds = null);

public sealed record FoodPhotoAnalysisProviderResult(
    IReadOnlyList<FoodPhotoDetectedItem> Items,
    bool IsLiveProvider,
    string? ProviderName);

public interface IFoodPhotoAnalysisProvider
{
    bool IsConfigured { get; }

    Task<FoodPhotoAnalysisProviderResult> AnalyzeAsync(
        FoodPhotoAnalysisProviderRequest request,
        CancellationToken cancellationToken);
}

public sealed class FoodPhotoAnalysisUnavailableException : Exception
{
    public FoodPhotoAnalysisUnavailableException(string message)
        : base(message)
    {
    }

    public FoodPhotoAnalysisUnavailableException(string message, Assistant.NutritionAssistantUpstreamError upstream)
        : base(message)
    {
        Upstream = upstream;
    }

    public Assistant.NutritionAssistantUpstreamError? Upstream { get; }
}
