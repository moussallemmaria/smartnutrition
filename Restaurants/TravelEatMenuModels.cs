using System.Text.Json.Serialization;

namespace SmartNutrition.Restaurants;

public sealed class TravelEatActorInput
{
    public required IReadOnlyList<string> PlaceUrls { get; init; }
    public string Language { get; init; } = "en";
    public int MaxMenuPhotos { get; init; } = 8;
    public string? GeminiModel { get; init; }
}

public sealed class ApifyActorRunInfo
{
    public required string Id { get; init; }
    public required string Status { get; init; }
    public string? DefaultDatasetId { get; init; }
    public string? StatusMessage { get; init; }
}

/// <summary>Raw Travel Eat / Apify dataset item (fields from Actor README/output).</summary>
public sealed class TravelEatRawItem
{
    public string? RecordType { get; set; }
    public bool? IsDemo { get; set; }
    public string? Name { get; set; }
    public string? OriginalName { get; set; }
    public string? Category { get; set; }
    public string? Price { get; set; }
    public string? Composition { get; set; }
    public string? Description { get; set; }
    public List<TravelEatIngredient>? Ingredients { get; set; }
    public string? DietaryType { get; set; }
    public string? DietaryTypeExplanation { get; set; }
    public string? Allergens { get; set; }
    public string? Type { get; set; }
    public bool? IsAlcoholic { get; set; }
    public string? Story { get; set; }
    public TravelEatNutritionInfo? NutritionInfo { get; set; }
    public string? Place { get; set; }
    public string? ResolvedPlaceUrl { get; set; }
    public List<string>? MenuPhotoUrls { get; set; }
    public int? MenuPhotosFound { get; set; }
    public string? MenuSource { get; set; }
    public string? Error { get; set; }
    public string? Message { get; set; }
}

public sealed class TravelEatIngredient
{
    public string? Name { get; set; }

    [JsonPropertyName("display_name")]
    public string? DisplayName { get; set; }

    public string? Explanation { get; set; }
    public List<TravelEatAllergenFlag>? Allergens { get; set; }
}

public sealed class TravelEatAllergenFlag
{
    public string? Name { get; set; }
    public string? Confidence { get; set; }
}

public sealed class TravelEatNutritionInfo
{
    [JsonPropertyName("serving_size_grams")]
    public string? ServingSizeGrams { get; set; }

    public string? Calories { get; set; }
    public string? Protein { get; set; }
    public string? Fat { get; set; }
    public string? Carbs { get; set; }
}

public enum MenuDataProvenance
{
    Unknown = 0,
    AiEstimated = 1,
    RestaurantConfirmed = 2,
    ProviderExtracted = 3,
}

public sealed class NutritionRangeValue
{
    public string? Raw { get; init; }
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
    public string? Unit { get; init; }
}

public sealed class MenuIngredientModel
{
    public required string Name { get; init; }
    public string? DisplayName { get; init; }
    public string? Explanation { get; init; }
    public IReadOnlyList<MenuAllergenEstimate> Allergens { get; init; } = [];
}

public sealed class MenuAllergenEstimate
{
    public required string Name { get; init; }
    public string? MappedCatalogAllergenName { get; init; }
    public string? Confidence { get; init; }
    public MenuDataProvenance Provenance { get; init; } = MenuDataProvenance.AiEstimated;
}

public sealed class NormalizedMenuDish
{
    public required string ExternalDishKey { get; init; }
    public required string Name { get; init; }
    public string? DisplayName { get; init; }
    public string? Description { get; init; }
    public string? Category { get; init; }
    public decimal? Price { get; init; }
    public string? Currency { get; init; }
    public string? PriceRaw { get; init; }
    public string? DietaryType { get; init; }
    public string? DietaryTypeExplanation { get; init; }
    public bool? IsAlcoholic { get; init; }
    public IReadOnlyList<MenuIngredientModel> Ingredients { get; init; } = [];
    public IReadOnlyList<MenuAllergenEstimate> AllergenEstimates { get; init; } = [];
    public NutritionRangeValue? Calories { get; init; }
    public NutritionRangeValue? ProteinG { get; init; }
    public NutritionRangeValue? FatG { get; init; }
    public NutritionRangeValue? CarbsG { get; init; }
    public NutritionRangeValue? ServingSizeGrams { get; init; }
    public IReadOnlyList<string> MenuPhotoUrls { get; init; } = [];
    public string? PlaceUrl { get; init; }
    public string? ResolvedPlaceUrl { get; init; }
    public string? MenuSource { get; init; }
    public string? Language { get; init; }
    public MenuDataProvenance Provenance { get; init; } = MenuDataProvenance.AiEstimated;
}

public sealed class NormalizedMenuImport
{
    public required string Provider { get; init; }
    public string? SourceDatasetId { get; init; }
    public string? SourceRunId { get; init; }
    public string? MatchedRestaurantName { get; init; }
    public string? MatchedExternalReference { get; init; }
    public Guid? MatchedRestaurantId { get; init; }
    public string MatchStatus { get; init; } = "unmatched";
    public string? GoogleMapsUrl { get; init; }
    public string? ResolvedPlaceUrl { get; init; }
    public string? Language { get; init; }
    public DateTimeOffset SyncedAtUtc { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = [];
    public IReadOnlyList<NormalizedMenuDish> Dishes { get; init; } = [];
    public IReadOnlyList<string> ReviewFlags { get; init; } = [];
}
