using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;

namespace SmartNutrition.Controllers;

/// <summary>
/// Dietitian-facing appointment inbox for FR-063 bookings owned by the authenticated dietitian.
/// Separate from Regular User <c>/api/account/appointments</c>. Never returns another dietitian's rows.
/// </summary>
[ApiController]
[Route("api/account/dietitian/appointments")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DietitianAppointmentsController : ControllerBase
{
    private readonly AppointmentBookingService _bookings;
    private readonly ILogger<DietitianAppointmentsController> _logger;

    public DietitianAppointmentsController(
        AppointmentBookingService bookings,
        ILogger<DietitianAppointmentsController> logger)
    {
        _bookings = bookings;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<AppointmentBookingListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ListMine(CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        MealPlanResult<AppointmentBookingListResponse> result;
        try
        {
            result = await _bookings.ListForDietitianAsync(userId, cancellationToken);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Dietitian appointments could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Appointments are temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotDietitian => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Dietitian appointments are for dietitian accounts."),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "Appointments could not be loaded.")
        };
    }

    /// <summary>FR-064. Detail for one appointment owned by the authenticated dietitian.</summary>
    [HttpGet("{appointmentId:guid}")]
    [ProducesResponseType<AppointmentBookingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetMine(Guid appointmentId, CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        MealPlanResult<AppointmentBookingResponse> result;
        try
        {
            result = await _bookings.GetForDietitianAsync(userId, appointmentId, cancellationToken);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Dietitian appointment detail could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Appointments are temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotDietitian => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Dietitian appointments are for dietitian accounts."),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "That appointment was not found."),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "Appointment details could not be loaded.")
        };
    }

    /// <summary>
    /// FR-065. The authenticated dietitian cancels one of their own Booked appointments.
    /// The deposit is recorded as Refunded in the database only; no payment provider is called.
    /// </summary>
    [HttpPost("{appointmentId:guid}/cancel")]
    [ProducesResponseType<AppointmentBookingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Cancel(Guid appointmentId, CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        MealPlanResult<AppointmentBookingResponse> result;
        try
        {
            result = await _bookings.CancelForDietitianAsync(userId, appointmentId, cancellationToken);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Dietitian appointment cancellation could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Appointments are temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotDietitian => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Dietitian appointments are for dietitian accounts."),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "That appointment was not found."),
            MealPlanOutcome.Conflict => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.Message ?? "That appointment cannot be cancelled."),
            MealPlanOutcome.Blocked => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: result.Message ?? "Appointment cancellation is temporarily unavailable."),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The appointment could not be cancelled.")
        };
    }
}
