using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Sync;
using SmartNutrition.Sync;

namespace SmartNutrition.Controllers;

// FR-003. The snapshot belongs to the validated token subject. Another device
// signed in as the same account receives these same rows.
[ApiController]
[Route("api/sync")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SyncController : ControllerBase
{
    private readonly SyncService _sync;
    private readonly ILogger<SyncController> _logger;

    public SyncController(SyncService sync, ILogger<SyncController> logger)
    {
        _sync = sync;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<SyncResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        SyncResult result;
        try
        {
            var email = User.FindFirst(SupabaseAccessTokenValidator.EmailClaimType)?.Value;
            result = await _sync.GetAsync(userId, email, cancellationToken);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Sync request could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Your data is temporarily unavailable.");
        }

        return result.Outcome switch
        {
            SyncOutcome.Success => Ok(result.Value),
            _ => Problem(statusCode: StatusCodes.Status403Forbidden, title: "Account data is for user accounts.")
        };
    }
}
