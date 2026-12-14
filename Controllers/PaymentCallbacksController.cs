using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartNutrition.Payments;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-069 provider callbacks. Anonymous, but every callback is size-limited, rate-limited and read by the
/// provider (signature, timestamp, format) before anything else. A valid callback only triggers the backend's
/// own status check with the provider (BR-057); processed event IDs are replay-protected. When that check cannot
/// reach the provider, nothing is recorded and the answer is 503 with Retry-After, so a later delivery of the
/// same event is verified again.
/// </summary>
[ApiController]
[Route("api/payments/callbacks/{provider}")]
[AllowAnonymous]
[EnableRateLimiting(PaymentRateLimits.Callback)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class PaymentCallbacksController : ControllerBase
{
    public const int MaxBodyBytes = SimulatedPaymentProvider.MaxCallbackBodyLength;
    public const int RetryAfterSeconds = 30;

    private readonly DepositPaymentService _payments;

    public PaymentCallbacksController(DepositPaymentService payments)
    {
        _payments = payments;
    }

    [HttpPost]
    [PaymentBodyLimit(MaxBodyBytes)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Receive(string provider, CancellationToken cancellationToken)
    {
        var body = await ReadBodyAsync(cancellationToken);
        if (body is null)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        // Only the provider's own X- headers are passed on; cookies and authorization headers never are.
        var headers = Request.Headers
            .Where(pair => pair.Key.StartsWith("X-", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.OrdinalIgnoreCase);

        var outcome = await _payments.HandleCallbackAsync(provider, new ProviderCallbackEnvelope(headers, body), cancellationToken);
        switch (outcome)
        {
            case DepositCallbackOutcome.ProviderUnknown:
                return Problem(statusCode: StatusCodes.Status404NotFound, title: "Unknown payment provider.");
            case DepositCallbackOutcome.Rejected:
                return Problem(statusCode: StatusCodes.Status400BadRequest, title: "The callback was rejected.");
            case DepositCallbackOutcome.RetryLater:
                Response.Headers.RetryAfter = RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "The callback could not be verified yet. Retry later.");
            default:
                // Applied, NoChange, Replay, Unverified and PaymentNotFound: the same empty answer, nothing to learn.
                return NoContent();
        }
    }

    /// <summary>The raw body, or null when it is longer than the limit (also without a Content-Length).</summary>
    private async Task<string?> ReadBodyAsync(CancellationToken cancellationToken)
    {
        var buffer = new char[MaxBodyBytes + 1];
        using var reader = new StreamReader(Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(read, buffer.Length - read), cancellationToken);
            if (count == 0)
            {
                break;
            }

            read += count;
        }

        return read > MaxBodyBytes ? null : new string(buffer, 0, read);
    }
}
