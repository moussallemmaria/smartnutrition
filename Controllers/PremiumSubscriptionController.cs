using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Payments;

namespace SmartNutrition.Controllers;

public sealed record SubscriptionCheckoutRequest(string? Method);

public sealed record SubscriptionAdminRequest(string? Reason);

/// <summary>
/// What grant and cancel return: the resulting plan state only. The full audit entry (action, before, after,
/// reason) is stored server-side in AdminAuditLog and is not echoed back.
/// </summary>
public sealed record SubscriptionAdminChangeResponse(string Status, DateOnly? EndDate);

/// <summary>
/// FR-083 (proposed): Premium purchase, renewal, cancellation and history for the signed-in user. The user is
/// taken only from the validated access token. Payments are simulated (FR-069 provider). Premium is activated
/// only when the provider confirms the payment; the app's return just asks the backend to check.
/// </summary>
[ApiController]
[Route("api/account/subscription")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class PremiumSubscriptionController : ControllerBase
{
    private readonly SubscriptionOperations _operations;
    private readonly ILogger<PremiumSubscriptionController> _logger;

    public PremiumSubscriptionController(SubscriptionOperations operations, ILogger<PremiumSubscriptionController> logger)
    {
        _operations = operations;
        _logger = logger;
    }

    /// <summary>Plan status, end date, renewal state, price and the Paid/Granted period history.</summary>
    [HttpGet("premium")]
    public Task<IActionResult> Overview(CancellationToken cancellationToken) =>
        RunAsync(userId => _operations.OverviewAsync(userId, cancellationToken), Ok);

    /// <summary>Opens a USD 25 simulated checkout: a new subscription, or a renewal inside the 7-day window.</summary>
    [HttpPost("checkout")]
    public Task<IActionResult> Checkout([FromBody] SubscriptionCheckoutRequest? request, CancellationToken cancellationToken) =>
        RunResultAsync(userId => _operations.CheckoutAsync(userId, request?.Method?.Trim() ?? string.Empty, cancellationToken));

    /// <summary>Renewal: the same checkout, accepted only inside the 7-day window before the end date.</summary>
    [HttpPost("renew")]
    public Task<IActionResult> Renew([FromBody] SubscriptionCheckoutRequest? request, CancellationToken cancellationToken) =>
        RunResultAsync(userId => _operations.CheckoutAsync(userId, request?.Method?.Trim() ?? string.Empty, cancellationToken));

    /// <summary>Asks the provider about one of the caller's checkouts; never activates on the client's word.</summary>
    [HttpPost("checkout/{paymentId:guid}/confirm")]
    public Task<IActionResult> Confirm(Guid paymentId, CancellationToken cancellationToken) =>
        RunResultAsync(userId => _operations.ConfirmAsync(userId, paymentId, cancellationToken));

    /// <summary>Stops renewal; Premium continues until the end date.</summary>
    [HttpPost("cancel")]
    public Task<IActionResult> Cancel(CancellationToken cancellationToken) =>
        RunResultAsync(userId => _operations.CancelRenewalAsync(userId, cancellationToken));

    [HttpPost("undo-cancel")]
    public Task<IActionResult> UndoCancel(CancellationToken cancellationToken) =>
        RunResultAsync(userId => _operations.UndoCancellationAsync(userId, cancellationToken));

    private Task<IActionResult> RunResultAsync<T>(Func<Guid, Task<SubscriptionResult<T>>> action) =>
        RunAsync(action, result => SubscriptionResults.ToAction(this, result));

    private async Task<IActionResult> RunAsync<T>(Func<Guid, Task<T>> action, Func<T, IActionResult> map)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        if (!_operations.IsAvailable)
        {
            return SubscriptionResults.Unavailable(this);
        }

        try
        {
            return map(await action(userId));
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Subscription request could not use the trusted database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return SubscriptionResults.Unavailable(this);
        }
        catch (PaymentProviderUnavailableException)
        {
            // NFR-008 / BR-063: nothing was committed, so the user can simply try again.
            _logger.LogWarning("Subscription request could not reach the payment provider.");
            return SubscriptionResults.PaymentProviderUnavailable(this);
        }
    }
}

