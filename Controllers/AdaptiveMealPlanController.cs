using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Planning;

namespace SmartNutrition.Controllers;

// FR-025 / FR-052–FR-055. JWT subject owns every questionnaire and next plan.
[ApiController]
[Route("api/account/planning-review")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdaptiveMealPlanController : ControllerBase
{
    private readonly AdaptiveMealPlanService _adaptive;
    private readonly ILogger<AdaptiveMealPlanController> _logger;

    public AdaptiveMealPlanController(
        AdaptiveMealPlanService adaptive,
        ILogger<AdaptiveMealPlanController> logger)
    {
        _adaptive = adaptive;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<PlanningReviewStatusResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetStatus(CancellationToken cancellationToken) =>
        RunAsync(userId => _adaptive.GetReviewStatusAsync(userId, cancellationToken));

    [HttpGet("questionnaire")]
    [ProducesResponseType<PlanningQuestionnaireResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetQuestionnaire(CancellationToken cancellationToken) =>
        RunAsync(userId => _adaptive.GetQuestionnaireAsync(userId, cancellationToken));

    [HttpPut("answers/{questionCode}")]
    [ProducesResponseType<PlanningQuestionnaireResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Answer(
        string questionCode,
        [FromBody] AnswerPlanningQuestionRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(
            userId => _adaptive.AnswerAsync(userId, questionCode, request.AnswerText, cancellationToken),
            field: "answerText");

    [HttpPost("complete")]
    [ProducesResponseType<PlanningQuestionnaireResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Complete(CancellationToken cancellationToken) =>
        RunAsync(userId => _adaptive.CompleteQuestionnaireAsync(userId, cancellationToken));

    [HttpPost("generate")]
    [ProducesResponseType<AdaptiveMealPlanResponse>(StatusCodes.Status201Created)]
    public Task<IActionResult> Generate(CancellationToken cancellationToken) =>
        RunAsync(userId => _adaptive.GenerateNextAsync(userId, cancellationToken), created: true);

    private async Task<IActionResult> RunAsync<T>(
        Func<Guid, Task<MealPlanResult<T>>> action,
        bool created = false,
        string? field = null)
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
                "Planning review could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Meal planning is temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success when created => StatusCode(StatusCodes.Status201Created, result.Value),
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Adaptive meal plans are for user accounts."),
            MealPlanOutcome.Conflict => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.Message ?? "That planning step conflicts with your current plan."),
            MealPlanOutcome.Blocked => UnprocessableEntity(new MealPlanProblem
            {
                Title = "Complete the required profile and assessment steps before generating a plan.",
                PlanBlockers = result.Blockers
            }),
            MealPlanOutcome.NoSuitableMeals => UnprocessableEntity(new MealPlanProblem
            {
                Title = "No suitable meals fit your restrictions for every meal type.",
                UnfilledSlotTypes = result.UnfilledSlotTypes
            }),
            MealPlanOutcome.SubscriptionRequired => StatusCode(
                StatusCodes.Status402PaymentRequired,
                new ProblemDetails { Title = result.Message ?? "A Premium subscription is required." }),
            _ => field is null
                ? Problem(statusCode: StatusCodes.Status400BadRequest, title: result.Message ?? "The request is not valid.")
                : ValidationProblem(field, result.Message ?? "The request is not valid.")
        };
    }

    private IActionResult ValidationProblem(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }
}
