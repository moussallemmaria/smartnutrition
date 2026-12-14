namespace SmartNutrition.Payments;

/// <summary>
/// FR-069 (BR-055) server configuration, section "Payments". Read once at startup and validated by
/// <see cref="PaymentMethodPlan.Resolve"/>; nothing a client sends can change it.
/// <code>
/// "Payments": {
///   "Methods": { "Card": "Simulated", "Whish": "Simulated", "OMT": "Simulated" },
///   "Simulated": { "LatePaymentWindowEnabled": false, "ForceReversalFailure": false }
/// }
/// </code>
/// A method that is missing or "Disabled" is never offered. Phase A knows only "Simulated", and the
/// simulator is refused outside the verified Fr060Isolated environment.
/// </summary>
public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    /// <summary>Payment method (Card, Whish, OMT) to provider name (Simulated or Disabled).</summary>
    public Dictionary<string, string> Methods { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public SimulatedPaymentOptions Simulated { get; set; } = new();

    /// <summary>FR-069 Phase 5 background schedule ("Payments:Background"). Safe defaults; no settings file needs it.</summary>
    public PaymentBackgroundOptions Background { get; set; } = new();
}

/// <summary>
/// FR-069 Phase 5. How often the background payment work runs and how much it takes per run. It runs inside the
/// FR-068 hold sweeper's one-minute cycle, after the sweep, so an interval below one minute has no effect.
/// Out-of-range values are clamped by <see cref="Normalized"/>, never rejected, so a bad value cannot stop startup.
/// </summary>
public sealed class PaymentBackgroundOptions
{
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaximumVerificationInterval = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MaximumReversalInterval = TimeSpan.FromMinutes(60);
    public const int MaximumVerificationBatchSize = 200;
    public const int MaximumReversalBatchSize = 100;

    /// <summary>Pending attempts that are past expiry or quiet for 60 s are checked with their provider.</summary>
    public TimeSpan VerificationInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>RefundPending deposits (without RecordLostAt) get another reversal attempt.</summary>
    public TimeSpan ReversalInterval { get; set; } = TimeSpan.FromMinutes(5);

    public int VerificationBatchSize { get; set; } = 25;

    public int ReversalBatchSize { get; set; } = 10;

    public PaymentBackgroundOptions Normalized() => new()
    {
        VerificationInterval = Clamp(VerificationInterval, MinimumInterval, MaximumVerificationInterval),
        ReversalInterval = Clamp(ReversalInterval, MinimumInterval, MaximumReversalInterval),
        VerificationBatchSize = Math.Clamp(VerificationBatchSize, 1, MaximumVerificationBatchSize),
        ReversalBatchSize = Math.Clamp(ReversalBatchSize, 1, MaximumReversalBatchSize),
    };

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) =>
        value < min ? min : value > max ? max : value;
}

/// <summary>Test switches of the simulated provider. Both are refused outside Fr060Isolated.</summary>
public sealed class SimulatedPaymentOptions
{
    /// <summary>
    /// Lets the simulated payment page accept payment for <see cref="SimulatedPaymentProvider.LatePaymentWindow"/>
    /// after the checkout expired, so the BR-060 late-payment path can be tested on a phone.
    /// </summary>
    public bool LatePaymentWindowEnabled { get; set; }

    /// <summary>Makes every simulated reversal fail, so the "stays RefundPending" path can be tested.</summary>
    public bool ForceReversalFailure { get; set; }
}

/// <summary>Provider names stored in <c>Payments.Provider</c> and used in configuration.</summary>
public static class PaymentProviderNames
{
    public const string Simulated = "Simulated";
    public const string Disabled = "Disabled";
}

/// <summary>BR-062 user-facing labels. The en dash is part of the approved wording.</summary>
public static class PaymentLabels
{
    public const string TestPayment = "Test payment – no money moved";
    public const string SimulatedReversal = "Simulated reversal – no real refund";
}
