using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-060 Dietitian Search and Profiles. Authenticated Regular Users only.
/// Temporary selection stays on the client — this API never writes ClientAssignment or appointments.
/// </summary>
[ApiController]
[Route("api/account/dietitians")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DietitianBrowseController : ControllerBase
{
    private readonly DietitianBrowseService _browse;
    private readonly ILogger<DietitianBrowseController> _logger;

    public DietitianBrowseController(
        DietitianBrowseService browse,
        ILogger<DietitianBrowseController> logger)
    {
        _browse = browse;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<DietitianListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(
        [FromQuery] string? q,
        [FromQuery] string? specialty,
        [FromQuery] string? language,
        [FromQuery] string? clinic,
        [FromQuery] bool? offersOnline,
        [FromQuery] bool? offersInPerson,
        [FromQuery] bool? hasOpenAvailability,
        [FromQuery] decimal? maxPrice,
        [FromQuery] string? currency,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _browse.ListAsync(
            userId,
            new DietitianBrowseQuery
            {
                Q = q,
                Specialty = specialty,
                Language = language,
                Clinic = clinic,
                OffersOnline = offersOnline,
                OffersInPerson = offersInPerson,
                HasOpenAvailability = hasOpenAvailability,
                MaxPrice = maxPrice,
                Currency = currency,
            },
            cancellationToken));

    [HttpGet("{dietitianId:guid}")]
    [ProducesResponseType<DietitianProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(Guid dietitianId, CancellationToken cancellationToken) =>
        RunAsync(userId => _browse.GetAsync(userId, dietitianId, cancellationToken));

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
                "Dietitian browse could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Dietitian search is temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Dietitian search is for regular user accounts."),
            MealPlanOutcome.InvalidRequest => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid."),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