/// <summary>
/// FR-083 (proposed): platform administrators grant one month of Premium or cancel it immediately. A reason is
/// mandatory, the stored role must be Admin, an administrator cannot act on their own account, and each change
/// is audited in the same transaction.
/// </summary>
[ApiController]
[Route("api/admin/users/{userId:guid}/subscription")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminSubscriptionController : ControllerBase
{
    private readonly SubscriptionOperations _operations;
    private readonly ILogger<AdminSubscriptionController> _logger;

    public AdminSubscriptionController(SubscriptionOperations operations, ILogger<AdminSubscriptionController> logger)
    {
        _operations = operations;
        _logger = logger;
    }

    /// <summary>Read only: the user's plan, dates, renewal state and Paid/Granted history. Platform administrators only.</summary>
    [HttpGet]
    public Task<IActionResult> View(Guid userId, CancellationToken cancellationToken) =>
        ChangeAsync(actor => _operations.AdminViewAsync(actor, userId, cancellationToken));

    /// <summary>One month of Premium (D7). Returns the new end date.</summary>
    [HttpPost("grant")]
    public Task<IActionResult> Grant(Guid userId, [FromBody] SubscriptionAdminRequest? request, CancellationToken cancellationToken) =>
        ChangeAsync(async actor => Minimal(
            await _operations.AdminGrantAsync(actor, userId, request?.Reason, cancellationToken),
            change => new SubscriptionAdminChangeResponse("Active", change.EndDate)));

    /// <summary>Ends Premium now, without a refund (C4). The old end date no longer applies, so none is returned.</summary>
    [HttpPost("cancel")]
    public Task<IActionResult> Cancel(Guid userId, [FromBody] SubscriptionAdminRequest? request, CancellationToken cancellationToken) =>
        ChangeAsync(async actor => Minimal(
            await _operations.AdminCancelAsync(actor, userId, request?.Reason, cancellationToken),
            _ => new SubscriptionAdminChangeResponse("Cancelled", null)));

    private static SubscriptionResult<SubscriptionAdminChangeResponse> Minimal(
        SubscriptionResult<SubscriptionAdminChange> result,
        Func<SubscriptionAdminChange, SubscriptionAdminChangeResponse> shape) =>
        result.Outcome == SubscriptionOutcome.Ok
            ? SubscriptionResult<SubscriptionAdminChangeResponse>.Ok(shape(result.Value!))
            : new SubscriptionResult<SubscriptionAdminChangeResponse>(result.Outcome, null, result.Code);

    private async Task<IActionResult> ChangeAsync<T>(Func<AdminActor, Task<SubscriptionResult<T>>> action)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        if (!_operations.IsAvailable)
        {
            return SubscriptionResults.Unavailable(this);
        }

        try
        {
            return SubscriptionResults.ToAction(this, await action(actor));
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Admin subscription change could not use the trusted database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return SubscriptionResults.Unavailable(this);
        }
    }
}

public static class SubscriptionResults
{
    public static IActionResult ToAction<T>(ControllerBase controller, SubscriptionResult<T> result) => result.Outcome switch
    {
        SubscriptionOutcome.Ok => controller.Ok(result.Value),
        SubscriptionOutcome.NotFound => controller.Problem(statusCode: StatusCodes.Status404NotFound, title: result.Code),
        SubscriptionOutcome.NotEligible or SubscriptionOutcome.Forbidden =>
            controller.Problem(statusCode: StatusCodes.Status403Forbidden, title: result.Code),
        SubscriptionOutcome.Invalid => controller.Problem(statusCode: StatusCodes.Status400BadRequest, title: result.Code),
        _ => controller.Problem(statusCode: StatusCodes.Status409Conflict, title: result.Code)
    };

    public static IActionResult PaymentProviderUnavailable(ControllerBase controller)
    {
        controller.Response.Headers.RetryAfter = "30";
        return controller.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "The payment service can't be reached right now. Nothing was changed. Try again in a moment.");
    }

    public static IActionResult Unavailable(ControllerBase controller) =>
        controller.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Subscriptions are temporarily unavailable.");
}
