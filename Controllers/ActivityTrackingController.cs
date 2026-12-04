using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Tracking;
using SmartNutrition.Tracking;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-047. Activity / daily steps sync API. Identity comes from the JWT only.
/// Device pedometer / fitness reads happen on the Expo client; this API persists supported totals.
/// </summary>
[ApiController]
[Route("api/account/activity-tracking")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ActivityTrackingController : ControllerBase
{
    private readonly ActivityTrackingService _activity;
    private readonly ILogger<ActivityTrackingController> _logger;

    public ActivityTrackingController(ActivityTrackingService activity, ILogger<ActivityTrackingController> logger)
    {
        _activity = activity;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<ActivityTrackingSummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> GetSummary(
        [FromQuery] int days = 7,
        CancellationToken cancellationToken = default) =>
        RunAsync(userId => _activity.GetSummaryAsync(userId, days, cancellationToken));

    [HttpPost("sync")]
    [ProducesResponseType<ActivityDayDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Sync(
        [FromBody] ActivityTrackingSyncRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _activity.SyncAsync(userId, request, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(
        Func<Guid, Task<ActivityTrackingResult<T>>> action)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await action(userId);
            return Map(result);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Activity tracking could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Activity tracking is temporarily unavailable.");
        }
    }

    private IActionResult Map<T>(ActivityTrackingResult<T> result)
        where T : class =>
        result.Outcome switch
        {
            ActivityTrackingOutcome.Success => Ok(result.Value),
            ActivityTrackingOutcome.InvalidRequest => BadRequest(new ValidationProblemDetails(
                new Dictionary<string, string[]>
                {
                    ["activity"] = [result.Message ?? "Check your activity sync payload."]
                })
            {
                Title = "Activity sync request is invalid."
            }),
            ActivityTrackingOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Only regular user accounts can sync activity."),
            ActivityTrackingOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Activity tracking is not available for this account."),
            _ => Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Unexpected activity tracking outcome.")
        };
}
