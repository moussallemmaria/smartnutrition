using SmartNutrition.Data;

namespace SmartNutrition.FoodAnalysis;

/// <summary>
/// FR-042. Central nutrition resolution after a user corrects food identity and/or portion.
/// AI provider macros are for the AI's estimated portion (not per-100 g). Documented strategies:
/// <list type="bullet">
/// <item><description>CatalogPer100g — exact case-insensitive Foods.Name match; macros = per-100g × grams/100.</description></item>
/// <item><description>ProportionalAiPortion — same food description; scale prior macros by newGrams/oldGrams.</description></item>
/// <item><description>Unavailable — identity changed without catalog match, or no safe scale basis; macros cleared.</description></item>
/// </list>
/// </summary>
public static class FoodPhotoNutritionCorrection
{
    public const string SourceCatalog = "CatalogPer100g";
    public const string SourceScaled = "ProportionalAiPortion";
    public const string SourceUnavailable = "Unavailable";
    public const string SourceAiEstimate = "AiEstimate";

    public readonly record struct MacroSet(
        decimal? Calories,
        decimal? ProteinG,
        decimal? CarbsG,
        decimal? FatG);

    public sealed record Resolution(
        Guid? FoodId,
        MacroSet Macros,
        string NutritionSource,
        string? Note);

    public static string NormalizeDescription(string? description) =>
        (description ?? string.Empty).Trim();

    public static bool DescriptionsEqual(string? left, string? right) =>
        string.Equals(NormalizeDescription(left), NormalizeDescription(right), StringComparison.OrdinalIgnoreCase);

    public static Resolution Resolve(
        string previousDescription,
        decimal? previousGrams,
        MacroSet previousMacros,
        Guid? previousFoodId,
        string newDescription,
        decimal newGrams,
        Food? catalogMatch)
    {
        if (newGrams <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(newGrams), "Quantity must be positive.");
        }

        var grams = decimal.Round(newGrams, 2, MidpointRounding.AwayFromZero);

        if (catalogMatch is not null)
        {
            return new Resolution(
                catalogMatch.FoodID,
                FromPer100g(catalogMatch, grams),
                SourceCatalog,
                "Nutrition uses the food catalog values for this portion.");
        }

        if (DescriptionsEqual(previousDescription, newDescription)
            && previousGrams is decimal oldGrams
            && oldGrams > 0m
            && HasAnyMacro(previousMacros))
        {
            var factor = grams / oldGrams;
            return new Resolution(
                previousFoodId,
                Scale(previousMacros, factor),
                SourceScaled,
                "Nutrition was scaled from the previous estimate for this food to match the new portion. It is an estimate, not a lab measurement.");
        }

        if (DescriptionsEqual(previousDescription, newDescription)
            && previousGrams is null or <= 0m
            && HasAnyMacro(previousMacros)
            && grams > 0m)
        {
            // Had macros without a trustworthy prior gram basis — do not invent a scale factor.
            return new Resolution(
                previousFoodId,
                default,
                SourceUnavailable,
                "Portion was set without a previous gram amount to scale from. Re-enter a known food name that exists in the catalog, or re-analyze the photo.");
        }

        return new Resolution(
            FoodId: null,
            Macros: default,
            NutritionSource: SourceUnavailable,
            Note: "This food name is not in the catalog, so nutrition was cleared. Choose a catalog food name or keep the AI name and change only the portion.");
    }

    public static MacroSet FromPer100g(Food food, decimal quantityGrams)
    {
        static decimal? Scale(decimal? per100, decimal grams) =>
            per100 is null
                ? null
                : decimal.Round(per100.Value * grams / 100m, 2, MidpointRounding.AwayFromZero);

        return new MacroSet(
            Scale(food.CaloriesPer100g, quantityGrams),
            Scale(food.ProteinPer100g, quantityGrams),
            Scale(food.CarbsPer100g, quantityGrams),
            Scale(food.FatPer100g, quantityGrams));
    }

    public static MacroSet Scale(MacroSet macros, decimal factor)
    {
        static decimal? Mul(decimal? value, decimal f) =>
            value is null
                ? null
                : decimal.Round(value.Value * f, 2, MidpointRounding.AwayFromZero);

        return new MacroSet(
            Mul(macros.Calories, factor),
            Mul(macros.ProteinG, factor),
            Mul(macros.CarbsG, factor),
            Mul(macros.FatG, factor));
    }

    public static bool HasAnyMacro(MacroSet macros) =>
        macros.Calories is not null
        || macros.ProteinG is not null
        || macros.CarbsG is not null
        || macros.FatG is not null;
}
