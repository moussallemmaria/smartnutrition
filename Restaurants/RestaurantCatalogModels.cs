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
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? Cuisine { get; set; }
    public DateTimeOffset? UpdatedAtUtc { get; set; }
    public List<RestaurantCatalogDishDocument> Dishes { get; set; } = [];
}

public sealed class RestaurantCatalogDishDocument
{
    public Guid DishId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal? EstimatedCalories { get; set; }
    public decimal? ProteinG { get; set; }
    public decimal? CarbsG { get; set; }
    public decimal? FatG { get; set; }
    public decimal? Price { get; set; }
    public string? Currency { get; set; }
    public DateTimeOffset? LastUpdatedAtUtc { get; set; }
    public List<string> AllergenNames { get; set; } = [];
    public string? Source { get; set; }
}

/// <summary>
/// In-memory catalog rows used by recommendation merging (DB + file/provider).
/// </summary>
public sealed class RestaurantCatalogEntry
{
    public required Guid RestaurantId { get; init; }
    public required string Name { get; init; }
    public string? Location { get; init; }
    public string? ExternalReference { get; init; }
    public required string Origin { get; init; }
}

public sealed class RestaurantCatalogDishEntry
{
    public required Guid DishId { get; init; }
    public required Guid RestaurantId { get; init; }
    public required string Name { get; init; }
    public decimal? EstimatedCalories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public decimal? Price { get; init; }
    public string? Currency { get; init; }
    public IReadOnlyList<Guid> AllergenIds { get; init; } = [];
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
    public IReadOnlyList<string> Errors { get; init; } = [];
}
