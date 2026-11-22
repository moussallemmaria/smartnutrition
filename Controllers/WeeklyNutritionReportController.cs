using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Planning;

namespace SmartNutrition.Controllers;

// FR-030. Weekly Nutrition Report. JWT subject owns every call. Premium Included.
[ApiController]
[Route("api/account/weekly-nutrition-reports")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class WeeklyNutritionReportController : ControllerBase
{
    private readonly WeeklyNutritionReportService _reports;
    private readonly ILogger<WeeklyNutritionReportController> _logger;

    public WeeklyNutritionReportController(
        WeeklyNutritionReportService reports,
        ILogger<WeeklyNutritionReportController> logger)
    {
        _reports = reports;
        _logger = logger;
    }

    [HttpGet("access")]
    [ProducesResponseType<WeeklyReportAccessResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetAccess(CancellationToken cancellationToken) =>
        RunAsync(userId => _reports.GetAccessAsync(userId, cancellationToken));

    [HttpGet]
    [ProducesResponseType<WeeklyReportListResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> ListReports(CancellationToken cancellationToken) =>
        RunAsync(userId => _reports.ListReportsAsync(userId, cancellationToken));

    [HttpGet("latest")]
    [ProducesResponseType<WeeklyNutritionReportResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetLatest(
        [FromQuery] DateOnly? weekStart,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _reports.GetOrGenerateReportAsync(userId, weekStart, cancellationToken));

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
                "Weekly nutrition report could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Weekly nutrition reports are temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Weekly nutrition reports are for user accounts."),
            MealPlanOutcome.SubscriptionRequired => StatusCode(
                StatusCodes.Status402PaymentRequired,
                new ProblemDetails { Title = result.Message ?? "A Premium subscription is required." }),
            MealPlanOutcome.InvalidRequest => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid."),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
