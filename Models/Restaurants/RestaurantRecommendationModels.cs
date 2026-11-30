namespace SmartNutrition.Models.Restaurants;

// FR-027. Restaurant recommendation payloads for the authenticated caller only.

public sealed class RestaurantAccessResponse
{
    public required string PlanCode { get; init; }
    public required bool IsPremium { get; init; }
    public required string AccessMode { get; init; }
    public required bool IsAdvanced { get; init; }
    public int? UsageLimit { get; init; }
    public required string LimitNote { get; init; }
}

public sealed class RestaurantRecommendRequest
{
    /// <summary>Optional search area matched against restaurant location (contains).</summary>
    public string? LocationQuery { get; init; }

    /// <summary>Optional restaurant name filter (contains, case-insensitive).</summary>
    public string? NameQuery { get; init; }
}

public sealed class RecommendedDishDto
{
    public required Guid DishId { get; init; }
    public required Guid RestaurantId { get; init; }
    public required string RestaurantName { get; init; }
    public string? RestaurantLocation { get; init; }
    public required string DishName { get; init; }
    public string? DisplayName { get; init; }
    public string? Description { get; init; }
    public decimal? EstimatedCalories { get; init; }
    public string? CaloriesRange { get; init; }
    public decimal? ProteinG { get; init; }
    public string? ProteinRange { get; init; }
    public decimal? CarbsG { get; init; }
    public string? CarbsRange { get; init; }
    public decimal? FatG { get; init; }
    public string? FatRange { get; init; }
    public string? ServingSizeRange { get; init; }
    public decimal? Price { get; init; }
    public string? Currency { get; init; }
    /// <summary>Original printed price (e.g. 450,000 LBP / $18) when available.</summary>
    public string? PriceRaw { get; init; }
    public string? DietaryType { get; init; }
    public bool? BudgetCompatible { get; init; }
    public string? Provenance { get; init; }
    public string? Language { get; init; }
    public IReadOnlyList<string> IngredientNames { get; init; } = [];
    public IReadOnlyList<string> IngredientDisplayNames { get; init; } = [];
    public IReadOnlyList<string> AllergenWarnings { get; init; } = [];
    public IReadOnlyList<string> MenuPhotoUrls { get; init; } = [];
    public required IReadOnlyList<string> Reasons { get; init; }
    public required IReadOnlyList<string> MissingDataNotes { get; init; }

    // FR-036. Nutrition analysis against one meal of the user's plan, for Free and Premium.
    public DishAnalysisDto? Analysis { get; set; }
}

// FR-036. "GoodFit" (within 25% of one meal's calories), "Light", "Heavy", or "Unknown".
public sealed class DishAnalysisDto
{
    public required string Fit { get; init; }
    public required string Summary { get; init; }
    public decimal? MealCalorieTarget { get; init; }
    public decimal? MealProteinTargetG { get; init; }
    public string? CaloriesNote { get; init; }
    public string? ProteinNote { get; init; }
    public required bool IsEstimate { get; init; }
    public IReadOnlyList<string> MissingMacros { get; init; } = [];
}

public sealed class RecommendedRestaurantDto
{
    public required Guid RestaurantId { get; init; }
    public required string Name { get; init; }
    public string? Location { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public string? GoogleMapsUrl { get; init; }
    public string? SourceUrl { get; init; }
    public required bool HasMenu { get; init; }
    public required string MenuStatus { get; init; }
    public required int CompatibleDishCount { get; init; }
    public required int CatalogDishCount { get; init; }
    public required IReadOnlyList<string> SampleDishNames { get; init; }
    public required IReadOnlyList<string> Reasons { get; init; }
    public required IReadOnlyList<string> MissingDataNotes { get; init; }
}

public sealed class RestaurantDetailResponse
{
    public required RecommendedRestaurantDto Restaurant { get; init; }
    public required IReadOnlyList<RecommendedDishDto> Dishes { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public required string OsmAttribution { get; init; }
    public required string OsmAttributionUrl { get; init; }
}

// FR-034. Restaurant dishes for one meal of the caller's plan that is set to ordering.
public sealed class SlotRestaurantDishesResponse
{
    public required Guid SlotId { get; init; }
    public required string SlotType { get; init; }
    public required string PreparationMode { get; init; }
    public required string Mode { get; init; }

    // The plan assessment's calorie target split across that day's meals.
    public decimal? MealCalorieTarget { get; init; }
    public required int CatalogDishCount { get; init; }
    public required int ExcludedAllergenDishCount { get; init; }
    public required int ExcludedDislikeDishCount { get; init; }
    public required int ExcludedDietDishCount { get; init; }

    // FR-035 / FR-028. Recorded price above the daily budget in the same currency.
    public int ExcludedBudgetDishCount { get; init; }
    public decimal? MealProteinTargetG { get; init; }
    public IReadOnlyList<string> CuisinePreferences { get; init; } = [];
    public required IReadOnlyList<RecommendedDishDto> Dishes { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public required string OsmAttribution { get; init; }
    public required string OsmAttributionUrl { get; init; }
}

public sealed class RestaurantRecommendResponse
{
    public required RestaurantAccessResponse Access { get; init; }
    public required string Mode { get; init; }
    public string? LocationQuery { get; init; }
    public string? NameQuery { get; init; }
    public required bool HasNutritionTargets { get; init; }
    public decimal? CalorieTarget { get; init; }
    public decimal? DailyBudget { get; init; }
    public string? BudgetCurrency { get; init; }
    public required int CatalogRestaurantCount { get; init; }
    public required int CatalogDishCount { get; init; }
    public required int ExcludedAllergenDishCount { get; init; }
    public required int ExcludedDislikeDishCount { get; init; }

    // FR-036. Dishes whose menu dietary type conflicts with Vegetarian/Vegan/Pescatarian.
    public int ExcludedDietDishCount { get; init; }
    public required IReadOnlyList<RecommendedRestaurantDto> Restaurants { get; init; }
    public required IReadOnlyList<RecommendedDishDto> Dishes { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public required string OsmAttribution { get; init; }
    public required string OsmAttributionUrl { get; init; }
    public string? UpgradePrompt { get; init; }
}
