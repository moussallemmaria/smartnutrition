using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-074 Clinic Statistics and Financial Information (read-only). The caller is the signed-in account from the
/// access token; <see cref="ClinicStatisticsService"/> checks the stored ClinicAdmin role and that the caller
/// manages the clinic on every call (other roles 403, other clinics 404). One clinic per request. There is no
/// write endpoint.
/// </summary>
[ApiController]
[Route("api/clinic-admin/clinics/{clinicId:guid}/statistics")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ClinicStatisticsController : ControllerBase
{
    private readonly ClinicStatisticsService _statistics;
    private readonly ILogger<ClinicStatisticsController> _logger;

    public ClinicStatisticsController(ClinicStatisticsService statistics, ILogger<ClinicStatisticsController> logger)
    {
        _statistics = statistics;
        _logger = logger;
    }

    /// <summary>
    /// <c>period</c>: "month" (default; <c>month</c> = yyyy-MM, default the current month), "range" (<c>from</c> and
    /// <c>to</c> = yyyy-MM-dd, inclusive) or "all". Calendar boundaries are in Asia/Beirut.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<ClinicStatisticsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(
        Guid clinicId,
        [FromQuery] string? period,
        [FromQuery] string? month,
        [FromQuery] string? from,
        [FromQuery] string? to,
        CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        ClinicManagementResult<ClinicStatisticsResponse> result;
        try
        {
            result = await _statistics.GetAsync(userId, clinicId, period, month, from, to, cancellationToken);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Clinic statistics could not use the database: {Reason}",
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
        Response.Headers.RetryAfter = ClinicManagementController.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: ClinicManagementService.Messages.Unavailable);
    }
}
