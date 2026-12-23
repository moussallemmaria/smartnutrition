using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Payments;
using SmartNutrition.Payments;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-070 payment records and confirmations. The caller is always the signed-in account from the access
/// token; what they may see is decided by <see cref="PaymentHistoryService"/> from their stored role. A
/// payment outside their view gets the same 404 as one that does not exist.
/// </summary>
[ApiController]
[Route("api/account/payments")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class PaymentHistoryController : ControllerBase
{
    private readonly PaymentHistoryService _history;
    private readonly ILogger<PaymentHistoryController> _logger;

    public PaymentHistoryController(PaymentHistoryService history, ILogger<PaymentHistoryController> logger)
    {
        _history = history;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<PaymentHistoryPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List([FromQuery] int? offset, [FromQuery] int? limit, CancellationToken cancellationToken) =>
        RunAsync(userId => _history.ListAsync(userId, offset, limit, cancellationToken));

    [HttpGet("{paymentId:guid}")]
    [ProducesResponseType<PaymentDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(Guid paymentId, CancellationToken cancellationToken) =>
        RunAsync(userId => _history.GetAsync(userId, paymentId, cancellationToken));

    [HttpGet("{paymentId:guid}/receipt")]
    [ProducesResponseType<PaymentReceiptResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Receipt(Guid paymentId, CancellationToken cancellationToken) =>
        RunAsync(userId => _history.GetReceiptAsync(userId, paymentId, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(Func<Guid, Task<PaymentHistoryResult<T>>> action)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        PaymentHistoryResult<T> result;
        try
        {
            result = await action(userId);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Payment records could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Unavailable();
        }

        return result.Outcome switch
        {
            PaymentHistoryOutcome.Ok => Ok(result.Value),
            PaymentHistoryOutcome.Forbidden => Problem(statusCode: StatusCodes.Status403Forbidden, title: result.Message),
            PaymentHistoryOutcome.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: result.Message),
            PaymentHistoryOutcome.NoReceipt => Problem(statusCode: StatusCodes.Status409Conflict, title: result.Message),
            _ => Unavailable(),
        };
    }

    private ObjectResult Unavailable()
    {
        Response.Headers.RetryAfter = PaymentAttemptsController.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: PaymentHistoryService.Messages.Unavailable);
    }
}
