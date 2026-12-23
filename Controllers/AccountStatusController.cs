using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

public sealed record AccountStatusResponse(string AccountStatus, DateTime? SuspendedAt);

/// <summary>
/// FR-077 Part 6C1: the signed-in user's own account status, the only endpoint a suspended account may call.
/// The account is the validated token's subject; nothing about another account can be read here.
/// </summary>
[ApiController]
[Route("api/account/status")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AccountStatusController : ControllerBase
{
    private readonly IAccountStatusReader _statuses;

    public AccountStatusController(IAccountStatusReader statuses) => _statuses = statuses;

    [HttpGet]
    [AllowSuspendedAccount]
    [ProducesResponseType<AccountStatusResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        var read = await _statuses.ReadAsync(userId, cancellationToken);
        return read.Status switch
        {
            AccountStatusReadStatus.Active or AccountStatusReadStatus.NotInstalled =>
                Ok(new AccountStatusResponse(DomainRules.AccountStatuses.Active, null)),
            AccountStatusReadStatus.Suspended => Ok(new AccountStatusResponse(DomainRules.AccountStatuses.Suspended, read.SuspendedAt)),
            AccountStatusReadStatus.Missing => Problem(statusCode: StatusCodes.Status404NotFound, title: "No account profile exists yet."),
            _ => PlatformFeeResults.Unavailable(this, SuspendedAccountEnforcementMiddleware.UnavailableTitle),
        };
    }
}
