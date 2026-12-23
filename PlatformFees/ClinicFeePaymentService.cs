using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.PlatformFees;
using SmartNutrition.Payments;

namespace SmartNutrition.PlatformFees;

/// <summary>
/// FR-075 fee payments (BR-083, BR-084, BR-089), using the FR-069 attempt rules with the fee record in place of the
/// appointment.
/// <list type="bullet">
/// <item>Only the clinic's administrator (stored role ClinicAdmin, the clinic's manager) pays, only a Due fee, and
/// always the fee's own stored amount and currency. Another clinic's fee answers 404; other roles 403.</item>
/// <item>At most one Pending attempt per fee and <see cref="MaxAttemptsPerFee"/> attempts in all. A checkout stays open
/// for <see cref="AttemptWindow"/>.</item>
/// <item>Only the provider's own status, read by this service, changes a payment. A Pending attempt leaves the fee
/// Due. Succeeded marks the fee Paid in the same transaction, after an exact amount and currency check. Declined,
/// cancelled or expired attempts leave the fee Due for a retry, with no penalty.</item>
/// <item>A payment that can no longer settle the fee (fee already Paid or Waived, wrong amount, paid after its
/// window) becomes RefundPending and is reversed. Paid fees are never refunded.</item>
/// <item>Every change happens in one trusted transaction that locks the fee row first, then the payment row.
/// Provider calls happen outside transactions.</item>
/// </list>
/// The database (Scripts/ApplyPlatformClinicFees.sql) enforces the same rules.
/// </summary>
public sealed class ClinicFeePaymentService
{
    public const int MaxAttemptsPerFee = 20;
    public static readonly TimeSpan AttemptWindow = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan CallbackBackupDelay = DepositPaymentService.CallbackBackupDelay;

    private const string Purpose = "ClinicPlatformFee";
    private const string Pending = "Pending";
    private const string Succeeded = "Succeeded";
    private const string Failed = "Failed";
    private const string RefundPending = "RefundPending";
    private const string Reversed = "Reversed";

    public static class Messages
    {
        public const string PaymentsUnavailable = "Online payment is not available right now.";
        public const string MethodUnavailable = "Choose an available payment method.";
        public const string ProviderUnavailable = "The payment service is temporarily unavailable. Please try again shortly.";
        public const string AlreadyPaid = "This fee is already paid.";
        public const string Waived = "This fee was waived. Nothing is due.";
        public const string AttemptOpen = "A payment for this fee is already in progress. Finish or cancel it first.";
        public const string AttemptLimit = "Too many payment attempts for this fee. Please contact the platform administrator.";
        public const string NoAttempt = "No payment has been started for this fee.";
        public const string AttemptNotFound = "This payment attempt was not found.";
        public const string Failed = "The payment did not complete. The fee is still due and can be paid again.";
        public const string Returned = "This payment could not be used and was returned.";
        public const string Late = "This payment arrived after its payment window closed. It is being returned; the fee is still due.";
        public const string Duplicate = "This fee was already settled, so this payment is being returned.";
        public const string AmountMismatch = "The amount charged did not match the fee, so this payment is being returned.";
        public const string RecordLost = "The test payment service lost this payment's record. It needs manual reconciliation.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly PaymentMethodCatalog _catalog;
    private readonly TimeProvider _clock;
    private readonly ILogger<ClinicFeePaymentService> _logger;

    public ClinicFeePaymentService(
        ITrustedDatabase trusted,
        PaymentMethodCatalog catalog,
        TimeProvider clock,
        ILogger<ClinicFeePaymentService>? logger = null)
    {
        _trusted = trusted;
        _catalog = catalog;
        _clock = clock;
        _logger = logger ?? NullLogger<ClinicFeePaymentService>.Instance;
    }

    // ------------------------------------------------------------------ clinic administrator actions

