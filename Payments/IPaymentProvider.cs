namespace SmartNutrition.Payments;

/// <summary>
/// FR-069 payment provider (BR-055 to BR-063). Payment details are entered only on the provider's own
/// page, so no method here takes card numbers, security codes, wallet PINs or wallet logins (BR-061).
/// <para>
/// Only <see cref="GetStatusAsync"/> is authoritative (BR-057). A callback is a signed hint that a
/// status check is worth doing; it never confirms a payment by itself.
/// </para>
/// Background work (Phase 3) finds the provider from <c>Payments.Provider</c> and works from the
/// provider reference only, never from <c>UserID</c> or the Users row (FR-004 may have cleared them).
/// </summary>
public interface IPaymentProvider
{
    /// <summary>Stored in <c>Payments.Provider</c> (at most 30 characters).</summary>
    string Name { get; }

    /// <summary>True for a provider that moves no money; its payments carry <see cref="PaymentLabels.TestPayment"/>.</summary>
    bool IsTest { get; }

    IReadOnlyList<string> SupportedMethods { get; }

    /// <summary>
    /// Opens a checkout for one attempt. The provider issues the reference. <paramref name="request"/>
    /// carries the hold deadline as the expiry; the provider never extends it.
    /// </summary>
    /// <exception cref="PaymentProviderUnavailableException">The provider cannot be reached (BR-063).</exception>
    Task<ProviderCheckout> CreateCheckoutAsync(ProviderCheckoutRequest request, CancellationToken cancellationToken);

    /// <summary>The provider's own record of the payment. The only proof of payment.</summary>
    /// <exception cref="PaymentProviderUnavailableException">The provider cannot be reached (BR-063).</exception>
    Task<ProviderPaymentStatus> GetStatusAsync(string providerReference, CancellationToken cancellationToken);

    /// <summary>Checks a callback's signature and age and reads its hint. Never a payment result.</summary>
    ProviderCallbackReadResult ReadCallback(ProviderCallbackEnvelope envelope);

    /// <summary>
    /// The page address of a checkout that is still open, so an interrupted attempt can be resumed
    /// without opening a second one. Null when the checkout is closed, expired or unknown.
    /// </summary>
    Task<string?> GetCheckoutPathAsync(string providerReference, CancellationToken cancellationToken);

    /// <summary>Closes an unpaid checkout (for example when the user switches method). False if it was not open.</summary>
    Task<bool> CancelCheckoutAsync(string providerReference, CancellationToken cancellationToken);

    /// <summary>Voids or refunds a paid checkout (BR-060). Repeating a completed reversal returns the same result.</summary>
    Task<ProviderReversalResult> ReverseAsync(ProviderReversalRequest request, CancellationToken cancellationToken);
}

/// <summary>What the provider says about a payment.</summary>
public enum ProviderPaymentState
{
    /// <summary>Checkout open, not paid yet.</summary>
    Pending,
    Paid,
    Declined,
    /// <summary>The user cancelled on the provider page, or the merchant closed the checkout.</summary>
    Cancelled,
    /// <summary>The checkout expired unpaid.</summary>
    Expired,
    /// <summary>A paid payment was voided or refunded.</summary>
    Reversed,
    /// <summary>The provider has no record of this reference (for the simulator: an earlier API start).</summary>
    RecordLost,
}

public enum ProviderReversalOutcome
{
    Reversed,
    Failed,
    NotSupported,
    RecordLost,
}

public enum ProviderCallbackReadStatus
{
    Valid,
    Malformed,
    InvalidSignature,
    Stale,
}

/// <param name="PaymentId">Our Payments.PaymentID for the attempt (metadata only).</param>
/// <param name="ExpiresAt">The appointment's hold deadline (FR-068). The checkout never outlives it.</param>
public sealed record ProviderCheckoutRequest(
    Guid PaymentId,
    decimal Amount,
    string Currency,
    string Method,
    DateTimeOffset ExpiresAt);

/// <param name="CheckoutPath">Relative address of the provider page, including its one-attempt token.</param>
public sealed record ProviderCheckout(
    string ProviderReference,
    string CheckoutPath,
    DateTimeOffset ExpiresAt);

/// <param name="Amount">What the provider holds as charged (Paid or Reversed), for the amount check.</param>
public sealed record ProviderPaymentStatus(
    ProviderPaymentState State,
    decimal? Amount,
    string? Currency,
    string? TransactionId,
    DateTimeOffset? PaidAt);

public sealed record ProviderCallbackEnvelope(
    IReadOnlyDictionary<string, string> Headers,
    string Body);

/// <summary>A verified callback's content. A hint only: the claimed state must be checked with GetStatusAsync.</summary>
public sealed record ProviderCallbackHint(
    string EventId,
    string ProviderReference,
    string ClaimedState,
    DateTimeOffset SentAt);

public sealed record ProviderCallbackReadResult(
    ProviderCallbackReadStatus Status,
    ProviderCallbackHint? Hint)
{
    public static ProviderCallbackReadResult Rejected(ProviderCallbackReadStatus status) => new(status, null);
}

public sealed record ProviderReversalRequest(
    string ProviderReference,
    decimal Amount,
    string Currency);

/// <param name="Label">For the simulator always <see cref="PaymentLabels.SimulatedReversal"/>.</param>
/// <param name="FailureCode">Short code when the reversal did not happen (never shown with secrets).</param>
public sealed record ProviderReversalResult(
    ProviderReversalOutcome Outcome,
    string? ReversalReference,
    string? Label,
    string? FailureCode);

/// <summary>The provider could not be reached or refused service. Nothing about the payment is known (BR-063).</summary>
public sealed class PaymentProviderUnavailableException(string message) : Exception(message);
