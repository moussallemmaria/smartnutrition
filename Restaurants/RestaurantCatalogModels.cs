namespace SmartNutrition.Restaurants;

/// <summary>
/// File/provider restaurant catalog snapshot. Dish, allergen, nutrition, and price
/// fields are optional and must remain absent when the source does not provide them.
/// </summary>
public sealed class RestaurantCatalogSnapshotDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string Provider { get; set; } = string.Empty;
    public string License { get; set; } = string.Empty;
    public string Attribution { get; set; } = string.Empty;
    public string? AttributionUrl { get; set; }
    public string? SearchArea { get; set; }
    public DateTimeOffset? FetchedAtUtc { get; set; }
    public List<string> Notes { get; set; } = [];
    public List<RestaurantCatalogRestaurantDocument> Restaurants { get; set; } = [];
}

public sealed class RestaurantCatalogRestaurantDocument
{
    public Guid RestaurantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Location { get; set; }
    public string ExternalReference { get; set; } = string.Empty;
    public string? Source { get; set; }
    public string? SourceUrl { get; set; }
    public string? GoogleMapsUrl { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? Cuisine { get; set; }
    public DateTimeOffset? UpdatedAtUtc { get; set; }
    public DateTimeOffset? MenuSyncedAtUtc { get; set; }
    public List<RestaurantCatalogDishDocument> Dishes { get; set; } = [];
}

public sealed class RestaurantCatalogDishDocument
{
    public Guid DishId { get; set; }
    public string? ExternalDishKey { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string? Description { get; set; }
    public decimal? EstimatedCalories { get; set; }
    public decimal? ProteinG { get; set; }
    public decimal? CarbsG { get; set; }
    public decimal? FatG { get; set; }
    public decimal? Price { get; set; }
    public string? Currency { get; set; }
    public string? PriceRaw { get; set; }
    public string? DietaryType { get; set; }
    public string? DietaryTypeExplanation { get; set; }
    public bool? IsAlcoholic { get; set; }
    public List<RestaurantCatalogIngredientDocument> Ingredients { get; set; } = [];
    public List<RestaurantCatalogAllergenDocument> AllergenEstimates { get; set; } = [];
    /// <summary>Legacy simple allergen name list (catalog/DB). Prefer AllergenEstimates for AI data.</summary>
    public List<string> AllergenNames { get; set; } = [];
    public RestaurantCatalogNutritionRangeDocument? CaloriesRange { get; set; }
    public RestaurantCatalogNutritionRangeDocument? ProteinRange { get; set; }
    public RestaurantCatalogNutritionRangeDocument? FatRange { get; set; }
    public RestaurantCatalogNutritionRangeDocument? CarbsRange { get; set; }
    public RestaurantCatalogNutritionRangeDocument? ServingSizeGrams { get; set; }
    public List<string> MenuPhotoUrls { get; set; } = [];
    public string? Language { get; set; }
    public string? Provenance { get; set; }
    public DateTimeOffset? LastUpdatedAtUtc { get; set; }
    public string? Source { get; set; }
}

public sealed class RestaurantCatalogIngredientDocument
{
    public string Name { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string? Explanation { get; set; }
    public List<RestaurantCatalogAllergenDocument> Allergens { get; set; } = [];
}

public sealed class RestaurantCatalogAllergenDocument
{
    public string Name { get; set; } = string.Empty;
    public string? MappedCatalogAllergenName { get; set; }
    public string? Confidence { get; set; }
    public string? Provenance { get; set; }
}

public sealed class RestaurantCatalogNutritionRangeDocument
{
    public string? Raw { get; set; }
    public decimal? Min { get; set; }
    public decimal? Max { get; set; }
    public string? Unit { get; set; }
}

public sealed record RestaurantCatalogEntry
{
    public required Guid RestaurantId { get; init; }
    public required string Name { get; init; }

    // FR-035. OpenStreetMap cuisine tag(s), e.g. "lebanese;mediterranean". Null when unknown.
    public string? Cuisine { get; init; }
    public string? Location { get; init; }
    public string? ExternalReference { get; init; }
    public string? SourceUrl { get; init; }
    public string? GoogleMapsUrl { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public bool HasMenu { get; init; }
    public string MenuStatus { get; init; } = "unknown";
    public required string Origin { get; init; }
}

public sealed class RestaurantCatalogDishEntry
{
    public required Guid DishId { get; init; }
    public required Guid RestaurantId { get; init; }
    public required string Name { get; init; }
    public string? DisplayName { get; init; }
    public string? Description { get; init; }
    public decimal? EstimatedCalories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public RestaurantCatalogNutritionRangeDocument? CaloriesRange { get; init; }
    public RestaurantCatalogNutritionRangeDocument? ProteinRange { get; init; }
    public RestaurantCatalogNutritionRangeDocument? FatRange { get; init; }
    public RestaurantCatalogNutritionRangeDocument? CarbsRange { get; init; }
    public RestaurantCatalogNutritionRangeDocument? ServingSizeRange { get; init; }
    public decimal? Price { get; init; }
    public string? Currency { get; init; }
    /// <summary>Original printed price text from the menu source when available.</summary>
    public string? PriceRaw { get; init; }
    public string? DietaryType { get; init; }
    public IReadOnlyList<RestaurantCatalogIngredientDocument> Ingredients { get; init; } = [];
    public IReadOnlyList<RestaurantCatalogAllergenDocument> AllergenEstimates { get; init; } = [];
    public IReadOnlyList<Guid> AllergenIds { get; init; } = [];
    public IReadOnlyList<string> MenuPhotoUrls { get; init; } = [];
    public string? Language { get; init; }
    public string? Provenance { get; init; }
    public required string Origin { get; init; }
}

public sealed class RestaurantCatalogLoadResult
{
    public required IReadOnlyList<RestaurantCatalogEntry> Restaurants { get; init; }
    public required IReadOnlyList<RestaurantCatalogDishEntry> Dishes { get; init; }
    public IReadOnlyList<string> AttributionNotes { get; init; } = [];
    public IReadOnlyList<string> ProviderNotes { get; init; } = [];
}

public sealed class RestaurantCatalogValidationResult
{
    public required bool IsValid { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
}

public sealed class RestaurantCatalogImportResult
{
    public required bool Succeeded { get; init; }
    public required string Message { get; init; }
    public string? ProjectRef { get; init; }
    public int RestaurantsUpserted { get; init; }
    public int DishesUpserted { get; init; }
    public int DishesSkippedLowerQuality { get; init; }

    /// <summary>FR-077 Part 9D: new dishes not added because their restaurant is retired.</summary>
    public int DishesSkippedRetiredRestaurant { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
}
