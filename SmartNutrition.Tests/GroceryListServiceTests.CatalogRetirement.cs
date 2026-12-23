using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 9D: a confirmed meal whose ingredient was retired still shops it by name, with no new catalog link.</summary>
public partial class GroceryListServiceTests
{
    [Fact]
    public async Task Fr077_retired_ingredients_stay_on_the_list_by_name_without_a_catalog_reference()
    {
        var database = await TestDb.CreateAsync();
        Assert.Equal(MealPlanOutcome.Success, (await database.CreateMealPlanService(Now).GenerateAsync(database.UserId, 3, CancellationToken.None)).Outcome);
        await SelectHomeMealsAsync(database, count: 1);
        Guid retired;
        string name;
        await using (var db = database.CreateContext())
        {
            var mealId = await db.MealSlots.Where(s => s.SelectedMealID != null).Select(s => s.SelectedMealID!.Value).FirstAsync();
            var food = await db.Foods.FirstAsync(f => db.MealIngredients.Any(i => i.MealID == mealId && i.FoodID == f.FoodID));
            (retired, name) = (food.FoodID, food.Name);
            food.CatalogStatus = DomainRules.CatalogStatuses.Retired;
            await db.SaveChangesAsync();
        }

        var result = await database.CreateGroceryService(Now).GenerateAsync(database.UserId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var line = Assert.Single(result.Value!.Items, item => item.Name == name);
        Assert.Null(line.FoodId);
        Assert.True(line.QuantityGrams > 0);
        Assert.DoesNotContain(result.Value.Items, item => item.FoodId == retired);
        Assert.Contains(result.Value.Items, item => item.FoodId is not null);
    }
}
