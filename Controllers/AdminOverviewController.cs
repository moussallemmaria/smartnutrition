using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 System Administrator overview: platform-wide counts only (no personal, medical or payment details).
/// The caller is identified by the validated access token alone and must have the stored role Admin (403
/// otherwise); a client-supplied role or identity is never trusted. Read-only.
/// </summary>
[ApiController]
[Route("api/admin/overview")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminOverviewController : ControllerBase
{
    private readonly AdminOverviewService _overview;
    private readonly ILogger<AdminOverviewController> _logger;

    public AdminOverviewController(AdminOverviewService overview, ILogger<AdminOverviewController> logger)
    {
        _overview = overview;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<AdminOverviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        try
        {
            return PlatformFeeResults.ToAction(this, await _overview.GetAsync(userId, cancellationToken));
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "The admin overview could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, AdminOverviewService.Messages.Unavailable);
        }
    }
}
