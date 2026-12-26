using Microsoft.EntityFrameworkCore;
using SmartNutrition.Admin;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Payments;

namespace SmartNutrition.Billing;

// FR-083 (proposed): runs SubscriptionManagementService inside one trusted backend transaction per request
// (payment and subscription writes require the trusted login), and commits only on success. Admin changes
// and their audit entries commit together. Payments use the FR-069 simulated provider; no real money.

/// <summary>Which payment provider serves a method, or recorded a payment.</summary>
public interface ISubscriptionProviderSource
{
    IPaymentProvider? ProviderFor(string method);

    IPaymentProvider? ProviderNamed(string? providerName);
}

public sealed class CatalogSubscriptionProviderSource : ISubscriptionProviderSource
{
    private readonly PaymentMethodCatalog _catalog;

    public CatalogSubscriptionProviderSource(PaymentMethodCatalog catalog) => _catalog = catalog;

    public IPaymentProvider? ProviderFor(string method) => _catalog.ProviderFor(method);

    public IPaymentProvider? ProviderNamed(string? providerName) => _catalog.ProviderNamed(providerName);
}

public sealed record SubscriptionOverview(
    string Status,
    DateOnly? EndDate,
    bool RenewalCancelled,
    bool CanRenew,
    decimal Price,
    string Currency,
    IReadOnlyList<SubscriptionPeriodView> Periods);

public sealed class SubscriptionOperations
{
    private readonly ITrustedDatabase _trusted;
    private readonly ISubscriptionProviderSource _providers;
    private readonly AdminAuditService _audit;
    private readonly TimeProvider _clock;
    private readonly SubscriptionManagementOptions _options;

    public SubscriptionOperations(
        ITrustedDatabase trusted,
        ISubscriptionProviderSource providers,
        AdminAuditService audit,
        TimeProvider clock,
        AdminAccountSuspensionGate? suspension = null)
    {
        _trusted = trusted;
        _providers = providers;
        _audit = audit;
        _clock = clock;
        // M3 / C6: the purchase refusal follows the existing FR-077 suspension switch (off by owner decision).
        _options = new SubscriptionManagementOptions { SuspensionEnforced = suspension?.Enabled == true };
    }

    /// <summary>
    /// FR-069 callback route: a verified callback for a subscription payment only triggers this check; the
    /// provider's own status decides. Returns true when the payment left Pending.
    /// </summary>
    public async Task<bool> ApplyProviderCheckAsync(Guid paymentId, IPaymentProvider provider, CancellationToken cancellationToken)
    {
        SubscriptionResult<SubscriptionConfirmation> result;
        await using (var scope = await _trusted.BeginAsync(cancellationToken))
        {
            result = await Service(provider).ConfirmAsync(scope.Db, paymentId, cancellationToken);
            if (result.Outcome != SubscriptionOutcome.Ok)
            {
                return false;
            }

            await scope.CommitAsync(cancellationToken);
        }

        if (!result.Value!.AlreadyApplied && IsRefundPending(result.Value.PaymentStatus))
        {
            await ReverseRefundAsync(paymentId, provider, cancellationToken);
        }

        return !result.Value.AlreadyApplied
            && !string.Equals(result.Value.PaymentStatus, DomainRules.PaymentStatuses.Pending, StringComparison.Ordinal);
    }

