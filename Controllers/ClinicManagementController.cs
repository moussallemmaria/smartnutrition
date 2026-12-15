using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-071 Clinic Management for clinic administrators. The caller is the signed-in account from the access token;
/// <see cref="ClinicManagementService"/> checks the stored role (ClinicAdmin) and clinic ownership on every call.
/// A clinic the caller does not manage answers 404, the same as one that does not exist. Users, Dietitians and
/// Admins get 403.
/// </summary>
[ApiController]
[Route("api/clinic-admin/clinics")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ClinicManagementController : ControllerBase
{
    public const int RetryAfterSeconds = 5;

    private readonly ClinicManagementService _clinics;
    private readonly ILogger<ClinicManagementController> _logger;

    public ClinicManagementController(ClinicManagementService clinics, ILogger<ClinicManagementController> logger)
    {
        _clinics = clinics;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<ManagedClinicsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(CancellationToken cancellationToken) =>
        RunAsync(userId => _clinics.ListAsync(userId, cancellationToken));

    [HttpGet("{clinicId:guid}")]
    [ProducesResponseType<ClinicDashboardResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(Guid clinicId, CancellationToken cancellationToken) =>
        RunAsync(userId => _clinics.GetAsync(userId, clinicId, cancellationToken));

    [HttpGet("{clinicId:guid}/clients")]
    [ProducesResponseType<ClinicClientsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Clients(Guid clinicId, CancellationToken cancellationToken) =>
        RunAsync(userId => _clinics.ListClientsAsync(userId, clinicId, cancellationToken));

    [HttpPut("{clinicId:guid}")]
    [ProducesResponseType<ClinicInfoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Update(Guid clinicId, [FromBody] UpdateClinicRequest? request, CancellationToken cancellationToken) =>
        RunAsync(userId => _clinics.UpdateAsync(userId, clinicId, request, cancellationToken));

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
                "Clinic management could not use the database: {Reason}",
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
            _ => Unavailable(),
        };
    }

    private ObjectResult Unavailable()
    {
        Response.Headers.RetryAfter = RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: ClinicManagementService.Messages.Unavailable);
    }
}
