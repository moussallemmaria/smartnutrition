using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;
using Xunit;

namespace SmartNutrition.Tests;

public class FoodPhotoNutritionCorrectionTests
{
    [Fact]
    public void Catalog_match_uses_per_100g_for_new_portion()
    {
        var food = new Food
        {
            FoodID = Guid.NewGuid(),
            Name = "Chicken breast",
            CaloriesPer100g = 165m,
            ProteinPer100g = 31m,
            CarbsPer100g = 0m,
            FatPer100g = 3.6m
        };

        var result = FoodPhotoNutritionCorrection.Resolve(
            previousDescription: "Chicken",
            previousGrams: 100m,
            previousMacros: new FoodPhotoNutritionCorrection.MacroSet(200m, 40m, 0m, 5m),
            previousFoodId: null,
            newDescription: "Chicken breast",
            newGrams: 150m,
            catalogMatch: food);

        Assert.Equal(FoodPhotoNutritionCorrection.SourceCatalog, result.NutritionSource);
        Assert.Equal(food.FoodID, result.FoodId);
        Assert.Equal(247.5m, result.Macros.Calories);
        Assert.Equal(46.5m, result.Macros.ProteinG);
        Assert.Equal(0m, result.Macros.CarbsG);
        Assert.Equal(5.4m, result.Macros.FatG);
    }

    [Fact]
    public void Portion_only_change_scales_ai_macros_proportionally()
    {
        var result = FoodPhotoNutritionCorrection.Resolve(
            previousDescription: "Rice",
            previousGrams: 100m,
            previousMacros: new FoodPhotoNutritionCorrection.MacroSet(130m, 2.7m, 28m, 0.3m),
            previousFoodId: null,
            newDescription: "rice",
            newGrams: 200m,
            catalogMatch: null);

        Assert.Equal(FoodPhotoNutritionCorrection.SourceScaled, result.NutritionSource);
        Assert.Equal(260m, result.Macros.Calories);
        Assert.Equal(5.4m, result.Macros.ProteinG);
        Assert.Equal(56m, result.Macros.CarbsG);
        Assert.Equal(0.6m, result.Macros.FatG);
        Assert.Contains("scaled", result.Note, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Food_identity_change_without_catalog_clears_macros()
    {
        var result = FoodPhotoNutritionCorrection.Resolve(
            previousDescription: "Rice",
            previousGrams: 100m,
            previousMacros: new FoodPhotoNutritionCorrection.MacroSet(130m, 2.7m, 28m, 0.3m),
            previousFoodId: Guid.NewGuid(),
            newDescription: "Mystery stew",
            newGrams: 100m,
            catalogMatch: null);

        Assert.Equal(FoodPhotoNutritionCorrection.SourceUnavailable, result.NutritionSource);
        Assert.Null(result.FoodId);
        Assert.Null(result.Macros.Calories);
        Assert.Null(result.Macros.ProteinG);
        Assert.Null(result.Macros.CarbsG);
        Assert.Null(result.Macros.FatG);
    }

    [Fact]
    public void Missing_prior_grams_does_not_invent_scale_factor()
    {
        var result = FoodPhotoNutritionCorrection.Resolve(
            previousDescription: "Soup",
            previousGrams: null,
            previousMacros: new FoodPhotoNutritionCorrection.MacroSet(90m, 3m, 10m, 2m),
            previousFoodId: null,
            newDescription: "Soup",
            newGrams: 200m,
            catalogMatch: null);

        Assert.Equal(FoodPhotoNutritionCorrection.SourceUnavailable, result.NutritionSource);
        Assert.Null(result.Macros.Calories);
    }
}
