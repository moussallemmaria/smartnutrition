using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-062 Dietitian Availability. Authenticated Dietitian accounts only.
/// Create, update, and soft-remove own availability windows. Never books appointments
/// or trusts a client-supplied dietitian id.
/// </summary>
[ApiController]
[Route("api/account/availability")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DietitianAvailabilityController : ControllerBase
{
    private readonly DietitianAvailabilityService _availability;
    private readonly ILogger<DietitianAvailabilityController> _logger;

    public DietitianAvailabilityController(
        DietitianAvailabilityService availability,
        ILogger<DietitianAvailabilityController> logger)
    {
        _availability = availability;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<DietitianAvailabilityListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] bool includeRemoved = false,
        CancellationToken cancellationToken = default) =>
        RunAsync(userId => _availability.ListAsync(
            userId,
            new DietitianAvailabilityListQuery
            {
                From = from,
                To = to,
                IncludeRemoved = includeRemoved,
            },
            cancellationToken));

    [HttpPost]
    [ProducesResponseType<DietitianAvailabilitySlotResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Create(
        [FromBody] CreateDietitianAvailabilityRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _availability.CreateAsync(userId, request, cancellationToken));

    [HttpPut("{availabilityId:guid}")]
    [ProducesResponseType<DietitianAvailabilitySlotResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Update(
        Guid availabilityId,
        [FromBody] UpdateDietitianAvailabilityRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _availability.UpdateAsync(userId, availabilityId, request, cancellationToken));

    [HttpPost("{availabilityId:guid}/remove")]
    [ProducesResponseType<DietitianAvailabilitySlotResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Remove(Guid availabilityId, CancellationToken cancellationToken) =>
        RunAsync(userId => _availability.RemoveAsync(userId, availabilityId, cancellationToken));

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
                "Dietitian availability could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Availability management is temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotDietitian => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Availability management is for dietitian accounts."),
            MealPlanOutcome.DietitianNotVerified => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Your dietitian account must be verified before you can manage availability."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Availability management is for dietitian accounts."),
            MealPlanOutcome.Conflict => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.Message ?? "That change conflicts with existing availability."),
            MealPlanOutcome.InvalidRequest => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid."),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
