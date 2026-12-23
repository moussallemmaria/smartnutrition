using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 Part 9E System Administrator restaurant dishes. GET lists and searches dishes (paged; optional restaurant and
/// status filters); POST creates an active dish under an active restaurant; PUT {dishId} edits an active dish of an
/// active restaurant (never its restaurant); POST {dishId}/retire and {dishId}/reactivate change its catalog status
/// (reactivation only while its restaurant is active). Dishes are never deleted (there is no DELETE endpoint). The
/// caller is identified by the validated access token alone and must be an active System Administrator (403
/// otherwise); no role, actor, status or timestamp is taken from the request.
/// </summary>
[ApiController]
[Route("api/admin/dishes")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminDishesController : ControllerBase
{
    private readonly AdminDishCatalogService _dishes;
    private readonly ILogger<AdminDishesController> _logger;

    public AdminDishesController(AdminDishCatalogService dishes, ILogger<AdminDishesController> logger)
    {
        _dishes = dishes;
        _logger = logger;
    }

    /// <summary><c>search</c>: part of the dish name, up to 100 characters. <c>restaurantId</c>: only that restaurant's dishes. <c>status</c>: Active or Retired (all when omitted). <c>pageSize</c>: 1 to 100 (25).</summary>
    [HttpGet]
    [ProducesResponseType<AdminDishListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> List(
        [FromQuery] string? search,
        [FromQuery] Guid? restaurantId,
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
            () => _dishes.ListAsync(userId, search, restaurantId, status, page, pageSize, cancellationToken),
            AdminDishCatalogService.Messages.ListUnavailable,
            "list");
    }

    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<AdminDishSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create([FromBody] AdminDishCreateRequest? request, CancellationToken cancellationToken)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        try
        {
            var result = await _dishes.CreateAsync(actor, request, cancellationToken);
            return result.Outcome == ClinicManagementOutcome.Ok
                ? StatusCode(StatusCodes.Status201Created, result.Value)
                : PlatformFeeResults.ToAction(this, result);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            return Unavailable(exception, "create");
        }
    }

    [HttpPut("{dishId:guid}")]
    [Consumes("application/json")]
    [ProducesResponseType<AdminDishSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Update(Guid dishId, [FromBody] AdminDishRequest? request, CancellationToken cancellationToken) =>
        Mutate(actor => _dishes.UpdateAsync(actor, dishId, request, cancellationToken), "update");

    [HttpPost("{dishId:guid}/retire")]
    [ProducesResponseType<AdminDishSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Retire(Guid dishId, CancellationToken cancellationToken) =>
        Mutate(actor => _dishes.RetireAsync(actor, dishId, cancellationToken), "retire");

    [HttpPost("{dishId:guid}/reactivate")]
    [ProducesResponseType<AdminDishSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Reactivate(Guid dishId, CancellationToken cancellationToken) =>
        Mutate(actor => _dishes.ReactivateAsync(actor, dishId, cancellationToken), "reactivate");

    private async Task<IActionResult> Mutate(Func<AdminActor, Task<ClinicManagementResult<AdminDishSummary>>> action, string operation)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        return await Run(() => action(actor), AdminDishCatalogService.Messages.Unavailable, operation);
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
                "The admin dish catalog could not {Operation}: {Reason}",
                operation,
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, unavailable);
        }
    }

    private IActionResult Unavailable(UserDatabaseUnavailableException exception, string operation)
    {
        _logger.LogWarning(
            "The admin dish catalog could not {Operation}: {Reason}",
            operation,
            DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
        return PlatformFeeResults.Unavailable(this, AdminDishCatalogService.Messages.Unavailable);
    }
}
