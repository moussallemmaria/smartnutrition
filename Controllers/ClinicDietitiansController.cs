using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-072 Dietitian Management Within Clinic. The caller is the signed-in account from the access token;
/// <see cref="ClinicDietitianService"/> checks the stored ClinicAdmin role and that the caller manages the clinic on
/// every call. A clinic the caller does not manage, or a dietitian that cannot be added or is not in the clinic,
/// answers 404 without saying why. Users, Dietitians and Admins get 403.
/// </summary>
[ApiController]
[Route("api/clinic-admin/clinics/{clinicId:guid}/dietitians")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ClinicDietitiansController : ControllerBase
{
    private readonly ClinicDietitianService _dietitians;
    private readonly ILogger<ClinicDietitiansController> _logger;

    public ClinicDietitiansController(ClinicDietitianService dietitians, ILogger<ClinicDietitiansController> logger)
    {
        _dietitians = dietitians;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<ClinicDietitianRosterResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(Guid clinicId, CancellationToken cancellationToken) =>
        RunAsync(userId => _dietitians.ListAsync(userId, clinicId, cancellationToken));

    [HttpGet("candidates")]
    [ProducesResponseType<ClinicDietitianCandidatesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Candidates(Guid clinicId, [FromQuery] string? query, CancellationToken cancellationToken) =>
        RunAsync(userId => _dietitians.CandidatesAsync(userId, clinicId, query, cancellationToken));

    [HttpPost]
    [ProducesResponseType<ClinicDietitianChangeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Add(Guid clinicId, [FromBody] AddClinicDietitianRequest? request, CancellationToken cancellationToken) =>
        RunAsync(userId => _dietitians.AddAsync(userId, clinicId, request, cancellationToken));

    [HttpDelete("{dietitianId:guid}")]
    [ProducesResponseType<ClinicDietitianChangeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Remove(Guid clinicId, Guid dietitianId, CancellationToken cancellationToken) =>
        RunAsync(userId => _dietitians.RemoveAsync(userId, clinicId, dietitianId, cancellationToken));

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
                "Clinic dietitian management could not use the database: {Reason}",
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
