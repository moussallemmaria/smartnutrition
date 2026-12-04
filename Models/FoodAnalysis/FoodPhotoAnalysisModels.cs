namespace SmartNutrition.Models.FoodAnalysis;

public sealed class FoodPhotoAccessResponse
{
    public required string PlanCode { get; init; }
    public required bool IsPremium { get; init; }
    public required bool CanAnalyze { get; init; }
    public required bool IsUnlimited { get; init; }
    public int? UsageLimit { get; init; }
    public required int UsedCount { get; init; }
    public int? Remaining { get; init; }
    public required bool ProviderConfigured { get; init; }
    public string? Message { get; init; }
}

public sealed class FoodPhotoAnalysisItemResponse
{
    public required Guid ItemId { get; init; }
    public required string Description { get; init; }
    public decimal? QuantityGrams { get; init; }
    public decimal? EstimatedCalories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public required bool IsUserCorrected { get; init; }
    public required int SortOrder { get; init; }
    // FR-041. Set after confirmation links the analysis item to a FoodLogItem.
    public Guid? FoodLogItemId { get; init; }
    // FR-042. CatalogPer100g | ProportionalAiPortion | Unavailable | AiEstimate
    public string? NutritionSource { get; init; }
    public string? NutritionNote { get; init; }
}

// FR-042. Correct one or more pending analysis items before confirmation.
public sealed class FoodPhotoCorrectionRequest
{
    public List<FoodPhotoItemCorrectionRequest>? Items { get; set; }
}

public sealed class FoodPhotoItemCorrectionRequest
{
    public Guid ItemId { get; set; }
    public string? Description { get; set; }
    public decimal? QuantityGrams { get; set; }
}

public sealed class FoodPhotoAnalysisResponse
{
    public required Guid AnalysisId { get; init; }
    public required Guid MediaId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required string Status { get; init; }
    public DateTime? ConfirmedAt { get; init; }
    public Guid? FoodLogId { get; init; }
    public string? PreviewUrl { get; init; }
    public DateTimeOffset? PreviewExpiresAt { get; init; }
    public required IReadOnlyList<FoodPhotoAnalysisItemResponse> Items { get; init; }
    public required FoodPhotoAccessResponse Access { get; init; }
    public bool ProviderIsLive { get; init; }
}

public sealed class FoodPhotoAnalysisSummary
{
    public required Guid AnalysisId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required string Status { get; init; }
    public required int ItemCount { get; init; }
    public string? Preview { get; init; }
}
