namespace SmartNutrition.Models.Planning;

// FR-028 Budget-Based Restaurant Meal Recommendations (revised).
// Uses restaurant menu prices only — not FoodPrices / ingredient costing.

public sealed class BudgetAccessResponse
{
    public required string PlanCode { get; init; }
    public required bool IsPremium { get; init; }
    public required string AccessMode { get; init; }
    public required bool IsAdvanced { get; init; }
}

public sealed class BudgetRecommendRequest
{
    /// <summary>OneMeal or MultipleMeals.</summary>
    public string Mode { get; init; } = "OneMeal";
}

public sealed class BudgetDishDto
{
    public required Guid DishId { get; init; }
    public required Guid RestaurantId { get; init; }
    public required string RestaurantName { get; init; }
    public string? RestaurantLocation { get; init; }
    public string? GoogleMapsUrl { get; init; }
    public required string DishName { get; init; }
    public string? DisplayName { get; init; }
    public string? Description { get; init; }
    /// <summary>Provider meal category when reliably available; otherwise null (UI shows a neutral label).</summary>
    public string? MealCategory { get; init; }
    public required decimal Price { get; init; }
    public required string Currency { get; init; }
    public string? PriceRaw { get; init; }
    public decimal? EstimatedCalories { get; init; }
    public string? CaloriesRange { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public string? DietaryType { get; init; }
    public string? Provenance { get; init; }
    public string? Language { get; init; }
    public IReadOnlyList<string> IngredientNames { get; init; } = [];
    public IReadOnlyList<string> IngredientDisplayNames { get; init; } = [];
    public IReadOnlyList<string> AllergenWarnings { get; init; } = [];
    public IReadOnlyList<string> MenuPhotoUrls { get; init; } = [];
    public required IReadOnlyList<string> Reasons { get; init; }
    public required IReadOnlyList<string> MissingDataNotes { get; init; }
}

public sealed class BudgetCombinationSlotDto
{
    public required string MealCategory { get; init; }
    public required BudgetDishDto Dish { get; init; }
}

public sealed class BudgetCombinationDto
{
    public required IReadOnlyList<BudgetCombinationSlotDto> Slots { get; init; }
    public required decimal TotalPrice { get; init; }
    public required decimal RemainingBudget { get; init; }
    public required string Currency { get; init; }
    public required IReadOnlyList<string> Reasons { get; init; }
    public required IReadOnlyList<string> MissingDataNotes { get; init; }
}

public sealed class BudgetRecommendResponse
{
    public required BudgetAccessResponse Access { get; init; }
    public required string Mode { get; init; }
    public decimal? DailyBudget { get; init; }
    public string? BudgetCurrency { get; init; }
    public required bool HasMealPlan { get; init; }
    public required IReadOnlyList<string> MealCategories { get; init; }
    public decimal? CalorieTarget { get; init; }
    public required int CatalogRestaurantCount { get; init; }
    public required int CatalogDishCount { get; init; }
    public required int PricedEligibleDishCount { get; init; }
    public required int ExcludedAllergenDishCount { get; init; }
    public required int ExcludedDislikeDishCount { get; init; }
    public required int ExcludedOverBudgetDishCount { get; init; }
    public required int ExcludedCurrencyMismatchDishCount { get; init; }
    public required int ExcludedMissingPriceDishCount { get; init; }
    public required IReadOnlyList<BudgetDishDto> Dishes { get; init; }
    public required IReadOnlyList<BudgetCombinationDto> Combinations { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public required string OsmAttribution { get; init; }
    public required string OsmAttributionUrl { get; init; }
    public string? UpgradePrompt { get; init; }
}
