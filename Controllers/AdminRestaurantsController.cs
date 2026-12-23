using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 Part 9E System Administrator restaurant catalog. GET lists and searches restaurants (paged, optional status
/// filter); POST creates an active restaurant; PUT {restaurantId} edits an active restaurant's name and location; POST
/// {restaurantId}/retire and {restaurantId}/reactivate change its catalog status. Restaurants and their dishes are never
/// deleted (there is no DELETE endpoint). The caller is identified by the validated access token alone and must be an
/// active System Administrator (403 otherwise); no role, actor, status or timestamp is taken from the request.
/// </summary>
[ApiController]
[Route("api/admin/restaurants")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminRestaurantsController : ControllerBase
{
    private readonly AdminRestaurantCatalogService _restaurants;
    private readonly ILogger<AdminRestaurantsController> _logger;

    public AdminRestaurantsController(AdminRestaurantCatalogService restaurants, ILogger<AdminRestaurantsController> logger)
    {
        _restaurants = restaurants;
        _logger = logger;
    }

    /// <summary><c>search</c>: part of the restaurant name or location, up to 100 characters. <c>status</c>: Active or Retired (all when omitted). <c>pageSize</c>: 1 to 100 (25).</summary>
    [HttpGet]
    [ProducesResponseType<AdminRestaurantListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> List(
        [FromQuery] string? search,
        [FromQuery] string? status,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        return await Run(
            () => _restaurants.ListAsync(userId, search, status, page, pageSize, cancellationToken),
            AdminRestaurantCatalogService.Messages.ListUnavailable,
            "list");
    }

    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<AdminRestaurantSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create([FromBody] AdminRestaurantRequest? request, CancellationToken cancellationToken)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        try
        {
            var result = await _restaurants.CreateAsync(actor, request, cancellationToken);
            return result.Outcome == ClinicManagementOutcome.Ok
                ? StatusCode(StatusCodes.Status201Created, result.Value)
                : PlatformFeeResults.ToAction(this, result);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            return Unavailable(exception, "create");
        }
    }

    [HttpPut("{restaurantId:guid}")]
    [Consumes("application/json")]
    [ProducesResponseType<AdminRestaurantSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Update(Guid restaurantId, [FromBody] AdminRestaurantRequest? request, CancellationToken cancellationToken) =>
        Mutate(actor => _restaurants.UpdateAsync(actor, restaurantId, request, cancellationToken), "update");

    [HttpPost("{restaurantId:guid}/retire")]
    [ProducesResponseType<AdminRestaurantSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Retire(Guid restaurantId, CancellationToken cancellationToken) =>
        Mutate(actor => _restaurants.RetireAsync(actor, restaurantId, cancellationToken), "retire");

    [HttpPost("{restaurantId:guid}/reactivate")]
    [ProducesResponseType<AdminRestaurantSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Reactivate(Guid restaurantId, CancellationToken cancellationToken) =>
        Mutate(actor => _restaurants.ReactivateAsync(actor, restaurantId, cancellationToken), "reactivate");

    private async Task<IActionResult> Mutate(Func<AdminActor, Task<ClinicManagementResult<AdminRestaurantSummary>>> action, string operation)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        return await Run(() => action(actor), AdminRestaurantCatalogService.Messages.Unavailable, operation);
    }

    private async Task<IActionResult> Run<T>(Func<Task<ClinicManagementResult<T>>> action, string unavailable, string operation)
        where T : class
    {
        try
        {
            return PlatformFeeResults.ToAction(this, await action());
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "The admin restaurant catalog could not {Operation}: {Reason}",
                operation,
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, unavailable);
        }
    }

    private IActionResult Unavailable(UserDatabaseUnavailableException exception, string operation)
    {
        _logger.LogWarning(
            "The admin restaurant catalog could not {Operation}: {Reason}",
            operation,
            DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
        return PlatformFeeResults.Unavailable(this, AdminRestaurantCatalogService.Messages.Unavailable);
    }
}
