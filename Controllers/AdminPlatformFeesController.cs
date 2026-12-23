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
/// FR-075 minimal System Administrator endpoints (not the full FR-077): the monthly fee price and its history, fees
/// across clinics with filters, and waiving a Due fee. Only the stored role Admin is accepted (403 otherwise); a
/// client-supplied role is never trusted. The database re-checks the declared administrator on every write.
/// </summary>
[ApiController]
[Route("api/admin/platform-fees")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminPlatformFeesController : ControllerBase
{
    private readonly PlatformFeeService _fees;
    private readonly ILogger<AdminPlatformFeesController> _logger;

    public AdminPlatformFeesController(PlatformFeeService fees, ILogger<AdminPlatformFeesController> logger)
    {
        _fees = fees;
        _logger = logger;
    }

    /// <summary>Fees of every clinic, newest period first. <c>period</c> is yyyy-MM; <c>status</c> Due, Overdue, Paid or Waived.</summary>
    [HttpGet]
    [ProducesResponseType<AdminPlatformFeesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(
        [FromQuery] Guid? clinicId,
        [FromQuery] string? period,
        [FromQuery] string? status,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _fees.ListAllAsync(userId, clinicId, period, status, cancellationToken));

    [HttpGet("schedule")]
    [ProducesResponseType<PlatformFeeScheduleResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Schedule(CancellationToken cancellationToken) =>
        RunAsync(userId => _fees.GetScheduleAsync(userId, cancellationToken));

    /// <summary>Adds a monthly price from a future month (BR-087). Existing fee records never change.</summary>
    [HttpPost("schedule")]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(1024)]
    [ProducesResponseType<PlatformFeeScheduleResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Configure([FromBody] ConfigurePlatformFeeRequest? request, CancellationToken cancellationToken) =>
        RunAsync(userId => _fees.ConfigureAsync(userId, request, cancellationToken));

    /// <summary>Waives a Due fee with a reason; refused while a payment attempt for it is Pending (BR-089).</summary>
    [HttpPost("{feeId:guid}/waive")]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(2048)]
    [ProducesResponseType<PlatformFeeItemResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Waive(Guid feeId, [FromBody] WaivePlatformFeeRequest? request, CancellationToken cancellationToken) =>
        RunAsync(userId => _fees.WaiveAsync(userId, feeId, request, cancellationToken));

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
                "Platform fee administration could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, PlatformFeeService.Messages.Unavailable);
        }
    }
}
