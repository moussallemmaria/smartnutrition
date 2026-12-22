using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 Part 9C System Administrator meal and recipe catalog. GET lists and searches meals (paged, optional status
/// filter); POST creates a meal with its ingredients, dietary preferences and cuisines; PUT {mealId} edits an active meal
/// that no plan or food log uses; POST {mealId}/retire and {mealId}/reactivate change its catalog status. Meals are never
/// deleted (there is no DELETE endpoint). The caller is identified by the validated access token alone and must be an
/// active System Administrator (403 otherwise); no role, actor or timestamp is taken from the request.
/// </summary>
[ApiController]
[Route("api/admin/meals")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminMealsController : ControllerBase
{
    private readonly AdminMealCatalogService _meals;
    private readonly ILogger<AdminMealsController> _logger;

    public AdminMealsController(AdminMealCatalogService meals, ILogger<AdminMealsController> logger)
    {
        _meals = meals;
        _logger = logger;
    }

    /// <summary><c>search</c>: part of the meal name, up to 100 characters. <c>status</c>: Active or Retired (all when omitted). <c>pageSize</c>: 1 to 100 (25).</summary>
    [HttpGet]
    [ProducesResponseType<AdminMealListResponse>(StatusCodes.Status200OK)]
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
            () => _meals.ListAsync(userId, search, status, page, pageSize, cancellationToken),
            AdminMealCatalogService.Messages.ListUnavailable,
            "list");
    }

    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<AdminMealSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create([FromBody] AdminMealRequest? request, CancellationToken cancellationToken)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        try
        {
            var result = await _meals.CreateAsync(actor, request, cancellationToken);
            return result.Outcome == ClinicManagementOutcome.Ok
                ? StatusCode(StatusCodes.Status201Created, result.Value)
                : PlatformFeeResults.ToAction(this, result);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            return Unavailable(exception, "create");
        }
    }

    [HttpPut("{mealId:guid}")]
    [Consumes("application/json")]
    [ProducesResponseType<AdminMealSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Update(Guid mealId, [FromBody] AdminMealRequest? request, CancellationToken cancellationToken) =>
        Mutate(actor => _meals.UpdateAsync(actor, mealId, request, cancellationToken), "update");

    [HttpPost("{mealId:guid}/retire")]
    [ProducesResponseType<AdminMealSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Retire(Guid mealId, CancellationToken cancellationToken) =>
        Mutate(actor => _meals.RetireAsync(actor, mealId, cancellationToken), "retire");

    [HttpPost("{mealId:guid}/reactivate")]
    [ProducesResponseType<AdminMealSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Reactivate(Guid mealId, CancellationToken cancellationToken) =>
        Mutate(actor => _meals.ReactivateAsync(actor, mealId, cancellationToken), "reactivate");

    private async Task<IActionResult> Mutate(Func<AdminActor, Task<ClinicManagementResult<AdminMealSummary>>> action, string operation)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        return await Run(() => action(actor), AdminMealCatalogService.Messages.Unavailable, operation);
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
                "The admin meal catalog could not {Operation}: {Reason}",
                operation,
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, unavailable);
        }
    }

    private IActionResult Unavailable(UserDatabaseUnavailableException exception, string operation)
    {
        _logger.LogWarning(
            "The admin meal catalog could not {Operation}: {Reason}",
            operation,
            DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
        return PlatformFeeResults.Unavailable(this, AdminMealCatalogService.Messages.Unavailable);
    }
}
