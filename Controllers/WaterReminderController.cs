using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Notifications;
using SmartNutrition.Notifications;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-046. Water reminder preference API. Identity comes from the JWT only.
/// OS notification delivery is handled by the Expo client.
/// </summary>
[ApiController]
[Route("api/account/water-reminders")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class WaterReminderController : ControllerBase
{
    private readonly WaterReminderService _reminders;
    private readonly ILogger<WaterReminderController> _logger;

    public WaterReminderController(WaterReminderService reminders, ILogger<WaterReminderController> logger)
    {
        _reminders = reminders;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<WaterReminderPreferenceResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(CancellationToken cancellationToken) =>
        RunAsync(userId => _reminders.GetAsync(userId, cancellationToken));

    [HttpPut]
    [ProducesResponseType<WaterReminderPreferenceResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Save(
        [FromBody] WaterReminderPreferenceRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _reminders.SaveAsync(userId, request, cancellationToken));

    private async Task<IActionResult> RunAsync(
        Func<Guid, Task<WaterReminderResult<WaterReminderPreferenceResponse>>> action)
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
                "Water reminders could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Water reminders are temporarily unavailable.");
        }
    }

    private IActionResult Map(WaterReminderResult<WaterReminderPreferenceResponse> result) =>
        result.Outcome switch
        {
            WaterReminderOutcome.Success => Ok(result.Value),
            WaterReminderOutcome.InvalidRequest => BadRequest(new ValidationProblemDetails(
                new Dictionary<string, string[]>
                {
                    ["preferences"] = [result.Message ?? "Check your reminder schedule."]
                })
            {
                Title = "Invalid water reminder preferences."
            }),
            WaterReminderOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Water reminders are available to regular users only."),
            _ => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Account not found.")
        };
}
