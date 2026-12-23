using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Payments;
using SmartNutrition.Payments;
using SmartNutrition.Planning;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-069 deposit payment attempts for the signed-in Regular User. The user ID always comes from the access
/// token. Amount and currency always come from the appointment. A return from the payment page confirms nothing
/// by itself: verify asks the provider, and only its answer can confirm the deposit.
/// </summary>
[ApiController]
[Route("api/account")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class PaymentAttemptsController : ControllerBase
{
    /// <summary>Seconds a client waits before retrying after a temporary outage.</summary>
    public const int RetryAfterSeconds = 30;

    private readonly DepositPaymentService _payments;
    private readonly ILogger<PaymentAttemptsController> _logger;

    public PaymentAttemptsController(DepositPaymentService payments, ILogger<PaymentAttemptsController> logger)
    {
        _payments = payments;
        _logger = logger;
    }

    [HttpGet("payments/methods")]
    [ProducesResponseType<PaymentMethodsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public IActionResult ListMethods()
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out _))
        {
            return Unauthorized();
        }

        var methods = _payments.ListMethods();
        return Ok(new PaymentMethodsResponse
        {
            Available = methods.Count > 0,
            Message = methods.Count > 0 ? null : DepositPaymentMessages.PaymentsUnavailable,
            Methods = methods.Select(item => new PaymentMethodItem
            {
                Method = item.Method,
                IsTest = item.IsTest,
                TestLabel = item.TestLabel,
            }).ToList(),
        });
    }

    [HttpPost("appointments/{appointmentId:guid}/payment-attempts")]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(1024)]
    [ProducesResponseType<PaymentAttemptResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Start(
        Guid appointmentId,
        [FromBody] StartPaymentAttemptRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _payments.StartAttemptAsync(userId, appointmentId, request.Method, cancellationToken), includeCheckoutPath: true);

    [HttpGet("appointments/{appointmentId:guid}/payment-attempts/current")]
    [ProducesResponseType<PaymentAttemptResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Current(Guid appointmentId, CancellationToken cancellationToken) =>
        RunAsync(userId => _payments.GetCurrentAttemptAsync(userId, appointmentId, cancellationToken), includeCheckoutPath: false);

    [HttpPost("appointments/{appointmentId:guid}/payment-attempts/{paymentId:guid}/verify")]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(1024)]
    [ProducesResponseType<PaymentAttemptResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Verify(Guid appointmentId, Guid paymentId, CancellationToken cancellationToken) =>
        RunAsync(userId => _payments.VerifyAttemptAsync(userId, appointmentId, paymentId, cancellationToken), includeCheckoutPath: false);

    [HttpPost("appointments/{appointmentId:guid}/payment-attempts/{paymentId:guid}/cancel")]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(1024)]
    [ProducesResponseType<PaymentAttemptResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Cancel(Guid appointmentId, Guid paymentId, CancellationToken cancellationToken) =>
        RunAsync(userId => _payments.CancelAttemptAsync(userId, appointmentId, paymentId, cancellationToken), includeCheckoutPath: false);

    private async Task<IActionResult> RunAsync(
        Func<Guid, Task<MealPlanResult<DepositAttemptView>>> action,
        bool includeCheckoutPath)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        MealPlanResult<DepositAttemptView> result;
        try
        {
            result = await action(userId);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Payment attempt could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Unavailable(DepositPaymentMessages.TrustedUnavailable);
        }

        return result.Outcome switch
        {
            MealPlanOutcome.Success => Ok(PaymentAttemptResponse.From(result.Value!, includeCheckoutPath)),
            MealPlanOutcome.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: result.Message ?? "Not found."),
            MealPlanOutcome.NotRegularUser or MealPlanOutcome.NotDietitian => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Deposit payments are for regular user accounts."),
            MealPlanOutcome.Conflict => Problem(statusCode: StatusCodes.Status409Conflict, title: result.Message),
            MealPlanOutcome.Blocked => Unavailable(result.Message ?? DepositPaymentMessages.ProviderUnavailable),
            _ => Problem(statusCode: StatusCodes.Status400BadRequest, title: result.Message ?? "The request is not valid."),
        };
    }

    private ObjectResult Unavailable(string message)
    {
        Response.Headers.RetryAfter = RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: message);
    }
}
