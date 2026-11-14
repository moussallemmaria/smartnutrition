using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Billing;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

// FR-018 to FR-026. The caller's plan (Free unless an active subscription says
// otherwise) and what it includes. There is no purchase endpoint: the SRS does not
// define how Premium is bought, so subscriptions are created by an admin for now.
[ApiController]
[Route("api/account/subscription")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class SubscriptionController : ControllerBase
{
    private readonly SubscriptionService _subscriptions;
    private readonly ILogger<SubscriptionController> _logger;

    public SubscriptionController(SubscriptionService subscriptions, ILogger<SubscriptionController> logger)
    {
        _subscriptions = subscriptions;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<SubscriptionStatusResponse>(StatusCodes.Status200OK)]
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
            var status = await _subscriptions.GetAsync(userId, cancellationToken);
            return status is null
                ? Problem(statusCode: StatusCodes.Status403Forbidden, title: "Subscriptions are for user accounts.")
                : Ok(status);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Subscription request could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Your plan details are temporarily unavailable.");
        }
    }
}
