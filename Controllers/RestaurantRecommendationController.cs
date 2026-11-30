using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Restaurants;
using SmartNutrition.Planning;
using SmartNutrition.Restaurants;

namespace SmartNutrition.Controllers;

// FR-027. JWT subject owns every personalized recommendation request.
[ApiController]
[Route("api/account/restaurant-recommendations")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class RestaurantRecommendationController : ControllerBase
{
    private readonly RestaurantRecommendationService _restaurants;
    private readonly ILogger<RestaurantRecommendationController> _logger;

    public RestaurantRecommendationController(
        RestaurantRecommendationService restaurants,
        ILogger<RestaurantRecommendationController> logger)
    {
        _restaurants = restaurants;
        _logger = logger;
    }

    [HttpGet("access")]
    [ProducesResponseType<RestaurantAccessResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetAccess(CancellationToken cancellationToken) =>
        RunAsync(userId => _restaurants.GetAccessAsync(userId, cancellationToken));

    [HttpPost("recommend")]
    [ProducesResponseType<RestaurantRecommendResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Recommend(
        [FromBody] RestaurantRecommendRequest? request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _restaurants.RecommendAsync(
            userId,
            request ?? new RestaurantRecommendRequest(),
            cancellationToken));

    [HttpGet("restaurants/{restaurantId:guid}")]
    [ProducesResponseType<RestaurantDetailResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetRestaurant(
        Guid restaurantId,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _restaurants.GetRestaurantAsync(userId, restaurantId, cancellationToken));

    // FR-034. Suitable dishes for one meal of the caller's plan that is set to ordering.
    [HttpGet("slots/{slotId:guid}")]
    public Task<IActionResult> GetSlotDishes(Guid slotId, CancellationToken cancellationToken) =>
        RunAsync(userId => _restaurants.RecommendForSlotAsync(userId, slotId, cancellationToken));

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
                "Restaurant recommendations could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Restaurant recommendations are temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Restaurant recommendations are for user accounts."),
            MealPlanOutcome.SubscriptionRequired => StatusCode(
                StatusCodes.Status402PaymentRequired,
                new ProblemDetails { Title = result.Message ?? "A Premium subscription is required." }),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
