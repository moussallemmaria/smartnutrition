using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Dietitians;
using SmartNutrition.Models.Dietitians;
using SmartNutrition.Planning;

namespace SmartNutrition.Controllers;

// FR-060 Dietitian Search and Profiles (directory implementation).
// Verified dietitians only; the caller is the JWT subject.
// Mounted under dietitian-directory so it coexists with DietitianBrowseController
// at api/account/dietitians (FR-060 browse + FR-063 booking entry).
[ApiController]
[Route("api/account/dietitian-directory")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DietitianDirectoryController : ControllerBase
{
    private readonly DietitianDirectoryService _directory;
    private readonly ILogger<DietitianDirectoryController> _logger;

    public DietitianDirectoryController(DietitianDirectoryService directory, ILogger<DietitianDirectoryController> logger)
    {
        _directory = directory;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<DietitianSearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<IActionResult> Search([FromQuery] DietitianSearchRequest request, CancellationToken cancellationToken) =>
        RunAsync(userId => _directory.SearchAsync(userId, request, cancellationToken));

    [HttpGet("{dietitianId:guid}")]
    [ProducesResponseType<DietitianProfileDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Profile(Guid dietitianId, CancellationToken cancellationToken) =>
        RunAsync(userId => _directory.GetProfileAsync(userId, dietitianId, cancellationToken));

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
                "Dietitian directory could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Dietitians are temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser => Problem(statusCode: StatusCodes.Status403Forbidden, title: "Dietitian search is for user accounts."),
            _ => Problem(statusCode: StatusCodes.Status400BadRequest, title: result.Message ?? "The request is not valid.")
        };
    }
}
