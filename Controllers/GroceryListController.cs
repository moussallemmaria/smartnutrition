using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Planning;

namespace SmartNutrition.Controllers;

// FR-026 / FR-033. JWT subject owns every grocery list.
[ApiController]
[Route("api/account/grocery-lists")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]

public sealed class GroceryListController : ControllerBase
{
    private readonly GroceryListService _grocery;
    private readonly ILogger<GroceryListController> _logger;

    public GroceryListController(GroceryListService grocery, ILogger<GroceryListController> logger)
    {
        _grocery = grocery;
        _logger = logger;
    }

    [HttpGet("access")]
    [ProducesResponseType<GroceryAccessResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetAccess(CancellationToken cancellationToken) =>
        RunAsync(userId => _grocery.GetAccessAsync(userId, cancellationToken));

    [HttpGet("current")]
    [ProducesResponseType<GroceryListResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetCurrent(CancellationToken cancellationToken) =>
        RunAsync(userId => _grocery.GetCurrentAsync(userId, cancellationToken));

    [HttpPost("generate")]
    [ProducesResponseType<GroceryListResponse>(StatusCodes.Status201Created)]
    public Task<IActionResult> Generate(CancellationToken cancellationToken) =>
        RunAsync(userId => _grocery.GenerateAsync(userId, cancellationToken), created: true);

    [HttpPut("items/{itemId:guid}/checked")]
    [ProducesResponseType<GroceryListItemDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> SetChecked(
        Guid itemId,
        [FromBody] SetGroceryItemCheckedRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _grocery.SetCheckedAsync(userId, itemId, request.IsChecked, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(
        Func<Guid, Task<MealPlanResult<T>>> action,
        bool created = false)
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
                "Grocery lists could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Grocery lists are temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success when created => StatusCode(StatusCodes.Status201Created, result.Value),
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Grocery lists are for user accounts."),
            MealPlanOutcome.SubscriptionRequired => StatusCode(
                StatusCodes.Status402PaymentRequired,
                new ProblemDetails { Title = result.Message ?? "A Premium subscription is required." }),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
