using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Planning;

namespace SmartNutrition.Controllers;

// FR-031 Favorite Meals. JWT subject owns every call; Free and Premium share the same API.
[ApiController]
[Route("api/account/favorites")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class FavoriteMealController : ControllerBase
{
    private readonly FavoriteMealService _favorites;
    private readonly ILogger<FavoriteMealController> _logger;

    public FavoriteMealController(
        FavoriteMealService favorites,
        ILogger<FavoriteMealController> logger)
    {
        _favorites = favorites;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<FavoriteMealListResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken) =>
        RunAsync(userId => _favorites.ListAsync(userId, cancellationToken));

    [HttpGet("{mealId:guid}/status")]
    [ProducesResponseType<FavoriteMealStatusResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetStatus(Guid mealId, CancellationToken cancellationToken) =>
        RunAsync(userId => _favorites.GetStatusAsync(userId, mealId, cancellationToken));

    [HttpPost]
    [ProducesResponseType<FavoriteMealStatusResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Add(
        [FromBody] FavoriteMealRequest? request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _favorites.AddAsync(userId, request?.MealId ?? Guid.Empty, cancellationToken));

    [HttpDelete("{mealId:guid}")]
    [ProducesResponseType<FavoriteMealStatusResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Remove(Guid mealId, CancellationToken cancellationToken) =>
        RunAsync(userId => _favorites.RemoveAsync(userId, mealId, cancellationToken));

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
                "Favorites could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Favorites are temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Favorites are for user accounts."),
            MealPlanOutcome.InvalidRequest => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid."),
            // FR-077 Part 9D: a retired meal can't become a new favorite.
            MealPlanOutcome.Conflict => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.Message ?? "This meal is no longer offered."),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
