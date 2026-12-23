namespace SmartNutrition.Models.Planning;

/// <summary>FR-031 Favorite Meals request and response contracts.</summary>
public sealed class FavoriteMealRequest
{
    public Guid MealId { get; init; }
}

public sealed class FavoriteMealStatusResponse
{
    public required Guid MealId { get; init; }
    public required bool IsFavorite { get; init; }
}

public sealed class FavoriteMealItemResponse
{
    public required Guid MealId { get; init; }
    public required string Name { get; init; }
    public required string MealType { get; init; }
    public decimal? Calories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public string? ServingSize { get; init; }
    public required IReadOnlyList<string> Cuisines { get; init; }
    public required DateTime SavedAt { get; init; }
    /// <summary>False when the catalog meal was removed or retired (FR-077) after being favorited.</summary>
    public required bool IsAvailable { get; init; }
}

public sealed class FavoriteMealListResponse
{
    public required IReadOnlyList<FavoriteMealItemResponse> Items { get; init; }
}
