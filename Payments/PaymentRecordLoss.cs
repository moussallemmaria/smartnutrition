using System.Linq.Expressions;
using SmartNutrition.Data;

namespace SmartNutrition.Payments;

/// <summary>
/// FR-069 approved option (b): a RefundPending payment whose simulator record was permanently lost.
/// The payment stays RefundPending with its original StatusReason, no reversal is claimed, RecordLostAt
/// records when the loss was found, and automatic reversal retries skip it so it waits for manual
/// reconciliation. Uses only the payment row and the provider, never UserID or the Users row.
/// The database enforces the same rules (Scripts/ApplyPaymentRecordLost.sql).
/// </summary>
public static class PaymentRecordLoss
{
    /// <summary>
    /// Deposits the background reversal retry may still try: RefundPending with no recorded loss.
    /// Usable in an EF query.
    /// </summary>
    public static readonly Expression<Func<Payment, bool>> AwaitingAutomaticReversal = payment =>
        payment.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit
        && payment.Status == DomainRules.PaymentStatuses.RefundPending
        && payment.RecordLostAt == null;

    private static readonly Func<Payment, bool> AwaitingCompiled = AwaitingAutomaticReversal.Compile();

    public static bool IsAwaitingAutomaticReversal(Payment payment) => AwaitingCompiled(payment);

    /// <summary>
    /// Records a permanent loss after a reversal attempt answered <see cref="ProviderReversalOutcome.RecordLost"/>.
    /// Applies only to a RefundPending deposit of a test (simulated) provider that is the payment's own
    /// provider: for a real provider a missing record can be temporary, so it keeps being retried.
    /// Never changes Status, StatusReason or ReversalReference. Returns false and changes nothing otherwise.
    /// </summary>
    public static bool TryMark(Payment payment, IPaymentProvider provider, ProviderReversalResult result, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(result);

        if (result.Outcome != ProviderReversalOutcome.RecordLost
            || !provider.IsTest
            || !string.Equals(payment.Provider, provider.Name, StringComparison.Ordinal)
            || !IsAwaitingAutomaticReversal(payment))
        {
            return false;
        }

        payment.RecordLostAt = nowUtc;
        payment.UpdatedAt = nowUtc;
        payment.ReversalAttempts++;
        return true;
    }
}
