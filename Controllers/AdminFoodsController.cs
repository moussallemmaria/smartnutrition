using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 Part 9B System Administrator food catalog. GET lists and searches foods (paged, optional status filter);
/// POST creates a food with its declared allergens; PUT {foodId} edits an active food; POST {foodId}/retire and
/// {foodId}/reactivate change its catalog status. Foods are never deleted (there is no DELETE endpoint). The caller is
/// identified by the validated access token alone and must be an active System Administrator (403 otherwise); no role,
/// actor or timestamp is taken from the request.
/// </summary>
[ApiController]
[Route("api/admin/foods")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminFoodsController : ControllerBase
{
    private readonly AdminFoodCatalogService _foods;
    private readonly ILogger<AdminFoodsController> _logger;

    public AdminFoodsController(AdminFoodCatalogService foods, ILogger<AdminFoodsController> logger)
    {
        _foods = foods;
        _logger = logger;
    }

    /// <summary><c>search</c>: part of the food name, up to 100 characters. <c>status</c>: Active or Retired (all when omitted). <c>pageSize</c>: 1 to 100 (25).</summary>
    [HttpGet]
    [ProducesResponseType<AdminFoodListResponse>(StatusCodes.Status200OK)]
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
            () => _foods.ListAsync(userId, search, status, page, pageSize, cancellationToken),
            AdminFoodCatalogService.Messages.ListUnavailable,
            "list");
    }

    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<AdminFoodSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create([FromBody] AdminFoodRequest? request, CancellationToken cancellationToken)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        try
        {
            var result = await _foods.CreateAsync(actor, request, cancellationToken);
            return result.Outcome == ClinicManagementOutcome.Ok
                ? StatusCode(StatusCodes.Status201Created, result.Value)
                : PlatformFeeResults.ToAction(this, result);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            return Unavailable(exception, "create");
        }
    }

    [HttpPut("{foodId:guid}")]
    [Consumes("application/json")]
    [ProducesResponseType<AdminFoodSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Update(Guid foodId, [FromBody] AdminFoodRequest? request, CancellationToken cancellationToken) =>
        Mutate(actor => _foods.UpdateAsync(actor, foodId, request, cancellationToken), "update");

    [HttpPost("{foodId:guid}/retire")]
    [ProducesResponseType<AdminFoodSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Retire(Guid foodId, CancellationToken cancellationToken) =>
        Mutate(actor => _foods.RetireAsync(actor, foodId, cancellationToken), "retire");

    [HttpPost("{foodId:guid}/reactivate")]
    [ProducesResponseType<AdminFoodSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Reactivate(Guid foodId, CancellationToken cancellationToken) =>
        Mutate(actor => _foods.ReactivateAsync(actor, foodId, cancellationToken), "reactivate");

    private async Task<IActionResult> Mutate(Func<AdminActor, Task<ClinicManagementResult<AdminFoodSummary>>> action, string operation)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        return await Run(() => action(actor), AdminFoodCatalogService.Messages.Unavailable, operation);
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
                "The admin food catalog could not {Operation}: {Reason}",
                operation,
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, unavailable);
        }
    }

    private IActionResult Unavailable(UserDatabaseUnavailableException exception, string operation)
    {
        _logger.LogWarning(
            "The admin food catalog could not {Operation}: {Reason}",
            operation,
            DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
        return PlatformFeeResults.Unavailable(this, AdminFoodCatalogService.Messages.Unavailable);
    }
}
