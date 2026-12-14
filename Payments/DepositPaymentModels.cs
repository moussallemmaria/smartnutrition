namespace SmartNutrition.Payments;

/// <summary>
/// FR-069 view of one deposit payment attempt. Carries no card, wallet or provider secret data (BR-061).
/// <see cref="CheckoutPath"/> is set only when an attempt is started or resumed.
/// </summary>
public sealed record DepositAttemptView(
    Guid PaymentId,
    Guid AppointmentId,
    string Method,
    string? Provider,
    string Status,
    string? StatusReason,
    decimal Amount,
    string Currency,
    DateTime? AttemptExpiresAt,
    string? CheckoutPath,
    bool IsTest,
    string? TestLabel,
    string AppointmentStatus,
    bool RecordLost,
    string? ReversalLabel,
    string? Notice,
    int OtherPaymentsBeingReturned = 0);

/// <summary>What happened to a provider callback. Never a payment result by itself (BR-057).</summary>
public enum DepositCallbackOutcome
{
    /// <summary>No provider with that name is enabled here.</summary>
    ProviderUnknown,
    /// <summary>Bad signature, too old or malformed. Nothing recorded.</summary>
    Rejected,
    /// <summary>This provider event was already handled. Nothing done.</summary>
    Replay,
    /// <summary>Signed, but no deposit attempt has that reference.</summary>
    PaymentNotFound,
    /// <summary>The provider's own status did not confirm the hint.</summary>
    Unverified,
    /// <summary>
    /// The provider could not be reached to verify. Nothing is recorded, so the event ID is not used up and a
    /// later delivery is verified again (HTTP 503 with Retry-After).
    /// </summary>
    RetryLater,
    /// <summary>The provider's status was already recorded.</summary>
    NoChange,
    /// <summary>The provider's own status changed the payment.</summary>
    Applied,
}

/// <summary>What a submission on the simulated checkout page led to. Never a payment result (BR-057).</summary>
public enum SimulatedSubmissionOutcome
{
    /// <summary>Unknown reference, wrong token or simulator disabled: one answer for all of them.</summary>
    NotFound,
    /// <summary>The checkout no longer accepts a choice (already used, closed or expired).</summary>
    Closed,
    /// <summary>The choice was passed to the simulator; SmartNutrition checks the result itself.</summary>
    Submitted,
}

/// <summary>User-facing FR-069 wording (BR-060, BR-062, BR-063).</summary>
public static class DepositPaymentMessages
{
    public const string PaymentsUnavailable =
        "Online payment isn't available in this version of SmartNutrition.";
    public const string MethodUnavailable = "That payment method is not available.";
    public const string TrustedUnavailable = "Payments are temporarily unavailable. Try again in a moment.";
    public const string ProviderUnavailable =
        "The payment service is not responding. Try again in a moment; your reservation is kept until it expires.";
    public const string NotFound = "That appointment was not found.";
    public const string AttemptNotFound = "That payment attempt was not found.";
    public const string NotAwaitingDeposit = "That appointment is not awaiting a deposit.";
    public const string AlreadyConfirmed = "This appointment is already confirmed.";
    public const string AttemptLimitReached =
        "This appointment has reached the limit of 10 payment attempts. Book the time again.";
    public const string PreviousAttemptStillOpen =
        "Your previous payment attempt is still being processed. Try again in a moment.";
    public const string InvalidDeposit = "A positive deposit amount is required.";
    public const string LatePayment =
        "Your payment arrived after the reservation expired. The appointment was not confirmed. Your test payment is being returned.";
    public const string DuplicatePayment =
        "This appointment was already paid. The extra test payment is being returned.";
    public const string CancelledAppointmentPayment =
        "This appointment was cancelled before the payment arrived. Your test payment is being returned.";
    public const string AmountMismatchPayment =
        "The payment did not match the required deposit. Your test payment is being returned.";
    public const string Returned = "The test payment was returned.";
    public const string RecordLost =
        "Your test payment is waiting for a manual check. No refund has been confirmed yet.";
    public const string Failed = "The payment did not go through. You can try again while the reservation is held.";
    public const string NoAttempt = "This appointment has no payment attempt.";
    public const string CheckoutSubmitted =
        "Your choice was sent. Return to SmartNutrition to see your payment status. Payment is confirmed only after SmartNutrition checks it.";
    public const string CheckoutClosed =
        "This checkout no longer accepts a choice. Return to SmartNutrition to see your payment status.";
    public const string TestDepositsDisabled =
        "Test deposits are disabled while simulated online payment is enabled.";
}