    /// <summary>The fee's open attempt, otherwise its settling payment, otherwise the newest. Reads only.</summary>
    public async Task<ClinicManagementResult<PlatformFeeAttemptResponse>> GetCurrentAttemptAsync(
        Guid userId,
        Guid clinicId,
        Guid feeId,
        CancellationToken cancellationToken)
    {
        var access = await CheckAccessAsync(userId, clinicId, feeId, cancellationToken);
        if (access.Failure is not null)
        {
            return access.Failure;
        }

        Guid? current;
        await using (var scope = await _trusted.BeginAsync(cancellationToken))
        {
            current = await scope.Db.Payments.AsNoTracking()
                .Where(item => item.ClinicPlatformFeeID == feeId && item.Purpose == Purpose)
                .OrderByDescending(item => item.Status == Pending)
                .ThenByDescending(item => item.Status == Succeeded)
                .ThenByDescending(item => item.CreatedAt)
                .Select(item => (Guid?)item.PaymentID)
                .FirstOrDefaultAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }

        return current is Guid paymentId
            ? await ViewAsync(paymentId, checkoutPath: null, cancellationToken)
            : Fail(ClinicManagementOutcome.NotFound, Messages.NoAttempt);
    }

    /// <summary>
    /// Starts a fee payment, or resumes the open one for the same method. Switching method closes the previous
    /// checkout first; if it turns out to be paid, it settles the fee instead and no new attempt is opened.
    /// </summary>
    public async Task<ClinicManagementResult<PlatformFeeAttemptResponse>> StartAttemptAsync(
        Guid userId,
        Guid clinicId,
        Guid feeId,
        string? method,
        CancellationToken cancellationToken)
    {
        var access = await CheckAccessAsync(userId, clinicId, feeId, cancellationToken);
        if (access.Failure is not null)
        {
            return access.Failure;
        }

        if (_catalog.EnabledMethods.Count == 0)
        {
            return Fail(ClinicManagementOutcome.Invalid, Messages.PaymentsUnavailable);
        }

        var canonical = DomainRules.PaymentMethods.All.FirstOrDefault(
            item => string.Equals(item, method?.Trim(), StringComparison.OrdinalIgnoreCase));
        var provider = canonical is null ? null : _catalog.ProviderFor(canonical);
        if (canonical is null || provider is null)
        {
            return Fail(ClinicManagementOutcome.Invalid, Messages.MethodUnavailable);
        }

        // 1. An open attempt is first checked with its provider (it may be paid or lost).
        var open = await FindPendingAttemptAsync(feeId, cancellationToken);
        if (open is not null)
        {
            var openProvider = _catalog.ProviderNamed(open.Provider);
            try
            {
                if (openProvider is not null)
                {
                    var status = await openProvider.GetStatusAsync(open.ProviderReference!, cancellationToken);
                    if (status.State == ProviderPaymentState.Pending
                        && openProvider == provider
                        && string.Equals(open.Method, canonical, StringComparison.Ordinal))
                    {
                        var path = await openProvider.GetCheckoutPathAsync(open.ProviderReference!, cancellationToken);
                        if (path is not null)
                        {
                            return await ViewAsync(open.PaymentID, path, cancellationToken);
                        }
                    }

                    if (status.State == ProviderPaymentState.Pending)
                    {
                        await openProvider.CancelCheckoutAsync(open.ProviderReference!, cancellationToken);
                        status = await openProvider.GetStatusAsync(open.ProviderReference!, cancellationToken);
                    }

                    await ApplyAndReverseAsync(open.PaymentID, openProvider, status, DomainRules.PaymentStatusReasons.Superseded, cancellationToken);
                }
            }
            catch (PaymentProviderUnavailableException)
            {
                return Fail(ClinicManagementOutcome.Unavailable, Messages.ProviderUnavailable);
            }

            var after = await LoadAsync(open.PaymentID, cancellationToken);
            if (after?.Payment.Status == Succeeded)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.AlreadyPaid);
            }

