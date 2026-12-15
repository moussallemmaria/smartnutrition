using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-073 Clinic Availability. The caller is the signed-in account from the access token;
/// <see cref="ClinicAvailabilityService"/> checks the stored ClinicAdmin role, that the caller manages the clinic
/// and that the dietitian is in the clinic now, on every call. The acting administrator recorded in the
/// availability history is the caller, never a value from the request.
/// </summary>
[ApiController]
[Route("api/clinic-admin/clinics/{clinicId:guid}/availability")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ClinicAvailabilityController : ControllerBase
{
    private readonly ClinicAvailabilityService _availability;
    private readonly ILogger<ClinicAvailabilityController> _logger;

    public ClinicAvailabilityController(ClinicAvailabilityService availability, ILogger<ClinicAvailabilityController> logger)
    {
        _availability = availability;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<ClinicAvailabilityResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(Guid clinicId, [FromQuery] Guid? dietitianId, CancellationToken cancellationToken) =>
        RunAsync(userId => _availability.ListAsync(userId, clinicId, dietitianId, cancellationToken));

    [HttpPost]
    [ProducesResponseType<ClinicAvailabilityChangeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Create(Guid clinicId, [FromBody] CreateClinicAvailabilityRequest? request, CancellationToken cancellationToken) =>
        RunAsync(userId => _availability.CreateAsync(userId, clinicId, request, cancellationToken));

    [HttpPut("{availabilityId:guid}")]
    [ProducesResponseType<ClinicAvailabilityChangeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Update(
        Guid clinicId,
        Guid availabilityId,
        [FromBody] UpdateClinicAvailabilityRequest? request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _availability.UpdateAsync(userId, clinicId, availabilityId, request, cancellationToken));

    [HttpPost("{availabilityId:guid}/remove")]
    [ProducesResponseType<ClinicAvailabilityChangeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Remove(
        Guid clinicId,
        Guid availabilityId,
        [FromBody] RemoveClinicAvailabilityRequest? request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _availability.RemoveAsync(userId, clinicId, availabilityId, request, cancellationToken));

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
                "Clinic availability could not use the database: {Reason}",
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
