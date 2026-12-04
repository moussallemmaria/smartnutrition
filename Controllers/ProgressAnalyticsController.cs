using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Planning;

namespace SmartNutrition.Controllers;

// FR-029 Progress Analytics + FR-049 Progress Tracking. JWT subject owns every call.
[ApiController]
[Route("api/account/progress-analytics")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ProgressAnalyticsController : ControllerBase
{
    private readonly ProgressAnalyticsService _analytics;
    private readonly ILogger<ProgressAnalyticsController> _logger;

    public ProgressAnalyticsController(
        ProgressAnalyticsService analytics,
        ILogger<ProgressAnalyticsController> logger)
    {
        _analytics = analytics;
        _logger = logger;
    }

    [HttpGet("access")]
    [ProducesResponseType<ProgressAccessResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetAccess(CancellationToken cancellationToken) =>
        RunAsync(userId => _analytics.GetAccessAsync(userId, cancellationToken));

    [HttpGet]
    [ProducesResponseType<ProgressAnalyticsResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetAnalytics(
        [FromQuery] int? days,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _analytics.GetAnalyticsAsync(userId, days, cancellationToken));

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
                "Progress analytics could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Progress analytics is temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Progress analytics is for user accounts."),
            MealPlanOutcome.SubscriptionRequired => StatusCode(
                StatusCodes.Status402PaymentRequired,
                new ProblemDetails { Title = result.Message ?? "A Premium subscription is required." }),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
