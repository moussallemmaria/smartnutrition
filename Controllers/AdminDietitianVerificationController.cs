using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-078 Dietitian Verification (System Administrator): list dietitians with their stored verification status, and
/// decide Pending ones (Pending → Verified, Pending → Rejected). The caller is identified by the validated access token
/// alone and must have the stored role Admin (403 otherwise). No request body is read, so no role, status or identity
/// can be supplied by the client.
/// </summary>
[ApiController]
[Route("api/admin/dietitian-verification")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminDietitianVerificationController : ControllerBase
{
    private readonly AdminDietitianVerificationService _verification;
    private readonly ILogger<AdminDietitianVerificationController> _logger;

    public AdminDietitianVerificationController(
        AdminDietitianVerificationService verification,
        ILogger<AdminDietitianVerificationController> logger)
    {
        _verification = verification;
        _logger = logger;
    }

    /// <summary>Dietitians, Pending first, then by name. <c>status</c>: Pending, Verified or Rejected (optional).</summary>
    [HttpGet]
    [ProducesResponseType<AdminDietitianVerificationList>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> List([FromQuery] string? status, CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        return await RunAsync(() => _verification.ListAsync(userId, status, cancellationToken));
    }

    /// <summary>Pending → Verified. 409 if the dietitian is not Pending, not a Dietitian account, or suspended.</summary>
    [HttpPost("{dietitianId:guid}/verify")]
    [ProducesResponseType<AdminDietitianVerificationItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Verify(Guid dietitianId, CancellationToken cancellationToken)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        return await RunAsync(() => _verification.VerifyAsync(actor, dietitianId, cancellationToken));
    }

    /// <summary>Pending → Rejected. 409 if the dietitian is not Pending, not a Dietitian account, or suspended.</summary>
    [HttpPost("{dietitianId:guid}/reject")]
    [ProducesResponseType<AdminDietitianVerificationItem>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Reject(Guid dietitianId, CancellationToken cancellationToken)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        return await RunAsync(() => _verification.RejectAsync(actor, dietitianId, cancellationToken));
    }

    private async Task<IActionResult> RunAsync<T>(Func<Task<ClinicManagementResult<T>>> action)
        where T : class
    {
        try
        {
            return PlatformFeeResults.ToAction(this, await action());
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Dietitian verification could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, AdminDietitianVerificationService.Messages.Unavailable);
        }
    }
}
