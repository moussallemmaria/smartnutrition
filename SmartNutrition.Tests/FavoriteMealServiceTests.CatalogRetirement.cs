using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 9D: a retired meal can't become a new favorite; favorites saved before it was retired are kept.</summary>
public partial class FavoriteMealServiceTests
{
    private static async Task RetireMealAsync(TestDb database, Guid mealId)
    {
        await using var db = database.CreateContext();
        (await db.Meals.SingleAsync(meal => meal.MealID == mealId)).CatalogStatus = DomainRules.CatalogStatuses.Retired;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Fr077_a_retired_meal_cannot_be_added_as_a_new_favorite()
    {
        var database = await TestDb.CreateAsync();
        var mealId = await database.FirstCatalogMealIdAsync();
        await RetireMealAsync(database, mealId);
        var service = database.CreateService(Now);

        var added = await service.AddAsync(database.UserId, mealId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Conflict, added.Outcome);
        Assert.Equal("This meal is no longer offered, so it can't be added to favorites.", added.Message);
        Assert.False((await service.GetStatusAsync(database.UserId, mealId, CancellationToken.None)).Value!.IsFavorite);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.UserFavoriteMeals.CountAsync());
        Assert.Equal(DomainRules.CatalogStatuses.Retired, (await db.Meals.SingleAsync(meal => meal.MealID == mealId)).CatalogStatus);
    }

    [Fact]
    public async Task Fr077_an_existing_favorite_of_a_retired_meal_is_kept_readable_re_saveable_and_removable()
    {
        var database = await TestDb.CreateAsync();
        var mealId = await database.FirstCatalogMealIdAsync();
        var service = database.CreateService(Now);
        Assert.Equal(MealPlanOutcome.Success, (await service.AddAsync(database.UserId, mealId, CancellationToken.None)).Outcome);
        DateTime savedAt;
        await using (var db = database.CreateContext())
        {
            savedAt = (await db.UserFavoriteMeals.SingleAsync()).SavedAt;
        }

        await RetireMealAsync(database, mealId);

        // Still saved and shown with its details, but no longer available.
        var list = await service.ListAsync(database.UserId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, list.Outcome);
        var shown = Assert.Single(list.Value!.Items, item => item.MealId == mealId);
        Assert.False(shown.IsAvailable);
        Assert.Equal(savedAt, shown.SavedAt);
        await using (var db = database.CreateContext())
        {
            var meal = await db.Meals.SingleAsync(item => item.MealID == mealId);
            Assert.Equal(meal.Name, shown.Name);
            Assert.Equal(meal.Calories, shown.Calories);
        }
        Assert.True((await service.GetStatusAsync(database.UserId, mealId, CancellationToken.None)).Value!.IsFavorite);

        // Saving it again is the existing idempotent success; the saved row is unchanged.
        var again = await service.AddAsync(database.UserId, mealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, again.Outcome);
        await using (var db = database.CreateContext())
        {
            var favorite = await db.UserFavoriteMeals.SingleAsync();
            Assert.Equal(savedAt, favorite.SavedAt);
        }

        var removed = await service.RemoveAsync(database.UserId, mealId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, removed.Outcome);
        Assert.False(removed.Value!.IsFavorite);
        await using var check = database.CreateContext();
        Assert.Equal(0, await check.UserFavoriteMeals.CountAsync());
        Assert.True(await check.Meals.AnyAsync(meal => meal.MealID == mealId)); // the meal itself is never deleted
    }

    [Fact]
    public async Task Fr077_active_meals_are_still_added_as_before()
    {
        var database = await TestDb.CreateAsync();
        var mealId = await database.FirstCatalogMealIdAsync();

        var added = await database.CreateService(Now).AddAsync(database.UserId, mealId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, added.Outcome);
        Assert.True(added.Value!.IsFavorite);
    }

    [Fact]
    public async Task Fr077_an_active_meal_with_a_retired_ingredient_can_still_be_saved_and_is_available()
    {
        var database = await TestDb.CreateAsync();
        var mealId = await database.FirstCatalogMealIdAsync();
        await using (var db = database.CreateContext())
        {
            var foodId = await db.MealIngredients.Where(item => item.MealID == mealId).Select(item => item.FoodID).FirstAsync();
            (await db.Foods.SingleAsync(food => food.FoodID == foodId)).CatalogStatus = DomainRules.CatalogStatuses.Retired;
            await db.SaveChangesAsync();
        }

        var service = database.CreateService(Now);
        Assert.Equal(MealPlanOutcome.Success, (await service.AddAsync(database.UserId, mealId, CancellationToken.None)).Outcome);
        var shown = Assert.Single((await service.ListAsync(database.UserId, CancellationToken.None)).Value!.Items);
        Assert.Equal(mealId, shown.MealId);
        Assert.True(shown.IsAvailable);
    }

    [Fact]
    public async Task Fr077_controller_answers_409_when_favoriting_a_retired_meal()
    {
        var database = await TestDb.CreateAsync();
        var mealId = await database.FirstCatalogMealIdAsync();
        await RetireMealAsync(database, mealId);
        var controller = new FavoriteMealController(database.CreateService(Now), NullLogger<FavoriteMealController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(ClaimTypes.NameIdentifier, database.UserId.ToString())],
                        SupabaseAccessTokenValidator.AuthenticationType)),
                },
            },
            ProblemDetailsFactory = new FavoriteProblemDetailsFactory(),
        };

        var result = Assert.IsType<ObjectResult>(await controller.Add(new FavoriteMealRequest { MealId = mealId }, CancellationToken.None));

        Assert.Equal(StatusCodes.Status409Conflict, result.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(result.Value);
        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        Assert.Equal("This meal is no longer offered, so it can't be added to favorites.", problem.Title);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.UserFavoriteMeals.CountAsync());
    }

    private sealed class FavoriteProblemDetailsFactory : ProblemDetailsFactory
    {
        public override ProblemDetails CreateProblemDetails(HttpContext httpContext, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new() { Status = statusCode, Title = title };

        public override ValidationProblemDetails CreateValidationProblemDetails(HttpContext httpContext, ModelStateDictionary modelStateDictionary, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new(modelStateDictionary) { Status = statusCode, Title = title };
    }
}
