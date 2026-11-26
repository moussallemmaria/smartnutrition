using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Planning;

namespace SmartNutrition.Controllers;

// FR-032 Home Cooking. JWT subject owns every call.
[ApiController]
[Route("api/account/recipes")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class HomeCookingController : ControllerBase
{
    private readonly HomeCookingService _recipes;
    private readonly ILogger<HomeCookingController> _logger;

    public HomeCookingController(HomeCookingService recipes, ILogger<HomeCookingController> logger)
    {
        _recipes = recipes;
        _logger = logger;
    }

    [HttpGet("{mealId:guid}/eligibility")]
    [ProducesResponseType<HomeCookingEligibilityResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetEligibility(Guid mealId, CancellationToken cancellationToken) =>
        RunAsync(userId => _recipes.GetEligibilityAsync(userId, mealId, cancellationToken));

    [HttpGet("{mealId:guid}")]
    [ProducesResponseType<HomeCookingRecipeResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetRecipe(Guid mealId, CancellationToken cancellationToken) =>
        RunAsync(userId => _recipes.GetRecipeAsync(userId, mealId, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(Func<Guid, Task<MealPlanResult<T>>> action)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        MealPlanResult<T> result;
        try
        {
            result = await action(userId);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Home cooking could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Recipes are temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Recipe not found."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Home cooking recipes are for user accounts."),
            MealPlanOutcome.Blocked => Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: result.Message ?? "This recipe is not available for your profile."),
            MealPlanOutcome.InvalidRequest => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid."),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