    /// <summary>
    /// D8 / FR-069: returns the money of a RefundPending subscription payment (amount mismatch or duplicate). The
    /// provider is called outside any transaction; the payment becomes Reversed only when the provider confirms
    /// with a reference, otherwise the attempt is counted and retried by the sweeper. Returns the payment status.
    /// </summary>
    public async Task<string?> ReverseRefundAsync(Guid paymentId, IPaymentProvider provider, CancellationToken cancellationToken)
    {
        Payment? current;
        await using (var read = await _trusted.BeginAsync(cancellationToken))
        {
            current = await read.Db.Payments.AsNoTracking().FirstOrDefaultAsync(
                p => p.PaymentID == paymentId && p.Purpose == DomainRules.PaymentPurposes.Subscription, cancellationToken);
        }

        if (current is null || !AwaitingReversal(current) || current.Provider != provider.Name)
        {
            return current?.Status;
        }

        ProviderReversalResult reversal;
        try
        {
            reversal = await provider.ReverseAsync(
                new ProviderReversalRequest(current.ProviderReference!, current.Amount, current.Currency), cancellationToken);
        }
        catch (PaymentProviderUnavailableException)
        {
            reversal = new ProviderReversalResult(ProviderReversalOutcome.Failed, null, null, "provider_unavailable");
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var payment = await scope.Db.Payments.FirstAsync(p => p.PaymentID == paymentId, cancellationToken);
        if (!AwaitingReversal(payment))
        {
            return payment.Status;
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        if (reversal.Outcome == ProviderReversalOutcome.Reversed && !string.IsNullOrWhiteSpace(reversal.ReversalReference))
        {
            payment.Status = DomainRules.PaymentStatuses.Reversed;
            payment.ReversalReference = reversal.ReversalReference;
        }

        // Never claimed as reversed without the provider's reference; kept RefundPending (still blocks deletion).
        payment.ReversalAttempts++;
        payment.UpdatedAt = now;
        await scope.Db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return payment.Status;
    }

    private static bool IsRefundPending(string? status) =>
        string.Equals(status, DomainRules.PaymentStatuses.RefundPending, StringComparison.Ordinal);

    private static bool AwaitingReversal(Payment payment) =>
        IsRefundPending(payment.Status) && payment.RecordLostAt is null && payment.ProviderReference is not null;

    public bool IsAvailable => _trusted.IsConfigured;

    public async Task<SubscriptionOverview> OverviewAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var today = UserLocalCalendar.Today(
            _clock.GetUtcNow(),
            await db.UserProfiles.Where(p => p.UserID == userId).Select(p => p.TimeZone).FirstOrDefaultAsync(cancellationToken));
        var active = await db.Subscriptions
            .Where(s => s.UserID == userId && s.Status == DomainRules.SubscriptionStatuses.Active && s.EndDate >= today)
            .OrderByDescending(s => s.EndDate)
            .FirstOrDefaultAsync(cancellationToken);
        var periods = await Service(null).HistoryAsync(db, userId, cancellationToken);
        return new SubscriptionOverview(
            active is null ? "Free" : "Premium",
            active?.EndDate,
            active?.UserCancelledAt is not null,
            active is not null && SubscriptionManagementService.InRenewalWindow(active.EndDate, today),
            DomainRules.SubscriptionPricing.PremiumMonthlyAmount,
            DomainRules.SubscriptionPricing.Currency,
            periods);
    }

    /// <summary>New purchase or renewal (the service decides from the current subscription and the 7-day window).</summary>
    public async Task<SubscriptionResult<SubscriptionCheckout>> CheckoutAsync(
        Guid userId, string method, CancellationToken cancellationToken)
    {
        var provider = _providers.ProviderFor(method);
        if (provider is null)
        {
            return SubscriptionResult<SubscriptionCheckout>.Fail(SubscriptionOutcome.Invalid, "unsupported_method");
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var result = await Service(provider).StartCheckoutAsync(scope.Db, userId, method, cancellationToken);
        if (result.Outcome == SubscriptionOutcome.Ok)
        {
            await scope.CommitAsync(cancellationToken);
        }

        return result;
    }

    /// <summary>Checks one of the caller's own checkouts with the provider (the app's return only triggers this).</summary>
    public async Task<SubscriptionResult<SubscriptionConfirmation>> ConfirmAsync(
        Guid userId, Guid paymentId, CancellationToken cancellationToken)
    {
        SubscriptionResult<SubscriptionConfirmation> result;
        IPaymentProvider? provider;
        await using (var scope = await _trusted.BeginAsync(cancellationToken))
        {
            var payment = await scope.Db.Payments.FirstOrDefaultAsync(
                p => p.PaymentID == paymentId && p.UserID == userId && p.Purpose == DomainRules.PaymentPurposes.Subscription,
                cancellationToken);
            provider = _providers.ProviderNamed(payment?.Provider);
            if (payment is null || provider is null)
            {
                return SubscriptionResult<SubscriptionConfirmation>.Fail(SubscriptionOutcome.NotFound, "payment_not_found");
            }

            result = await Service(provider).ConfirmAsync(scope.Db, paymentId, cancellationToken);
            if (result.Outcome != SubscriptionOutcome.Ok)
            {
                return result;
            }

            await scope.CommitAsync(cancellationToken);
        }

        if (!result.Value!.AlreadyApplied && IsRefundPending(result.Value.PaymentStatus))
        {
            var status = await ReverseRefundAsync(paymentId, provider, cancellationToken);
            return SubscriptionResult<SubscriptionConfirmation>.Ok(result.Value with { PaymentStatus = status ?? result.Value.PaymentStatus });
        }

        return result;
    }

    public Task<SubscriptionResult<DateOnly>> CancelRenewalAsync(Guid userId, CancellationToken cancellationToken) =>
        UserChangeAsync(userId, cancel: true, cancellationToken);

    public Task<SubscriptionResult<DateOnly>> UndoCancellationAsync(Guid userId, CancellationToken cancellationToken) =>
        UserChangeAsync(userId, cancel: false, cancellationToken);

    public Task<SubscriptionResult<SubscriptionAdminChange>> AdminGrantAsync(
        AdminActor actor, Guid userId, string? reason, CancellationToken cancellationToken) =>
        AdminChangeAsync(actor, userId, reason, grant: true, cancellationToken);

    public Task<SubscriptionResult<SubscriptionAdminChange>> AdminCancelAsync(
        AdminActor actor, Guid userId, string? reason, CancellationToken cancellationToken) =>
        AdminChangeAsync(actor, userId, reason, grant: false, cancellationToken);

    /// <summary>Read only: one regular user's subscription for a platform administrator. Never commits.</summary>
    public async Task<SubscriptionResult<AdminSubscriptionView>> AdminViewAsync(
        AdminActor actor, Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        return await Service(null).AdminViewAsync(scope.Db, actor.UserId, userId, cancellationToken);
    }

    /// <summary>Background: closes subscription checkouts past their 15 minutes. Returns how many were checked.</summary>
    public async Task<int> ExpireStaleCheckoutsAsync(CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return 0;
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        List<(Guid PaymentId, string? Provider)> due;
        await using (var read = await _trusted.BeginAsync(cancellationToken))
        {
            due = (await read.Db.Payments
                    .Where(p => p.Purpose == DomainRules.PaymentPurposes.Subscription
                        && p.Status == DomainRules.PaymentStatuses.Pending
                        && p.AttemptExpiresAt != null
                        && p.AttemptExpiresAt <= now)
                    .Select(p => new { p.PaymentID, p.Provider })
                    .ToListAsync(cancellationToken))
                .Select(p => (p.PaymentID, p.Provider))
                .ToList();
        }

        var checkedCount = 0;
        foreach (var (paymentId, providerName) in due)
        {
            var provider = _providers.ProviderNamed(providerName);
            if (provider is null)
            {
                continue;
            }

            // One transaction per payment, so one provider failure does not undo the others.
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            SubscriptionResult<SubscriptionConfirmation> result;
            try
            {
                result = await Service(provider).ConfirmAsync(scope.Db, paymentId, cancellationToken);
            }
            catch (PaymentProviderUnavailableException)
            {
                // NFR-008: nothing is changed; this payment stays Pending and the next sweep checks it again.
                continue;
            }

            if (result.Outcome == SubscriptionOutcome.Ok)
            {
                await scope.CommitAsync(cancellationToken);
                checkedCount++;
            }
        }

        // Retry the reversal of RefundPending subscription payments the provider has not yet confirmed.
        List<(Guid PaymentId, string? Provider)> refunds;
        await using (var read = await _trusted.BeginAsync(cancellationToken))
        {
            refunds = (await read.Db.Payments
                    .Where(p => p.Purpose == DomainRules.PaymentPurposes.Subscription
                        && p.Status == DomainRules.PaymentStatuses.RefundPending
                        && p.RecordLostAt == null
                        && p.ProviderReference != null)
                    .Select(p => new { p.PaymentID, p.Provider })
                    .ToListAsync(cancellationToken))
                .Select(p => (p.PaymentID, p.Provider))
                .ToList();
        }

        foreach (var (paymentId, providerName) in refunds)
        {
            if (_providers.ProviderNamed(providerName) is { } provider)
            {
                await ReverseRefundAsync(paymentId, provider, cancellationToken);
            }
        }

        return checkedCount;
    }

    private async Task<SubscriptionResult<DateOnly>> UserChangeAsync(Guid userId, bool cancel, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var service = Service(null);
        var result = cancel
            ? await service.CancelRenewalAsync(scope.Db, userId, cancellationToken)
            : await service.UndoCancellationAsync(scope.Db, userId, cancellationToken);
        if (result.Outcome == SubscriptionOutcome.Ok)
        {
            await scope.CommitAsync(cancellationToken);
        }

        return result;
    }

    private async Task<SubscriptionResult<SubscriptionAdminChange>> AdminChangeAsync(
        AdminActor actor, Guid userId, string? reason, bool grant, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var service = Service(null);
        var result = grant
            ? await service.AdminGrantAsync(scope.Db, actor.UserId, userId, reason, cancellationToken)
            : await service.AdminCancelAsync(scope.Db, actor.UserId, userId, reason, cancellationToken);
        if (result.Outcome != SubscriptionOutcome.Ok)
        {
            return result;
        }

        // The change and its audit entry commit together, or not at all.
        var audit = await _audit.RecordAsync(scope, actor, result.Value!.Audit, cancellationToken);
        if (audit.Outcome != ClinicManagementOutcome.Ok)
        {
            return SubscriptionResult<SubscriptionAdminChange>.Fail(SubscriptionOutcome.Forbidden, "audit_refused");
        }

        await scope.CommitAsync(cancellationToken);
        return result;
    }

    // Methods that never contact the provider get a provider that refuses every call.
    private SubscriptionManagementService Service(IPaymentProvider? provider) =>
        new(provider ?? NoProvider.Instance, _clock, _options);

    private sealed class NoProvider : IPaymentProvider
    {
        public static readonly NoProvider Instance = new();
        public string Name => "None";
        public bool IsTest => true;
        public IReadOnlyList<string> SupportedMethods { get; } = [];
        public Task<ProviderCheckout> CreateCheckoutAsync(ProviderCheckoutRequest request, CancellationToken cancellationToken) => throw new InvalidOperationException();
        public Task<ProviderPaymentStatus> GetStatusAsync(string providerReference, CancellationToken cancellationToken) => throw new InvalidOperationException();
        public ProviderCallbackReadResult ReadCallback(ProviderCallbackEnvelope envelope) => throw new InvalidOperationException();
        public Task<string?> GetCheckoutPathAsync(string providerReference, CancellationToken cancellationToken) => throw new InvalidOperationException();
        public Task<bool> CancelCheckoutAsync(string providerReference, CancellationToken cancellationToken) => throw new InvalidOperationException();
        public Task<ProviderReversalResult> ReverseAsync(ProviderReversalRequest request, CancellationToken cancellationToken) => throw new InvalidOperationException();
    }
}
