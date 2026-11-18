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
    /// <summary>
    /// Optional search area matched against <c>Restaurants.Location</c> (contains, case-insensitive).
    /// Manual area entry — no device GPS required.
    /// </summary>
    public string? LocationQuery { get; init; }
}

public sealed class RecommendedDishDto
{
    public required Guid DishId { get; init; }
    public required Guid RestaurantId { get; init; }
    public required string RestaurantName { get; init; }
    public string? RestaurantLocation { get; init; }
    public required string DishName { get; init; }
    public decimal? EstimatedCalories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public decimal? Price { get; init; }
    public string? Currency { get; init; }
    public bool? BudgetCompatible { get; init; }
    public required IReadOnlyList<string> Reasons { get; init; }
    public required IReadOnlyList<string> MissingDataNotes { get; init; }
}

public sealed class RecommendedRestaurantDto
{
    public required Guid RestaurantId { get; init; }
    public required string Name { get; init; }
    public string? Location { get; init; }
    public required int CompatibleDishCount { get; init; }
    public required IReadOnlyList<string> SampleDishNames { get; init; }
    public required IReadOnlyList<string> Reasons { get; init; }
    public required IReadOnlyList<string> MissingDataNotes { get; init; }
}

public sealed class RestaurantRecommendResponse
{
    public required RestaurantAccessResponse Access { get; init; }
    public required string Mode { get; init; }
    public string? LocationQuery { get; init; }
    public required bool HasNutritionTargets { get; init; }
    public decimal? CalorieTarget { get; init; }
    public decimal? DailyBudget { get; init; }
    public string? BudgetCurrency { get; init; }
    public required int CatalogRestaurantCount { get; init; }
    public required int CatalogDishCount { get; init; }
    public required int ExcludedAllergenDishCount { get; init; }
    public required int ExcludedDislikeDishCount { get; init; }
    public required IReadOnlyList<RecommendedRestaurantDto> Restaurants { get; init; }
    public required IReadOnlyList<RecommendedDishDto> Dishes { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public string? UpgradePrompt { get; init; }
}
