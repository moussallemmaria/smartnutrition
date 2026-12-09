using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using SmartNutrition.Planning;

namespace SmartNutrition.Controllers;

// FR-010 to FR-014. The plan belongs to the validated token subject; the body
// never chooses whose plan is read or written.
[ApiController]
[Route("api/account/meal-plans")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class MealPlanController : ControllerBase
{
    private readonly MealPlanService _plans;
    private readonly ILogger<MealPlanController> _logger;

    public MealPlanController(MealPlanService plans, ILogger<MealPlanController> logger)
    {
        _plans = plans;
        _logger = logger;
    }

    [HttpGet("settings")]
    [ProducesResponseType<MealPlanSettingsResponse>(StatusCodes.Status200OK)]
    public IActionResult GetSettings() => Ok(MealPlanService.Settings());

    [HttpGet("current")]
    [ProducesResponseType<MealPlanResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> GetCurrent(CancellationToken cancellationToken) =>
        RunAsync(userId => _plans.GetCurrentAsync(userId, cancellationToken));

    [HttpPost]
    [ProducesResponseType<MealPlanResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<MealPlanProblem>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Generate([FromBody] GenerateMealPlanRequest request, CancellationToken cancellationToken) =>
        RunAsync(userId => _plans.GenerateAsync(userId, request.Days, cancellationToken), created: true, field: "days");

    // FR-014. Choosing among the meal's current options is free and can be changed.
    [HttpPut("slots/{slotId:guid}/selection")]
    [ProducesResponseType<SelectMealResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Select(Guid slotId, [FromBody] SelectMealRequest request, CancellationToken cancellationToken) =>
        RunAsync(userId => _plans.SelectAsync(userId, slotId, request.MealId, cancellationToken), field: "mealId");

    // FR-057. Make a day a free day (no meal schedule; tracking continues), or undo it.
    [HttpPut("days/{planDayId:guid}/flexible")]
    [ProducesResponseType<MealPlanResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<MealPlanProblem>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> SetFlexibleDay(
        Guid planDayId,
        [FromBody] SetFlexibleDayRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _plans.SetFlexibleDayAsync(userId, planDayId, request.IsFlexible, cancellationToken), field: "isFlexible");

    // FR-034. Cook this meal at home, or order it from a restaurant. Not a meal change.
    [HttpPut("slots/{slotId:guid}/preparation-mode")]
    [ProducesResponseType<SelectMealResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> SetPreparationMode(
        Guid slotId,
        [FromBody] SetPreparationModeRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _plans.SetPreparationModeAsync(userId, slotId, request.Mode, cancellationToken), field: "mode");

    // FR-015 / FR-016 / FR-017. New options for one meal: the change that counts
    // toward the one free change per day.
    [HttpPost("slots/{slotId:guid}/new-options")]
    [ProducesResponseType<SelectMealResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<MealPlanProblem>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<MealPlanProblem>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> ReplaceOptions(Guid slotId, CancellationToken cancellationToken) =>
        RunAsync(userId => _plans.ReplaceOptionsAsync(userId, slotId, cancellationToken));

    // FR-043. Mark a scheduled meal completed (or undo / skip). Selection (FR-014) is separate.
    [HttpPut("slots/{slotId:guid}/status")]
    [ProducesResponseType<SelectMealResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> SetStatus(
        Guid slotId,
        [FromBody] SetMealSlotStatusRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(
            userId => _plans.SetSlotStatusAsync(userId, slotId, request?.Status, cancellationToken),
            field: "status");

    // FR-044. Mark a scheduled water intake completed (creates WaterLog) or undo to Planned.
    [HttpPut("days/{planDayId:guid}/water/{scheduledWaterId:guid}/status")]
    [ProducesResponseType<WaterIntakeStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> SetWaterStatus(
        Guid planDayId,
        Guid scheduledWaterId,
        [FromBody] SetWaterIntakeStatusRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(
            userId => _plans.SetWaterIntakeStatusAsync(
                userId,
                planDayId,
                scheduledWaterId,
                request?.Status,
                cancellationToken),
            field: "status");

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
                "Meal plan request could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Meal plans are temporarily unavailable.");
        }

        switch (result.Outcome)
        {
            case MealPlanOutcome.Success when created:
                return StatusCode(StatusCodes.Status201Created, result.Value);
            case MealPlanOutcome.Success:
                return Ok(result.Value);
            case MealPlanOutcome.NotFound:
                return Problem(statusCode: StatusCodes.Status404NotFound, title: result.Message ?? "No meal plan was found.");
            case MealPlanOutcome.NotRegularUser:
                return Problem(statusCode: StatusCodes.Status403Forbidden, title: "Meal plans are for user accounts.");
            case MealPlanOutcome.Conflict:
                return Problem(statusCode: StatusCodes.Status409Conflict, title: result.Message);
            case MealPlanOutcome.Blocked:
                return UnprocessableEntity(new MealPlanProblem
                {
                    Title = "Your plan can't be created yet.",
                    PlanBlockers = result.Blockers
                });
            case MealPlanOutcome.NoSuitableMeals when result.Message is not null:
                return UnprocessableEntity(new MealPlanProblem { Title = result.Message });
            case MealPlanOutcome.NoSuitableMeals:
                return UnprocessableEntity(new MealPlanProblem
                {
                    Title = "We couldn't find meals that fit all of your restrictions for: "
                        + string.Join(", ", result.UnfilledSlotTypes.Select(type => type.ToLowerInvariant()))
                        + ". Review your allergies, preferences, and dislikes, or ask a dietitian for a custom plan.",
                    UnfilledSlotTypes = result.UnfilledSlotTypes
                });
            case MealPlanOutcome.SubscriptionRequired:
                // FR-017. The requirement is shown before anything changes.
                return StatusCode(StatusCodes.Status402PaymentRequired, new MealPlanProblem
                {
                    Title = result.Message
                        ?? "You've used today's free meal change. New options for more meals today need a Premium subscription."
                });
            default:
                ModelState.AddModelError(field ?? string.Empty, result.Message ?? "The request is not valid.");
                return ValidationProblem(ModelState);
        }
    }
}
