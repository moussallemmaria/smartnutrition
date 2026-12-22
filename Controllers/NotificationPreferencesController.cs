using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Notifications;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-079. Meal, drink, new-plan and progress notification preferences for Regular Users. Identity comes from the
/// JWT only; a user reads and changes only their own preferences. The Expo client schedules the local notifications.
/// Water (FR-046) and appointment (FR-066) reminders keep their own endpoints.
/// </summary>
[ApiController]
[Route("api/account/notification-preferences")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class NotificationPreferencesController : ControllerBase
{
    private readonly NotificationCategoryPreferenceService _preferences;
    private readonly ILogger<NotificationPreferencesController> _logger;

    public NotificationPreferencesController(
        NotificationCategoryPreferenceService preferences,
        ILogger<NotificationPreferencesController> logger)
    {
        _preferences = preferences;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<NotificationCategoryPreferenceResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(CancellationToken cancellationToken) =>
        RunAsync(userId => _preferences.GetAsync(userId, cancellationToken));

    [HttpPut]
    [ProducesResponseType<NotificationCategoryPreferenceResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Save(
        [FromBody] NotificationCategoryPreferenceRequest? request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _preferences.SaveAsync(userId, request, cancellationToken));

    private async Task<IActionResult> RunAsync(Func<Guid, Task<NotificationCategoryResult>> action)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await action(userId);
            return result.Outcome switch
            {
                NotificationCategoryOutcome.Success => Ok(result.Value),
                NotificationCategoryOutcome.InvalidRequest => BadRequest(new ValidationProblemDetails(
                    new Dictionary<string, string[]>
                    {
                        ["preferences"] = [result.Message ?? NotificationCategoryPreferenceService.InvalidMessage],
                    })
                {
                    Title = "Invalid notification preferences.",
                }),
                NotificationCategoryOutcome.UnsupportedRole => Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Meal, drink, plan and progress notifications are available to regular users."),
                _ => Problem(statusCode: StatusCodes.Status404NotFound, title: "Account not found."),
            };
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Notification preferences could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Notification preferences are temporarily unavailable.");
        }
    }
}
