using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Nutrition;
using SmartNutrition.Nutrition;

namespace SmartNutrition.Controllers;

// FR-005. User identity comes from JWT claims only; the body never supplies a user id.
[ApiController]
[Route("api/account/nutrition-assessments")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class NutritionAssessmentController : ControllerBase
{
    private readonly INutritionAssessmentService _assessments;
    private readonly ILogger<NutritionAssessmentController> _logger;

    public NutritionAssessmentController(
        INutritionAssessmentService assessments,
        ILogger<NutritionAssessmentController> logger)
    {
        _assessments = assessments;
        _logger = logger;
    }

    [HttpGet("readiness")]
    [ProducesResponseType<NutritionAssessmentReadinessResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Readiness(CancellationToken cancellationToken) =>
        RunAsync(userId => _assessments.GetReadinessAsync(userId, cancellationToken));

    [HttpGet("latest")]
    [ProducesResponseType<NutritionAssessmentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Latest(CancellationToken cancellationToken) =>
        RunAsync(userId => _assessments.GetLatestAsync(userId, cancellationToken));

    [HttpGet]
    [ProducesResponseType<NutritionAssessmentListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(CancellationToken cancellationToken) =>
        RunAsync(userId => _assessments.ListAsync(userId, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<NutritionAssessmentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        RunAsync(userId => _assessments.GetByIdAsync(userId, id, cancellationToken));

    [HttpPost]
    [ProducesResponseType<NutritionAssessmentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Calculate(CancellationToken cancellationToken) =>
        RunAsync(userId => _assessments.CalculateAndPersistAsync(userId, cancellationToken), created: true);

    private async Task<IActionResult> RunAsync<T>(
        Func<Guid, Task<NutritionAssessmentResult<T>>> action,
        bool created = false)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await action(userId);
            return Map(result, created);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Nutrition assessment could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Nutrition assessment is temporarily unavailable.");
        }
    }

    private IActionResult Map<T>(NutritionAssessmentResult<T> result, bool created)
        where T : class
    {
        switch (result.Outcome)
        {
            case NutritionAssessmentOutcome.Success when created:
                return StatusCode(StatusCodes.Status201Created, result.Value);
            case NutritionAssessmentOutcome.Success:
                return Ok(result.Value);
            case NutritionAssessmentOutcome.NotFound:
                return Problem(
                    statusCode: StatusCodes.Status404NotFound,
                    title: result.Message ?? "No nutrition assessment was found.");
            case NutritionAssessmentOutcome.NotRegularUser:
                return Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Nutrition assessments are for user accounts.");
            case NutritionAssessmentOutcome.IncompleteProfile:
                return UnprocessableEntity(new
                {
                    title = "Complete the required profile information before generating a nutrition assessment.",
                    missingFields = result.MissingFields
                });
            case NutritionAssessmentOutcome.CalculationFailed:
                return Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: result.Message ?? "The nutrition assessment could not be calculated.");
            default:
                return Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "The nutrition assessment request could not be completed.");
        }
    }
}