            if (after?.Payment.Status == Pending)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.AttemptOpen);
            }
        }

        // 2. The fee's own amount and currency; the checkout is opened outside any transaction.
        var plan = await PlanAsync(feeId, cancellationToken);
        if (plan.Failure is not null)
        {
            return plan.Failure;
        }

        var paymentId = Guid.NewGuid();
        var expiresAt = _clock.GetUtcNow() + AttemptWindow;
        ProviderCheckout checkout;
        try
        {
            checkout = await provider.CreateCheckoutAsync(
                new ProviderCheckoutRequest(paymentId, plan.Amount, plan.Currency, canonical, expiresAt),
                cancellationToken);
        }
        catch (PaymentProviderUnavailableException)
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.ProviderUnavailable);
        }

        // 3. Recorded under the fee lock, re-checking everything.
        var recorded = await RecordAttemptAsync(
            userId, clinicId, feeId, paymentId, canonical, provider, checkout, plan, expiresAt.UtcDateTime, cancellationToken);
        if (recorded is not null)
        {
            await TryCancelCheckoutAsync(provider, checkout.ProviderReference, cancellationToken);
            return recorded;
        }

        return await ViewAsync(paymentId, checkout.CheckoutPath, cancellationToken);
    }

    /// <summary>The app's return from the payment page: asks the provider and applies its answer. The return proves nothing.</summary>
    public async Task<ClinicManagementResult<PlatformFeeAttemptResponse>> VerifyAttemptAsync(
        Guid userId,
        Guid clinicId,
        Guid feeId,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        var target = await OwnedAttemptAsync(userId, clinicId, feeId, paymentId, cancellationToken);
        if (target.Failure is not null)
        {
            return target.Failure;
        }

        var provider = _catalog.ProviderNamed(target.Payment!.Provider);
        if (provider is not null && target.Payment.ProviderReference is { } reference)
        {
            try
            {
                if (target.Payment.Status == Pending)
                {
                    var status = await provider.GetStatusAsync(reference, cancellationToken);
                    await ApplyAndReverseAsync(paymentId, provider, status, closingReason: null, cancellationToken);
                }
                else if (target.Payment.Status == RefundPending && target.Payment.RecordLostAt is null)
                {
                    await ReverseAsync(paymentId, cancellationToken);
                }
            }
            catch (PaymentProviderUnavailableException)
            {
                return Fail(ClinicManagementOutcome.Unavailable, Messages.ProviderUnavailable);
            }
        }

        return await ViewAsync(paymentId, checkoutPath: null, cancellationToken);
    }

    /// <summary>Abandons an open attempt. The provider closes the checkout first; a paid one is not lost.</summary>
    public async Task<ClinicManagementResult<PlatformFeeAttemptResponse>> CancelAttemptAsync(
        Guid userId,
        Guid clinicId,
        Guid feeId,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        var target = await OwnedAttemptAsync(userId, clinicId, feeId, paymentId, cancellationToken);
        if (target.Failure is not null)
        {
            return target.Failure;
        }

        var provider = _catalog.ProviderNamed(target.Payment!.Provider);
        if (target.Payment.Status == Pending && provider is not null && target.Payment.ProviderReference is { } reference)
        {
            try
            {
                await provider.CancelCheckoutAsync(reference, cancellationToken);
                var status = await provider.GetStatusAsync(reference, cancellationToken);
                await ApplyAndReverseAsync(paymentId, provider, status, DomainRules.PaymentStatusReasons.Abandoned, cancellationToken);
            }
            catch (PaymentProviderUnavailableException)
            {
                return Fail(ClinicManagementOutcome.Unavailable, Messages.ProviderUnavailable);
            }
        }

        return await ViewAsync(paymentId, checkoutPath: null, cancellationToken);
    }

    // ------------------------------------------------------------------ callbacks and background work

    /// <summary>
    /// Applies the provider's verified status to a fee payment. Called by the FR-069 callback handling after it has
    /// checked the signature, the event ID and asked the provider itself (BR-057). True if the payment changed.
    /// </summary>
    public Task<bool> ApplyProviderStatusAsync(
        Guid paymentId,
        IPaymentProvider provider,
        ProviderPaymentStatus status,
        CancellationToken cancellationToken) =>
        ApplyAndReverseAsync(paymentId, provider, status, closingReason: null, cancellationToken);

    /// <summary>
    /// Background check (FR-068 sweep cycle): Pending fee attempts past their window, or with no result after
    /// <see cref="CallbackBackupDelay"/>, are checked with their provider. One failure never stops the batch.
    /// </summary>
    public async Task<int> VerifyDueAttemptsAsync(int batchSize, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return 0;
        }

        var now = UtcNow();
        var quietSince = now - CallbackBackupDelay;
        List<(Guid PaymentId, string? Provider, string? Reference)> due;
        await using (var scope = await _trusted.BeginAsync(cancellationToken))
        {
            due = (await scope.Db.Payments.AsNoTracking()
                    .Where(item => item.Purpose == Purpose && item.Status == Pending && item.AttemptExpiresAt != null
                        && (item.AttemptExpiresAt <= now || item.CreatedAt <= quietSince))
                    .OrderBy(item => item.CreatedAt)
                    .Take(batchSize)
                    .Select(item => new { item.PaymentID, item.Provider, item.ProviderReference })
                    .ToListAsync(cancellationToken))
                .Select(item => (item.PaymentID, item.Provider, item.ProviderReference))
                .ToList();
            await scope.CommitAsync(cancellationToken);
        }

        var changed = 0;
        foreach (var (paymentId, providerName, reference) in due)
        {
            var provider = _catalog.ProviderNamed(providerName);
            if (provider is null || reference is null)
            {
                continue;
            }

            try
            {
                var status = await provider.GetStatusAsync(reference, cancellationToken);
                if (await ApplyAndReverseAsync(paymentId, provider, status, closingReason: null, cancellationToken))
                {
                    changed++;
                }
            }
            catch (PaymentProviderUnavailableException)
            {
                // Stays Pending and is checked again on the next run.
            }
            catch (Exception exception) when (!(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                _logger.LogWarning(exception, "FR-075: background check of fee payment {PaymentId} failed; retried next run.", paymentId);
            }
        }

        return changed;
    }

    /// <summary>Background retry: RefundPending fee payments with no recorded record loss get another reversal attempt.</summary>
    public async Task<int> RetryReversalsAsync(int batchSize, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return 0;
        }

        List<Guid> due;
        await using (var scope = await _trusted.BeginAsync(cancellationToken))
        {
            due = await scope.Db.Payments.AsNoTracking()
                .Where(item => item.Purpose == Purpose && item.Status == RefundPending && item.RecordLostAt == null)
                .OrderBy(item => item.UpdatedAt)
                .Take(batchSize)
                .Select(item => item.PaymentID)
                .ToListAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }

        var reversed = 0;
        foreach (var paymentId in due)
        {
            try
            {
                if (await ReverseAsync(paymentId, cancellationToken) == Reversed)
                {
                    reversed++;
                }
            }
            catch (Exception exception) when (!(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                _logger.LogWarning(exception, "FR-075: background reversal of fee payment {PaymentId} failed; retried next run.", paymentId);
            }
        }

        return reversed;
    }

    // ------------------------------------------------------------------ applying provider results

    private async Task<bool> ApplyAndReverseAsync(
        Guid paymentId,
        IPaymentProvider provider,
        ProviderPaymentStatus status,
        string? closingReason,
        CancellationToken cancellationToken)
    {
        string? result;
        try
        {
            result = await ApplyOnceAsync(paymentId, provider, status, closingReason, forcedRefundReason: null, cancellationToken);
        }
        catch (Exception exception) when (RefusalReason(exception) is { } reason)
        {
            // The database refused to settle (the fee was settled first, or the amounts differ). The failed
            // transaction was rolled back; record the payment for reversal instead.
            _logger.LogWarning("FR-075: settlement of fee payment {PaymentId} refused by the database ({Reason}); recording it for reversal.", paymentId, reason);
            result = await ApplyOnceAsync(paymentId, provider, status, closingReason, reason, cancellationToken);
        }

        if (result == RefundPending)
        {
            try
            {
                await ReverseAsync(paymentId, cancellationToken);
            }
            catch (PaymentProviderUnavailableException)
            {
                // Stays RefundPending; RetryReversalsAsync tries again.
            }
        }

        return result is not null;
    }

    private async Task<string?> ApplyOnceAsync(
        Guid paymentId,
        IPaymentProvider provider,
        ProviderPaymentStatus status,
        string? closingReason,
        string? forcedRefundReason,
        CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var feeId = await db.Payments.AsNoTracking()
            .Where(item => item.PaymentID == paymentId && item.Purpose == Purpose)
            .Select(item => item.ClinicPlatformFeeID)
            .FirstOrDefaultAsync(cancellationToken);
        if (feeId is not Guid feeKey)
        {
            await scope.CommitAsync(cancellationToken);
            return null;
        }

        await LockAsync(db, feeKey, paymentId, cancellationToken);
        var payment = await db.Payments.FirstAsync(item => item.PaymentID == paymentId, cancellationToken);
        var fee = await db.ClinicPlatformFees.FirstOrDefaultAsync(item => item.FeeID == feeKey, cancellationToken);
        if (payment.Status != Pending || fee is null
            || !string.Equals(payment.Provider, provider.Name, StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return null;
        }

        var now = UtcNow();
        string? next = null;
        switch (status.State)
        {
            case ProviderPaymentState.Paid:
                next = await ApplyPaidAsync(db, payment, fee, status, forcedRefundReason, now, cancellationToken);
                break;
            case ProviderPaymentState.Declined:
                next = Close(payment, DomainRules.PaymentStatusReasons.Declined, now);
                break;
            case ProviderPaymentState.Cancelled:
                next = Close(payment, closingReason ?? DomainRules.PaymentStatusReasons.Abandoned, now);
                break;
            case ProviderPaymentState.Expired:
                next = Close(payment, DomainRules.PaymentStatusReasons.Expired, now);
                break;
            case ProviderPaymentState.RecordLost when provider.IsTest:
                next = Close(payment, DomainRules.PaymentStatusReasons.ProviderRecordLost, now);
                break;
            default:
                break;
        }

        if (next is not null && next != Succeeded)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        await scope.CommitAsync(cancellationToken);
        return next;
    }

    private static async Task<string> ApplyPaidAsync(
        ApplicationDbContext db,
        Payment payment,
        ClinicPlatformFee fee,
        ProviderPaymentStatus status,
        string? forcedRefundReason,
        DateTime now,
        CancellationToken cancellationToken)
    {
        payment.VerifiedAt = now;
        payment.UpdatedAt = now;

        // The provider's own amount and currency, the attempt's and the fee's must all agree.
        if (status.Amount != payment.Amount
            || !string.Equals(status.Currency, payment.Currency, StringComparison.Ordinal)
            || payment.Amount != fee.Amount
            || !string.Equals(payment.Currency.Trim(), fee.Currency.Trim(), StringComparison.Ordinal))
        {
            return ToRefundPending(payment, DomainRules.PaymentStatusReasons.AmountMismatch);
        }

        var paidAt = status.PaidAt?.UtcDateTime ?? now;
        var late = payment.AttemptExpiresAt is DateTime expires && paidAt >= expires;
        if (forcedRefundReason is null && fee.Status == PlatformFeeCalendar.Due && !late)
        {
            payment.Status = Succeeded;
            // Payment first: the fee trigger accepts Paid only with a Succeeded, verified payment.
            await db.SaveChangesAsync(cancellationToken);
            fee.Status = PlatformFeeCalendar.Paid;
            fee.PaymentID = payment.PaymentID;
            fee.PaidAt = now;
            fee.PaidByUserID = payment.UserID;
            fee.UpdatedAt = now;
            await db.SaveChangesAsync(cancellationToken);
            return Succeeded;
        }

        var reason = forcedRefundReason
            ?? (fee.Status != PlatformFeeCalendar.Due
                ? DomainRules.PaymentStatusReasons.Duplicate
                : DomainRules.PaymentStatusReasons.LateAfterHold);
        return ToRefundPending(payment, reason);
    }

    private static string ToRefundPending(Payment payment, string reason)
    {
        payment.Status = RefundPending;
        payment.StatusReason = reason;
        return RefundPending;
    }

    private static string Close(Payment payment, string reason, DateTime now)
    {
        payment.Status = Failed;
        payment.StatusReason = reason;
        payment.UpdatedAt = now;
        return Failed;
    }

    /// <summary>Reverses a RefundPending fee payment with its provider; Reversed only with a reversal reference.</summary>
    private async Task<string?> ReverseAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        var current = await LoadAsync(paymentId, cancellationToken);
        if (current is null || !AwaitingReversal(current.Payment) || current.Payment.ProviderReference is not { } reference)
        {
            return current?.Payment.Status;
        }

        var provider = _catalog.ProviderNamed(current.Payment.Provider);
        if (provider is null)
        {
            return current.Payment.Status;
        }

        ProviderReversalResult result;
        try
        {
            result = await provider.ReverseAsync(
                new ProviderReversalRequest(reference, current.Payment.Amount, current.Payment.Currency), cancellationToken);
        }
        catch (PaymentProviderUnavailableException)
        {
            result = new ProviderReversalResult(ProviderReversalOutcome.Failed, null, null, "provider_unavailable");
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        await LockAsync(db, current.Payment.ClinicPlatformFeeID, paymentId, cancellationToken);
        var payment = await db.Payments.FirstAsync(item => item.PaymentID == paymentId, cancellationToken);
        if (!AwaitingReversal(payment))
        {
            await scope.CommitAsync(cancellationToken);
            return payment.Status;
        }

        var now = UtcNow();
        if (result.Outcome == ProviderReversalOutcome.Reversed && !string.IsNullOrWhiteSpace(result.ReversalReference))
        {
            payment.Status = Reversed;
            payment.ReversalReference = result.ReversalReference;
            payment.ReversalAttempts++;
            payment.UpdatedAt = now;
        }
        else if (result.Outcome == ProviderReversalOutcome.RecordLost
                 && provider.IsTest
                 && string.Equals(payment.Provider, provider.Name, StringComparison.Ordinal))
        {
            // The simulator lost its record (API restart): kept RefundPending for manual reconciliation.
            payment.RecordLostAt = now;
            payment.ReversalAttempts++;
            payment.UpdatedAt = now;
            _logger.LogWarning("FR-075: simulator record of fee payment {PaymentId} is lost; kept RefundPending for manual reconciliation.", paymentId);
        }
        else
        {
            payment.ReversalAttempts++;
            payment.UpdatedAt = now;
            _logger.LogWarning("FR-075: reversal of fee payment {PaymentId} not confirmed ({Code}).", paymentId, result.FailureCode ?? result.Outcome.ToString());
        }

        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return payment.Status;
    }

    private static bool AwaitingReversal(Payment payment) =>
        payment.Purpose == Purpose && payment.Status == RefundPending && payment.RecordLostAt == null;

    // ------------------------------------------------------------------ attempt creation

    private sealed record AttemptPlan(decimal Amount, string Currency, ClinicManagementResult<PlatformFeeAttemptResponse>? Failure);

    private async Task<AttemptPlan> PlanAsync(Guid feeId, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var fee = await scope.Db.ClinicPlatformFees.AsNoTracking().FirstOrDefaultAsync(item => item.FeeID == feeId, cancellationToken);
        var failure = fee is null ? Fail(ClinicManagementOutcome.NotFound, PlatformFeeService.Messages.FeeNotFound)
            : await RefusalAsync(scope.Db, fee, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return failure is not null
            ? new AttemptPlan(0, string.Empty, failure)
            : new AttemptPlan(fee!.Amount, fee.Currency.Trim(), null);
    }

    /// <summary>Everything that stops a new attempt, checked before the checkout and again under the fee lock.</summary>
    private static async Task<ClinicManagementResult<PlatformFeeAttemptResponse>?> RefusalAsync(
        ApplicationDbContext db,
        ClinicPlatformFee fee,
        CancellationToken cancellationToken)
    {
        if (fee.Status == PlatformFeeCalendar.Paid)
        {
            return Fail(ClinicManagementOutcome.Conflict, Messages.AlreadyPaid);
        }

        if (fee.Status != PlatformFeeCalendar.Due)
        {
            return Fail(ClinicManagementOutcome.Conflict, Messages.Waived);
        }

        var feeId = fee.FeeID;
        var payments = await db.Payments.AsNoTracking()
            .Where(item => item.ClinicPlatformFeeID == feeId && item.Purpose == Purpose)
            .Select(item => item.Status)
            .ToListAsync(cancellationToken);
        if (payments.Contains(Succeeded))
        {
            return Fail(ClinicManagementOutcome.Conflict, Messages.AlreadyPaid);
        }

        if (payments.Contains(Pending))
        {
            return Fail(ClinicManagementOutcome.Conflict, Messages.AttemptOpen);
        }

        return payments.Count >= MaxAttemptsPerFee ? Fail(ClinicManagementOutcome.Conflict, Messages.AttemptLimit) : null;
    }

    private async Task<ClinicManagementResult<PlatformFeeAttemptResponse>?> RecordAttemptAsync(
        Guid userId,
        Guid clinicId,
        Guid feeId,
        Guid paymentId,
        string method,
        IPaymentProvider provider,
        ProviderCheckout checkout,
        AttemptPlan plan,
        DateTime expiresAt,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            await LockAsync(db, feeId, paymentId: null, cancellationToken);
            var fee = await db.ClinicPlatformFees.AsNoTracking().FirstOrDefaultAsync(
                item => item.FeeID == feeId && item.ClinicID == clinicId, cancellationToken);
            var failure = fee is null ? Fail(ClinicManagementOutcome.NotFound, PlatformFeeService.Messages.FeeNotFound)
                : await RefusalAsync(db, fee, cancellationToken);
            if (failure is null && (fee!.Amount != plan.Amount || fee.Currency.Trim() != plan.Currency))
            {
                failure = Fail(ClinicManagementOutcome.Conflict, Messages.AttemptOpen);
            }

            if (failure is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return failure;
            }

            db.Payments.Add(new Payment
            {
                PaymentID = paymentId,
                UserID = userId,
                ClinicID = clinicId,
                ClinicPlatformFeeID = feeId,
                Amount = plan.Amount,
                Currency = plan.Currency,
                Method = method,
                Purpose = Purpose,
                Provider = provider.Name,
                ProviderReference = checkout.ProviderReference,
                Status = Pending,
                AttemptExpiresAt = expiresAt,
                CreatedAt = UtcNow(),
            });
            await db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception)
        {
            // A concurrent start won (UX_Payments_OnePendingFeeAttempt) or the database refused the attempt.
            var code = PlatformFeeService.DatabaseRefusal(exception);
            _logger.LogInformation("FR-075: attempt for fee {FeeId} not recorded ({Reason}).", feeId, code ?? "constraint");
            return code switch
            {
                "clinic_fee_not_due" => Fail(ClinicManagementOutcome.Conflict, Messages.Waived),
                _ => Fail(ClinicManagementOutcome.Conflict, Messages.AttemptOpen),
            };
        }
    }

    private static async Task TryCancelCheckoutAsync(IPaymentProvider provider, string reference, CancellationToken cancellationToken)
    {
        try
        {
            await provider.CancelCheckoutAsync(reference, cancellationToken);
        }
        catch (PaymentProviderUnavailableException)
        {
            // Never shown to the user and unrecorded, so it can only expire unpaid.
        }
    }

    // ------------------------------------------------------------------ reading and access

    private sealed record Loaded(Payment Payment, ClinicPlatformFee? Fee);

    private async Task<Loaded?> LoadAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var payment = await scope.Db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(item => item.PaymentID == paymentId, cancellationToken);
        var fee = payment?.ClinicPlatformFeeID is Guid feeId
            ? await scope.Db.ClinicPlatformFees.AsNoTracking().FirstOrDefaultAsync(item => item.FeeID == feeId, cancellationToken)
            : null;
        await scope.CommitAsync(cancellationToken);
        return payment is null ? null : new Loaded(payment, fee);
    }

    private async Task<Payment?> FindPendingAttemptAsync(Guid feeId, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var open = await scope.Db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.ClinicPlatformFeeID == feeId && item.Purpose == Purpose && item.Status == Pending
                    && item.ProviderReference != null,
                cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return open;
    }

    private sealed record Access(ClinicManagementResult<PlatformFeeAttemptResponse>? Failure);

    /// <summary>
    /// The caller's stored role must be ClinicAdmin (else 403), they must manage the clinic and the fee must belong
    /// to it (else 404, the same answer as a fee that does not exist).
    /// </summary>
    private async Task<Access> CheckAccessAsync(Guid userId, Guid clinicId, Guid feeId, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return new Access(Fail(ClinicManagementOutcome.Unavailable, PlatformFeeService.Messages.Unavailable));
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var access = await db.Users.AsNoTracking()
            .Where(user => user.UserID == userId)
            .Select(user => new
            {
                user.Role,
                Owned = db.ClinicPlatformFees.Any(fee => fee.FeeID == feeId && fee.ClinicID == clinicId
                    && db.Clinics.Any(clinic => clinic.ClinicID == clinicId && clinic.ManagerUserID == userId)),
            })
            .FirstOrDefaultAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        if (access?.Role != DomainRules.Roles.ClinicAdmin)
        {
            return new Access(Fail(ClinicManagementOutcome.Forbidden, PlatformFeeService.Messages.ClinicForbidden));
        }

        return new Access(access.Owned ? null : Fail(ClinicManagementOutcome.NotFound, PlatformFeeService.Messages.FeeNotFound));
    }

    private sealed record OwnedAttempt(Payment? Payment, ClinicManagementResult<PlatformFeeAttemptResponse>? Failure);

    private async Task<OwnedAttempt> OwnedAttemptAsync(
        Guid userId,
        Guid clinicId,
        Guid feeId,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        var access = await CheckAccessAsync(userId, clinicId, feeId, cancellationToken);
        if (access.Failure is not null)
        {
            return new OwnedAttempt(null, access.Failure);
        }

        var loaded = await LoadAsync(paymentId, cancellationToken);
        if (loaded is null || loaded.Payment.ClinicPlatformFeeID != feeId || loaded.Payment.Purpose != Purpose)
        {
            return new OwnedAttempt(null, Fail(ClinicManagementOutcome.NotFound, Messages.AttemptNotFound));
        }

        return new OwnedAttempt(loaded.Payment, null);
    }

    private async Task<ClinicManagementResult<PlatformFeeAttemptResponse>> ViewAsync(
        Guid paymentId,
        string? checkoutPath,
        CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(paymentId, cancellationToken);
        if (loaded is null)
        {
            return Fail(ClinicManagementOutcome.NotFound, Messages.AttemptNotFound);
        }

        var payment = loaded.Payment;
        var isTest = _catalog.ProviderNamed(payment.Provider)?.IsTest ?? false;
        var recordLost = payment.RecordLostAt is not null;
        var notice = payment.Status switch
        {
            RefundPending when recordLost => Messages.RecordLost,
            RefundPending => payment.StatusReason switch
            {
                "LateAfterHold" => Messages.Late,
                "AmountMismatch" => Messages.AmountMismatch,
                _ => Messages.Duplicate,
            },
            Reversed => Messages.Returned,
            Failed => Messages.Failed,
            _ => null,
        };

        return ClinicManagementResult<PlatformFeeAttemptResponse>.Ok(new PlatformFeeAttemptResponse
        {
            PaymentId = payment.PaymentID,
            FeeId = payment.ClinicPlatformFeeID ?? Guid.Empty,
            ClinicId = payment.ClinicID ?? Guid.Empty,
            Method = payment.Method,
            Provider = payment.Provider,
            Status = payment.Status,
            StatusReason = payment.StatusReason,
            Amount = payment.Amount,
            Currency = payment.Currency.Trim(),
            AttemptExpiresAt = payment.AttemptExpiresAt,
            CheckoutPath = payment.Status == Pending ? checkoutPath : null,
            IsTest = isTest,
            TestLabel = isTest ? PaymentLabels.TestPayment : null,
            FeeStatus = loaded.Fee?.Status ?? string.Empty,
            RecordLost = recordLost,
            ReversalLabel = payment.Status == Reversed && isTest ? PaymentLabels.SimulatedReversal : null,
            Notice = notice,
        });
    }

    // ------------------------------------------------------------------ infrastructure

    /// <summary>Fee row first, then the payment row: the same order everywhere, so no deadlock.</summary>
    private static async Task LockAsync(ApplicationDbContext db, Guid? feeId, Guid? paymentId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            return;
        }

        if (feeId is Guid feeKey)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM public.\"ClinicPlatformFees\" WHERE \"FeeID\" = {feeKey} FOR UPDATE",
                cancellationToken);
        }

        if (paymentId is Guid id)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM public.\"Payments\" WHERE \"PaymentID\" = {id} FOR UPDATE",
                cancellationToken);
        }
    }

    /// <summary>A database refusal to settle a fee mapped to the reason the payment is reversed for; null if unrelated.</summary>
    internal static string? RefusalReason(Exception exception) => PlatformFeeService.DatabaseRefusal(exception) switch
    {
        "clinic_fee_already_settled" or "UX_Payments_OneSucceededFeePayment" => DomainRules.PaymentStatusReasons.Duplicate,
        "clinic_fee_payment_amount_mismatch" => DomainRules.PaymentStatusReasons.AmountMismatch,
        _ => null,
    };

    private DateTime UtcNow() => _clock.GetUtcNow().UtcDateTime;

    private static ClinicManagementResult<PlatformFeeAttemptResponse> Fail(ClinicManagementOutcome outcome, string message) =>
        ClinicManagementResult<PlatformFeeAttemptResponse>.Fail(outcome, message);
}
