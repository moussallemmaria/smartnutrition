namespace SmartNutrition.Models.Planning;

// FR-026 / FR-033. Grocery list payloads for the authenticated caller's own plan.

public sealed class GroceryAccessResponse
{
    public required string PlanCode { get; init; }
    public required bool IsPremium { get; init; }
    public required string AccessMode { get; init; }
    public required bool IsOptimized { get; init; }
    public required string ListType { get; init; }
}

public sealed class GroceryListItemDto
{
    public required Guid ItemId { get; init; }
    public Guid? FoodId { get; init; }
    public required string Name { get; init; }
    public required decimal QuantityGrams { get; init; }
    public required bool IsChecked { get; init; }
    public required int MealCount { get; init; }
    public decimal? EstimatedCost { get; init; }
    public string? Currency { get; init; }

    // FR-033. Planned servings across the selected recipes that need this item.
    public int Servings { get; init; }

    // FR-033. The selected recipes this item is for, from the current confirmed choices.
    public IReadOnlyList<GroceryUsedInDto> UsedIn { get; init; } = Array.Empty<GroceryUsedInDto>();
}

public sealed class GroceryUsedInDto
{
    public required Guid MealId { get; init; }
    public required string MealName { get; init; }
    public required int Servings { get; init; }
}

public sealed class GroceryListResponse
{
    public required Guid GroceryListId { get; init; }
    public required Guid PlanId { get; init; }
    public required string ListType { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required IReadOnlyList<GroceryListItemDto> Items { get; init; }
    public required int SelectedMealCount { get; init; }
    public required int MealsMissingIngredients { get; init; }
    public required int UnselectedHomeSlots { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public decimal? EstimatedTotalCost { get; init; }
    public string? Currency { get; init; }
    public required GroceryAccessResponse Access { get; init; }

    // FR-033. True when the confirmed home-cooking choices now produce a
    // different list. Reading never rewrites the list; Regenerate does.
    public bool IsOutdated { get; init; }
    public int AddedItemCount { get; init; }
    public int RemovedItemCount { get; init; }
    public int ChangedItemCount { get; init; }
}

public sealed class SetGroceryItemCheckedRequest
{
    public bool IsChecked { get; set; }
}
