using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using SmartNutrition.Models.Account;

namespace SmartNutrition.Controllers;

// FR-004. Requests and cancellations belong to the validated token subject.
// Permanent deletion is a separate server job and stays disabled unless configured.
// Uses plain [Authorize] like Profile/Sync/BodyAssessment. KnownApplicationUser is
// registered but not applied here until ConnectionStrings:UserConnection is live;
// applying it with UnconfiguredApplicationRoleReader would reject every caller.
// Regular-user-only rules stay in DeletionService (NotRegularUser → 403).
[ApiController]
[Route("api/account/deletion")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AccountDeletionController : ControllerBase
{
    private readonly DeletionService _deletion;
    private readonly TimeProvider _clock;
    private readonly ILogger<AccountDeletionController> _logger;

    public AccountDeletionController(
        DeletionService deletion,
        TimeProvider clock,
        ILogger<AccountDeletionController> logger)
    {
        _deletion = deletion;
        _clock = clock;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<DeletionStatusResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Get(CancellationToken cancellationToken) =>
        RunAsync(userId => _deletion.GetActiveAsync(userId, cancellationToken), recentSignIn: false, create: false, asStatus: true);

    [HttpPost]
    [ProducesResponseType<DeletionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<DeletionResponse>(StatusCodes.Status201Created)]
    public Task<IActionResult> RequestDeletion(CancellationToken cancellationToken) =>
        RunAsync(userId => _deletion.RequestAsync(userId, cancellationToken), recentSignIn: true, create: true, asStatus: false);

    [HttpPost("cancel")]
    [ProducesResponseType<DeletionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Cancel(CancellationToken cancellationToken) =>
        RunAsync(userId => _deletion.CancelAsync(userId, cancellationToken), recentSignIn: false, create: false, asStatus: false);

    private async Task<IActionResult> RunAsync(
        Func<Guid, Task<DeletionResult>> action,
        bool recentSignIn,
        bool create,
        bool asStatus)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        if (recentSignIn)
        {
            var issuedAt = RecentSignIn.ReadIssuedAt(Request.Headers.Authorization.ToString());
            if (!DeletionPolicy.IsRecentSignIn(issuedAt, _clock.GetUtcNow()))
            {
                return Problem(
                    statusCode: StatusCodes.Status401Unauthorized,
                    title: "Sign in again to confirm account deletion.");
            }
        }

        DeletionResult result;
        try
        {
            result = await action(userId);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Deletion request could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Account deletion is temporarily unavailable.");
        }

        return result.Outcome switch
        {
            DeletionOutcome.Success when asStatus => Ok(new DeletionStatusResponse { Active = result.Value }),
            DeletionOutcome.Success when create && result.Value is { AlreadyRequested: false } =>
                StatusCode(StatusCodes.Status201Created, result.Value),
            DeletionOutcome.Success => Ok(result.Value),
            DeletionOutcome.AccountMissing => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Save your profile before requesting deletion."),
            DeletionOutcome.NotCancellable => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "This deletion request can no longer be cancelled."),
            _ => Problem(statusCode: StatusCodes.Status403Forbidden, title: "Account deletion is for user accounts.")
        };
    }
}
