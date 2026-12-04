using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Tracking;
using SmartNutrition.Tracking;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-048. Manual workout recording API. Identity comes from the JWT only.
/// Separate from FR-047 phone step sync.
/// </summary>
[ApiController]
[Route("api/account/workouts")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class WorkoutTrackingController : ControllerBase
{
    private readonly WorkoutTrackingService _workouts;
    private readonly ILogger<WorkoutTrackingController> _logger;

    public WorkoutTrackingController(WorkoutTrackingService workouts, ILogger<WorkoutTrackingController> logger)
    {
        _workouts = workouts;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<WorkoutHistoryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> GetHistory(
        [FromQuery] int days = 30,
        CancellationToken cancellationToken = default) =>
        RunAsync(userId => _workouts.GetHistoryAsync(userId, days, cancellationToken));

    [HttpPost]
    [ProducesResponseType<WorkoutRecordDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Create(
        [FromBody] WorkoutCreateRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _workouts.CreateAsync(userId, request, cancellationToken));

    [HttpPut("{activityId:guid}")]
    [ProducesResponseType<WorkoutRecordDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Update(
        Guid activityId,
        [FromBody] WorkoutUpdateRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _workouts.UpdateAsync(userId, activityId, request, cancellationToken));

    [HttpDelete("{activityId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Delete(
        Guid activityId,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _workouts.DeleteAsync(userId, activityId, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(
        Func<Guid, Task<WorkoutTrackingResult<T>>> action)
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
                "Workout tracking could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Workout tracking is temporarily unavailable.");
        }
    }

    private IActionResult Map<T>(WorkoutTrackingResult<T> result)
        where T : class =>
        result.Outcome switch
        {
            WorkoutTrackingOutcome.Success => Ok(result.Value),
            WorkoutTrackingOutcome.InvalidRequest => BadRequest(new ValidationProblemDetails(
                new Dictionary<string, string[]>
                {
                    ["workout"] = [result.Message ?? "Check your workout details."]
                })
            {
                Title = "Workout request is invalid."
            }),
            WorkoutTrackingOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Workout was not found."),
            WorkoutTrackingOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Only regular user accounts can manage workouts."),
            _ => Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Unexpected workout tracking outcome.")
        };
}
