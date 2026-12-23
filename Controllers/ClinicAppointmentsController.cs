using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-073 Clinic Appointments (read-only). The caller is the signed-in account from the access token;
/// <see cref="ClinicAppointmentService"/> checks the stored ClinicAdmin role and that the caller manages the clinic
/// on every call. Lists only appointments recorded for the clinic at booking. There is no write endpoint.
/// </summary>
[ApiController]
[Route("api/clinic-admin/clinics/{clinicId:guid}/appointments")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ClinicAppointmentsController : ControllerBase
{
    private readonly ClinicAppointmentService _appointments;
    private readonly ILogger<ClinicAppointmentsController> _logger;

    public ClinicAppointmentsController(ClinicAppointmentService appointments, ILogger<ClinicAppointmentsController> logger)
    {
        _appointments = appointments;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<ClinicAppointmentsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(
        Guid clinicId,
        [FromQuery] string? scope,
        [FromQuery] Guid? dietitianId,
        [FromQuery] string? cursor,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _appointments.ListAsync(userId, clinicId, scope, dietitianId, cursor, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(Func<Guid, Task<ClinicManagementResult<T>>> action)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        ClinicManagementResult<T> result;
        try
        {
            result = await action(userId);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Clinic appointments could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Unavailable();
        }

        return result.Outcome switch
        {
            ClinicManagementOutcome.Ok => Ok(result.Value),
            ClinicManagementOutcome.Invalid => ValidationProblem(new ValidationProblemDetails(
                result.Errors?.ToDictionary(pair => pair.Key, pair => pair.Value) ?? new Dictionary<string, string[]>())
            {
                Title = result.Message,
                Status = StatusCodes.Status400BadRequest,
            }),
            ClinicManagementOutcome.Forbidden => Problem(statusCode: StatusCodes.Status403Forbidden, title: result.Message),
            ClinicManagementOutcome.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: result.Message),
            ClinicManagementOutcome.Conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: result.Message),
            _ => Unavailable(),
        };
    }

    private ObjectResult Unavailable()
    {
        Response.Headers.RetryAfter = ClinicManagementController.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: ClinicManagementService.Messages.Unavailable);
    }
}
