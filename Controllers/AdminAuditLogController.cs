using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 Part 13: read-only System Administrator view of the permanent admin audit log (BR-114). GET only; there is
/// no endpoint that creates, edits or deletes an entry. The caller is identified by the validated access token alone and
/// must be an active System Administrator (403 otherwise). Stored before/after values are never returned; each entry
/// lists only the names of the fields it recorded.
/// </summary>
[ApiController]
[Route("api/admin/audit-log")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminAuditLogController : ControllerBase
{
    private readonly AdminAuditLogQueryService _audit;
    private readonly ILogger<AdminAuditLogController> _logger;

    public AdminAuditLogController(AdminAuditLogQueryService audit, ILogger<AdminAuditLogController> logger)
    {
        _audit = audit;
        _logger = logger;
    }

    /// <summary>
    /// Newest first. <c>action</c>: exact action name. <c>resourceType</c>: User, Clinic, Food, Meal, Restaurant,
    /// RestaurantDish or PlatformSetting. <c>resourceId</c>: exact. <c>actorUserId</c>: administrator id.
    /// <c>from</c>/<c>to</c>: UTC days (yyyy-MM-dd, inclusive, up to 366 days). <c>pageSize</c>: 1 to 100 (25).
    /// </summary>
    [HttpGet]
    [ProducesResponseType<AdminAuditLogResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> List(
        [FromQuery] string? action,
        [FromQuery] string? resourceType,
        [FromQuery] string? resourceId,
        [FromQuery] Guid? actorUserId,
        [FromQuery] string? from,
        [FromQuery] string? to,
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
            var filter = new AdminAuditLogFilter(action, resourceType, resourceId, actorUserId, from, to, page, pageSize);
            return PlatformFeeResults.ToAction(this, await _audit.ListAsync(userId, filter, cancellationToken));
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "The admin audit log could not be listed: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, AdminAuditLogQueryService.Messages.Unavailable);
        }
    }
}
