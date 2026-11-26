namespace SmartNutrition.Models.Planning;

/// <summary>FR-032 Home Cooking recipe contracts. Ingredient rows stay reusable by FR-033 grocery.</summary>
public sealed class HomeCookingRecipeResponse
{
    public required Guid MealId { get; init; }
    public required Guid RecipeId { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public required string MealType { get; init; }
    public required string ServingSize { get; init; }
    public required int Servings { get; init; }
    public int? PreparationTimeMinutes { get; init; }
    public int? CookingTimeMinutes { get; init; }
    public required string NutritionBasis { get; init; }
    public required HomeCookingNutrition Nutrition { get; init; }
    public required IReadOnlyList<HomeCookingIngredient> Ingredients { get; init; }
    public required IReadOnlyList<HomeCookingStep> Steps { get; init; }
    public required IReadOnlyList<string> Cuisines { get; init; }
    public required bool IsEligible { get; init; }
    public required string Completeness { get; init; }
    public string? NutritionSourceNote { get; init; }
}

public sealed class HomeCookingNutrition
{
    public decimal? Calories { get; init; }
    public decimal? ProteinG { get; init; }
    public decimal? CarbsG { get; init; }
    public decimal? FatG { get; init; }
    public bool IsEstimate { get; init; }
}

public sealed class HomeCookingIngredient
{
    public required Guid FoodId { get; init; }
    public required string Name { get; init; }
    public required decimal Quantity { get; init; }
    public required string Unit { get; init; }
    public string? PreparationNote { get; init; }
    public bool IsOptional { get; init; }
}

public sealed class HomeCookingStep
{
    public required int StepNumber { get; init; }
    public required string Instruction { get; init; }
}

public sealed class HomeCookingEligibilityResponse
{
    public required Guid MealId { get; init; }
    public required bool HasRecipe { get; init; }
    public string? Reason { get; init; }
}
