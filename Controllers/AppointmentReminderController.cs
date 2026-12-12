using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Notifications;
using SmartNutrition.Notifications;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-066. Appointment reminder preferences for Regular Users and Dietitians.
/// Identity comes from the JWT only; a user can read and change only their own preferences.
/// The Expo client schedules the local OS notifications.
/// </summary>
[ApiController]
[Route("api/account/appointment-reminders")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AppointmentReminderController : ControllerBase
{
    private readonly AppointmentReminderService _reminders;
    private readonly ILogger<AppointmentReminderController> _logger;

    public AppointmentReminderController(
        AppointmentReminderService reminders,
        ILogger<AppointmentReminderController> logger)
    {
        _reminders = reminders;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<AppointmentReminderPreferenceResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(CancellationToken cancellationToken) =>
        RunAsync(userId => _reminders.GetAsync(userId, cancellationToken));

    [HttpPut]
    [ProducesResponseType<AppointmentReminderPreferenceResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Save(
        [FromBody] AppointmentReminderPreferenceRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _reminders.SaveAsync(userId, request, cancellationToken));

    private async Task<IActionResult> RunAsync(
        Func<Guid, Task<AppointmentReminderResult<AppointmentReminderPreferenceResponse>>> action)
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
                AppointmentReminderOutcome.Success => Ok(result.Value),
                AppointmentReminderOutcome.InvalidRequest => BadRequest(new ValidationProblemDetails(
                    new Dictionary<string, string[]>
                    {
                        ["preferences"] = [result.Message ?? "Check your appointment reminder settings."]
                    })
                {
                    Title = "Invalid appointment reminder preferences."
                }),
                AppointmentReminderOutcome.UnsupportedRole => Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Appointment reminders are available to regular users and dietitians."),
                _ => Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: "Account not found.")
            };
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Appointment reminders could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Appointment reminders are temporarily unavailable.");
        }
    }
}
