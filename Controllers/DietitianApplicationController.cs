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
/// FR-076: the signed-in applicant's own dietitian application. GET returns the caller's account state and latest
/// application (never another person's); POST submits a Pending application for a new account that has no
/// SmartNutrition profile yet. The e-mail comes from the validated token; the body binds only the professional
/// details, so a role, verification status, clinic or decision can never be supplied.
/// </summary>
[ApiController]
[Route("api/account/dietitian-application")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DietitianApplicationController : ControllerBase
{
    private readonly DietitianApplicationService _applications;
    private readonly ILogger<DietitianApplicationController> _logger;

    public DietitianApplicationController(DietitianApplicationService applications, ILogger<DietitianApplicationController> logger)
    {
        _applications = applications;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<DietitianApplicationStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(CancellationToken cancellationToken) =>
        RunAsync(userId => _applications.GetOwnStatusAsync(userId, cancellationToken));

    [HttpPost]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(4096)]
    [ProducesResponseType<DietitianApplicationStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Submit([FromBody] SubmitDietitianApplicationRequest? request, CancellationToken cancellationToken) =>
        RunAsync(userId => _applications.SubmitAsync(
            userId,
            User.FindFirst(SupabaseAccessTokenValidator.EmailClaimType)?.Value,
            request,
            cancellationToken));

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
                "Dietitian application could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, DietitianApplicationService.Messages.Unavailable);
        }
    }
}
