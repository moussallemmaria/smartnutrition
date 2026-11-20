using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Planning;

namespace SmartNutrition.Controllers;

// FR-028 (revised). Budget-based restaurant meal recommendations. JWT subject owns every call.
[ApiController]
[Route("api/account/budget-optimization")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class BudgetOptimizationController : ControllerBase
{
    private readonly BudgetOptimizationService _budget;
    private readonly ILogger<BudgetOptimizationController> _logger;

    public BudgetOptimizationController(
        BudgetOptimizationService budget,
        ILogger<BudgetOptimizationController> logger)
    {
        _budget = budget;
        _logger = logger;
    }

    [HttpGet("access")]
    [ProducesResponseType<BudgetAccessResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetAccess(CancellationToken cancellationToken) =>
        RunAsync(userId => _budget.GetAccessAsync(userId, cancellationToken));

    [HttpPost("recommend")]
    [ProducesResponseType<BudgetRecommendResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Recommend(
        [FromBody] BudgetRecommendRequest? request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _budget.RecommendAsync(
            userId,
            request ?? new BudgetRecommendRequest(),
            cancellationToken));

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
                "Budget optimization could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Budget optimization is temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Budget optimization is for user accounts."),
            MealPlanOutcome.SubscriptionRequired => StatusCode(
                StatusCodes.Status402PaymentRequired,
                new ProblemDetails { Title = result.Message ?? "A Premium subscription is required." }),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
