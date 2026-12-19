using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Dietitians;
using SmartNutrition.Payments;
using SmartNutrition.Professional;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-076 minimal System Administrator review of dietitian applications (not the full FR-077 or FR-078 modules):
/// list with a status filter, "Approve &amp; Verify" and reject with a reason. Only the stored role Admin is
/// accepted (403 otherwise); the database re-checks the declared administrator on every decision.
/// </summary>
[ApiController]
[Route("api/admin/dietitian-applications")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminDietitianApplicationsController : ControllerBase
{
    private readonly DietitianApplicationService _applications;
    private readonly ILogger<AdminDietitianApplicationsController> _logger;

    public AdminDietitianApplicationsController(DietitianApplicationService applications, ILogger<AdminDietitianApplicationsController> logger)
    {
        _applications = applications;
        _logger = logger;
    }

    /// <summary>Applications, Pending first (oldest first). <c>status</c>: Pending, Approved or Rejected.</summary>
    [HttpGet]
    [ProducesResponseType<AdminDietitianApplicationsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List([FromQuery] string? status, CancellationToken cancellationToken) =>
        RunAsync(userId => _applications.ListAsync(userId, status, cancellationToken));

    /// <summary>Approve &amp; Verify: creates the independent, Verified dietitian account and records the decision.</summary>
    [HttpPost("{applicationId:guid}/approve")]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(1024)]
    [ProducesResponseType<AdminDietitianApplicationItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Approve(Guid applicationId, CancellationToken cancellationToken) =>
        RunAsync(userId => _applications.ApproveAsync(userId, applicationId, cancellationToken));

    /// <summary>Rejects a Pending application with a reason (3 to 500 characters). No account is created.</summary>
    [HttpPost("{applicationId:guid}/reject")]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(2048)]
    [ProducesResponseType<AdminDietitianApplicationItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Reject(
        Guid applicationId,
        [FromBody] RejectDietitianApplicationRequest? request,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _applications.RejectAsync(userId, applicationId, request, cancellationToken));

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
                "Dietitian application review could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, DietitianApplicationService.Messages.Unavailable);
        }
    }
}
