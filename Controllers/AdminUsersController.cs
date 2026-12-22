using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 user directory (read-only): search by name or email, filter by stored role and account status, paged.
/// The caller is identified by the validated access token alone and must have the stored role Admin (403
/// otherwise). No role, identity or user record can be changed here.
/// </summary>
[ApiController]
[Route("api/admin/users")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminUsersController : ControllerBase
{
    private readonly AdminUserDirectoryService _users;
    private readonly ILogger<AdminUsersController> _logger;

    public AdminUsersController(AdminUserDirectoryService users, ILogger<AdminUsersController> logger)
    {
        _users = users;
        _logger = logger;
    }

    /// <summary><c>role</c>: User, Dietitian, ClinicAdmin or Admin. <c>status</c>: Active, DeletionRequested or Suspended (Suspended takes precedence). <c>pageSize</c>: 1 to 100 (25).</summary>
    [HttpGet]
    [ProducesResponseType<AdminUserListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> List(
        [FromQuery] string? search,
        [FromQuery] string? role,
        [FromQuery] string? status,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        try
        {
            return PlatformFeeResults.ToAction(
                this,
                await _users.ListAsync(userId, search, role, status, page, pageSize, cancellationToken));
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "The admin user list could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, AdminUserDirectoryService.Messages.Unavailable);
        }
    }
}
