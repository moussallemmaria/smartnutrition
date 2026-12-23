using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-061 Dietitian Client Management. Authenticated Dietitian accounts only.
/// Reads assigned clients and permitted nested data. Assignment create requires
/// an existing Booked/Completed appointment; ending preserves historical rows.
/// Never creates appointments, bookings, or payments.
/// </summary>
[ApiController]
[Route("api/account/clients")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DietitianClientController : ControllerBase
{
    private readonly DietitianClientManagementService _clients;
    private readonly ILogger<DietitianClientController> _logger;

    public DietitianClientController(
        DietitianClientManagementService clients,
        ILogger<DietitianClientController> logger)
    {
        _clients = clients;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<DietitianClientListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(
        [FromQuery] string? q,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _clients.ListAsync(
            userId,
            new DietitianClientListQuery { Q = q },
            cancellationToken));

    [HttpGet("assignable")]
    [ProducesResponseType<DietitianAssignableClientListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> ListAssignable(CancellationToken cancellationToken) =>
        RunAsync(userId => _clients.ListAssignableAsync(userId, cancellationToken));

    [HttpGet("{clientId:guid}")]
    [ProducesResponseType<DietitianClientDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(Guid clientId, CancellationToken cancellationToken) =>
        RunAsync(userId => _clients.GetAsync(userId, clientId, cancellationToken));

    [HttpPost("{clientId:guid}/assignment")]
    [ProducesResponseType<DietitianClientAssignmentActionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> CreateAssignment(Guid clientId, CancellationToken cancellationToken) =>
        RunAsync(userId => _clients.CreateAssignmentAsync(userId, clientId, cancellationToken));

    [HttpPost("{clientId:guid}/assignment/end")]
    [ProducesResponseType<DietitianClientAssignmentActionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> EndAssignment(Guid clientId, CancellationToken cancellationToken) =>
        RunAsync(userId => _clients.EndAssignmentAsync(userId, clientId, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(Func<Guid, Task<MealPlanResult<T>>> action)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        MealPlanResult<T> result;
        try
        {
            result = await action(userId);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Dietitian client management could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Client management is temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotDietitian => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Client management is for dietitian accounts."),
            MealPlanOutcome.DietitianNotVerified => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Your dietitian account must be verified before you can manage clients."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Client management is for dietitian accounts."),
            MealPlanOutcome.Conflict => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.Message ?? "That change conflicts with the current assignment."),
            MealPlanOutcome.InvalidRequest => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid."),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
