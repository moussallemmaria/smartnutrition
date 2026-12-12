using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-063 Appointment Booking and FR-065 cancellation/rescheduling. Authenticated Regular Users only.
/// Creates PendingDeposit appointments, settles isolated test deposits via trusted backend,
/// and lists the caller's own bookings. Never trusts a client-supplied user id or price.
/// </summary>
[ApiController]
[Route("api/account/appointments")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AppointmentBookingController : ControllerBase
{
    private readonly AppointmentBookingService _bookings;
    private readonly ILogger<AppointmentBookingController> _logger;

    public AppointmentBookingController(
        AppointmentBookingService bookings,
        ILogger<AppointmentBookingController> logger)
    {
        _bookings = bookings;
        _logger = logger;
    }

    [HttpGet("bookable")]
    [ProducesResponseType<BookableAvailabilityListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> ListBookable(
        [FromQuery] Guid dietitianId,
        [FromQuery] string mode,
        CancellationToken cancellationToken,
        [FromQuery] Guid? rescheduleAppointmentId = null) =>
        RunAsync(userId => _bookings.ListBookableAsync(
            userId, dietitianId, mode, cancellationToken, rescheduleAppointmentId));

    [HttpGet]
    [ProducesResponseType<AppointmentBookingListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> ListMine(CancellationToken cancellationToken) =>
        RunAsync(userId => _bookings.ListMineAsync(userId, cancellationToken));

    [HttpGet("{appointmentId:guid}")]
    [ProducesResponseType<AppointmentBookingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> GetMine(Guid appointmentId, CancellationToken cancellationToken) =>
        RunAsync(userId => _bookings.GetMineAsync(userId, appointmentId, cancellationToken));

    [HttpPost]
    [ProducesResponseType<AppointmentBookingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Create(
        [FromBody] CreateAppointmentBookingRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _bookings.CreateAsync(userId, request, cancellationToken));

    [HttpPost("{appointmentId:guid}/cancel")]
    [ProducesResponseType<AppointmentBookingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Cancel(Guid appointmentId, CancellationToken cancellationToken) =>
        RunAsync(userId => _bookings.CancelAsync(userId, appointmentId, cancellationToken));

    /// <summary>
    /// FR-065. Moves a Booked appointment to another open window of the same dietitian.
    /// The original becomes Rescheduled and its settled deposit moves to the replacement.
    /// </summary>
    [HttpPost("{appointmentId:guid}/reschedule")]
    [ProducesResponseType<AppointmentBookingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Reschedule(
        Guid appointmentId,
        [FromBody] RescheduleAppointmentRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _bookings.RescheduleAsync(userId, appointmentId, request, cancellationToken));

    [HttpPost("{appointmentId:guid}/deposit")]
    [ProducesResponseType<AppointmentBookingResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> PayDeposit(
        Guid appointmentId,
        [FromBody] PayAppointmentDepositRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _bookings.PayDepositAsync(userId, appointmentId, request, cancellationToken));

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
                "Appointment booking could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Appointment booking is temporarily unavailable.");
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(result.Value),
            MealPlanOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Appointment booking is for regular user accounts."),
            MealPlanOutcome.NotDietitian => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Appointment booking is for regular user accounts."),
            MealPlanOutcome.Conflict => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.Message ?? "That booking conflicts with an existing appointment."),
            MealPlanOutcome.Blocked => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: result.Message ?? "Appointment booking is temporarily unavailable."),
            MealPlanOutcome.InvalidRequest => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid."),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: result.Message ?? "The request is not valid.")
        };
    }
}
