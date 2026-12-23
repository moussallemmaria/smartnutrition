using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.PlatformFees;
using SmartNutrition.Payments;
using SmartNutrition.PlatformFees;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-075 Platform Clinic Fee for the clinic administrator. The caller is the signed-in account from the access token;
/// the services check the stored ClinicAdmin role and that the caller manages the clinic on every call (other roles
/// 403, other clinics and their fees 404). Amount and currency always come from the stored fee record. There is no
/// endpoint to change or waive a fee here (BR-091).
/// </summary>
[ApiController]
[Route("api/clinic-admin/clinics/{clinicId:guid}/platform-fees")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ClinicPlatformFeesController : ControllerBase
{
    private readonly PlatformFeeService _fees;
    private readonly ClinicFeePaymentService _payments;
    private readonly ILogger<ClinicPlatformFeesController> _logger;

    public ClinicPlatformFeesController(
        PlatformFeeService fees,
        ClinicFeePaymentService payments,
        ILogger<ClinicPlatformFeesController> logger)
    {
        _fees = fees;
        _payments = payments;
        _logger = logger;
    }

    /// <summary>The clinic's monthly fees, newest first, with the current month's fee.</summary>
    [HttpGet]
    [ProducesResponseType<ClinicPlatformFeesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(Guid clinicId, CancellationToken cancellationToken) =>
        RunAsync(userId => _fees.GetClinicFeesAsync(userId, clinicId, cancellationToken));

    [HttpGet("{feeId:guid}/payment-attempts/current")]
    [ProducesResponseType<PlatformFeeAttemptResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> CurrentAttempt(Guid clinicId, Guid feeId, CancellationToken cancellationToken) =>
        RunAsync(userId => _payments.GetCurrentAttemptAsync(userId, clinicId, feeId, cancellationToken));

    /// <summary>Starts (or resumes) a simulated payment of the fee's stored amount. The body carries the method only.</summary>
    [HttpPost("{feeId:guid}/payment-attempts")]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(1024)]
    [ProducesResponseType<PlatformFeeAttemptResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> StartAttempt(
        Guid clinicId,
        Guid feeId,
        [FromBody] StartPlatformFeePaymentRequest? request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _payments.StartAttemptAsync(userId, clinicId, feeId, request?.Method, cancellationToken));

    [HttpPost("{feeId:guid}/payment-attempts/{paymentId:guid}/verify")]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(1024)]
    [ProducesResponseType<PlatformFeeAttemptResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> VerifyAttempt(Guid clinicId, Guid feeId, Guid paymentId, CancellationToken cancellationToken) =>
        RunAsync(userId => _payments.VerifyAttemptAsync(userId, clinicId, feeId, paymentId, cancellationToken));

    [HttpPost("{feeId:guid}/payment-attempts/{paymentId:guid}/cancel")]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(1024)]
    [ProducesResponseType<PlatformFeeAttemptResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> CancelAttempt(Guid clinicId, Guid feeId, Guid paymentId, CancellationToken cancellationToken) =>
        RunAsync(userId => _payments.CancelAttemptAsync(userId, clinicId, feeId, paymentId, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(Func<Guid, Task<ClinicManagementResult<T>>> action)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        try
        {
            return PlatformFeeResults.ToAction(this, await action(userId));
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Platform fees could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, PlatformFeeService.Messages.Unavailable);
        }
    }
}
