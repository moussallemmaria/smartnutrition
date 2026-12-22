using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 Part 6B: suspend and reactivate an account (BR-108 to BR-110). The acting administrator is taken only from
/// the validated access token; the body carries nothing. The service rechecks the stored role Admin and an active
/// account, refuses self-suspension and the last active Admin, and audits each change in the same transaction.
/// Not served until Part 6C (<see cref="AdminAccountSuspensionGate"/> off: 404, no database access).
/// </summary>
[ApiController]
[Route("api/admin/users/{userId:guid}")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminAccountStatusController : ControllerBase
{
    private readonly AdminAccountSuspensionService _suspensions;
    private readonly AdminAccountSuspensionGate _gate;
    private readonly ILogger<AdminAccountStatusController> _logger;

    public AdminAccountStatusController(
        AdminAccountSuspensionService suspensions,
        AdminAccountSuspensionGate gate,
        ILogger<AdminAccountStatusController> logger)
    {
        _suspensions = suspensions;
        _gate = gate;
        _logger = logger;
    }

    /// <summary>Suspends the account. 409 for your own account, the last active Admin, or an account already suspended.</summary>
    [HttpPost("suspend")]
    [ProducesResponseType<AdminAccountStatusChange>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Suspend(Guid userId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, suspend: true, cancellationToken);

    /// <summary>Reactivates a suspended account; the role is unchanged. 409 if the account is not suspended.</summary>
    [HttpPost("reactivate")]
    [ProducesResponseType<AdminAccountStatusChange>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Reactivate(Guid userId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, suspend: false, cancellationToken);

    private async Task<IActionResult> ChangeAsync(Guid userId, bool suspend, CancellationToken cancellationToken)
    {
        if (!_gate.Enabled)
        {
            return NotFound();
        }

        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        try
        {
            var result = suspend
                ? await _suspensions.SuspendAsync(actor, userId, cancellationToken)
                : await _suspensions.ReactivateAsync(actor, userId, cancellationToken);
            return PlatformFeeResults.ToAction(this, result);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "An account status change could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, AdminAccountSuspensionService.Messages.Unavailable);
        }
    }
}
