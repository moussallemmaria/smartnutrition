using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Data;
using SmartNutrition.Planning;
using SmartNutrition.Professional;

namespace SmartNutrition.Payments;

/// <summary>
/// FR-069 Phase A payment processing for appointment deposits (BR-055 to BR-063).
/// <list type="bullet">
/// <item>Amount and currency always come from the appointment's frozen price (50%, rounded like the
/// database), never from the client.</item>
/// <item>An attempt starts only for a PendingDeposit appointment whose FR-068 hold is running. Its
/// checkout expires at the hold deadline, so no attempt or retry extends the hold.</item>
/// <item>At most one Pending attempt and at most 10 attempts per appointment (lost ones included).</item>
/// <item>Only the provider's own status, read by this service, changes a payment (BR-057). Callbacks and
/// the app's return only trigger that check.</item>
/// <item>Every change happens in one trusted transaction that locks the appointment first, then the
/// payment, and re-reads both. Provider calls happen outside transactions, so no row lock waits on the
/// network. Applying a status that is already recorded changes nothing.</item>
/// <item>A paid attempt that can no longer confirm its appointment (hold ended, appointment cancelled,
/// already paid, wrong amount) becomes RefundPending with that reason and is reversed (BR-060).</item>
/// <item>Background methods work from the payment and appointment rows and the provider reference only,
/// never from UserID or the Users row (FR-004 may have cleared them).</item>
/// </list>
/// The database rules (Scripts/ApplyPaymentAttempts.sql, Scripts/ApplyPaymentRecordLost.sql) enforce the
/// same limits; a refusal there is handled, not hidden.
/// </summary>
public sealed class DepositPaymentService
{
    public const int MaxAttemptsPerAppointment = 10;

    /// <summary>A Pending attempt with no result after this long is checked with the provider (backup for a lost callback).</summary>
    public static readonly TimeSpan CallbackBackupDelay = TimeSpan.FromSeconds(60);

    private const string Pending = "Pending";
    private const string Succeeded = "Succeeded";
    private const string Failed = "Failed";
    private const string Refunded = "Refunded";
    private const string RefundPending = "RefundPending";
    private const string Reversed = "Reversed";
    private const string Deposit = "AppointmentDeposit";
    private const string FeePurpose = "ClinicPlatformFee";

    private readonly IUserDatabase _database;
    private readonly ITrustedDatabase _trusted;
    private readonly PaymentMethodCatalog _catalog;
    private readonly TimeProvider _clock;
    private readonly ILogger<DepositPaymentService> _logger;
    private readonly SmartNutrition.PlatformFees.ClinicFeePaymentService? _fees;
    private readonly SmartNutrition.Billing.SubscriptionOperations? _subscriptions;

    /// <param name="fees">FR-075: verified provider callbacks for clinic platform fee payments are passed to it. Without
    /// it (tests, builds without FR-075) such callbacks are recorded as PaymentNotFound, as before.</param>
    public DepositPaymentService(
        IUserDatabase database,
        ITrustedDatabase trusted,
        PaymentMethodCatalog catalog,
        TimeProvider clock,
        ILogger<DepositPaymentService>? logger = null,
        SmartNutrition.PlatformFees.ClinicFeePaymentService? fees = null,
        SmartNutrition.Billing.SubscriptionOperations? subscriptions = null)
    {
        _database = database;
        _trusted = trusted;
        _catalog = catalog;
        _clock = clock;
        _logger = logger ?? NullLogger<DepositPaymentService>.Instance;
        _fees = fees;
        _subscriptions = subscriptions;
    }

    /// <summary>BR-055: only the methods enabled here; empty when online payment is unavailable.</summary>
    public IReadOnlyList<PaymentMethodAvailability> ListMethods() => _catalog.EnabledMethods;

    /// <summary>
    /// True when any method uses the simulated provider. The FR-063 isolated test deposit is then refused, so the
    /// two deposit paths are never active in the same environment.
    /// </summary>
    public bool SimulatedMethodsEnabled => _catalog.EnabledMethods.Any(
        item => string.Equals(item.ProviderName, PaymentProviderNames.Simulated, StringComparison.Ordinal));

    /// <summary>
    /// The appointment's current attempt: the open one, otherwise the settled deposit (Succeeded, or Refunded
    /// after a dietitian cancellation), otherwise the newest. A settled deposit stays the one shown even when a
    /// later attempt failed or is being returned (approval clarification 5); those others are counted in
    /// <see cref="DepositAttemptView.OtherPaymentsBeingReturned"/> so they stay visible (BR-060). Reads only:
    /// no provider call and no state change. Ownership is checked under the user's own row-level security.
    /// </summary>
    public async Task<MealPlanResult<DepositAttemptView>> GetCurrentAttemptAsync(
        Guid userId,
        Guid appointmentId,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Fail(MealPlanOutcome.Blocked, DepositPaymentMessages.TrustedUnavailable);
        }

        var owner = await CheckOwnerAsync(userId, appointmentId, cancellationToken);
        if (owner is not null)
        {
            return owner;
        }

        Guid? current;
        await using (var scope = await _trusted.BeginAsync(cancellationToken))
        {
            current = await scope.Db.Payments.AsNoTracking()
                .Where(item => item.AppointmentID == appointmentId && item.Purpose == Deposit && item.AttemptExpiresAt != null)
                .OrderByDescending(item => item.Status == Pending)
                .ThenByDescending(item => item.Status == Succeeded || item.Status == Refunded)
                .ThenByDescending(item => item.CreatedAt)
                .Select(item => (Guid?)item.PaymentID)
                .FirstOrDefaultAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }

        return current is Guid paymentId
            ? await ViewAsync(paymentId, checkoutPath: null, cancellationToken)
            : Fail(MealPlanOutcome.NotFound, DepositPaymentMessages.NoAttempt);
    }

    /// <summary>
    /// A choice made on the simulated checkout page. The simulator records it and produces its signed callback,
    /// which goes through <see cref="HandleCallbackAsync"/> in-process: the same signature, replay and backend
    /// status verification as a callback received over HTTP. The result is never a payment confirmation.
    /// </summary>
    public async Task<SimulatedSubmissionOutcome> SubmitSimulatedCheckoutAsync(
        string reference,
        string token,
        SimulatedCheckoutAction action,
        CancellationToken cancellationToken)
    {
        if (_catalog.ProviderNamed(PaymentProviderNames.Simulated) is not ISimulatedCheckoutProvider simulator
            || string.IsNullOrEmpty(reference) || string.IsNullOrEmpty(token))
        {
            return SimulatedSubmissionOutcome.NotFound;
        }

        var submission = simulator.Submit(reference, token, action);
        if (!submission.Accepted)
        {
            return submission.RefusalCode == "checkout_not_found"
                ? SimulatedSubmissionOutcome.NotFound
                : SimulatedSubmissionOutcome.Closed;
        }

        if (submission.Callback is { } callback)
        {
            // RetryLater leaves the attempt Pending; the app's return or the backup check verifies it later.
            await HandleCallbackAsync(simulator.Name, callback, cancellationToken);
        }

        return SimulatedSubmissionOutcome.Submitted;
    }

    // ------------------------------------------------------------------ user actions

    /// <summary>
    /// Starts a deposit attempt, or resumes the open one for the same method. Switching method closes the
    /// previous attempt with the provider first (Superseded); if it turns out to be paid, it confirms the
    /// appointment instead and no new attempt is opened.
    /// </summary>
    public async Task<MealPlanResult<DepositAttemptView>> StartAttemptAsync(
        Guid userId,
        Guid appointmentId,
        string? method,
        CancellationToken cancellationToken)
    {
        if (_catalog.EnabledMethods.Count == 0)
        {
            return Fail(MealPlanOutcome.InvalidRequest, DepositPaymentMessages.PaymentsUnavailable);
        }

        var canonical = DomainRules.PaymentMethods.All.FirstOrDefault(
            item => string.Equals(item, method?.Trim(), StringComparison.OrdinalIgnoreCase));
        var provider = canonical is null ? null : _catalog.ProviderFor(canonical);
        if (canonical is null || provider is null)
        {
            return Fail(MealPlanOutcome.InvalidRequest, DepositPaymentMessages.MethodUnavailable);
        }

        if (!_trusted.IsConfigured)
        {
            return Fail(MealPlanOutcome.Blocked, DepositPaymentMessages.TrustedUnavailable);
        }

        var owner = await CheckOwnerAsync(userId, appointmentId, cancellationToken);
        if (owner is not null)
        {
            return owner;
        }

        // 1. An existing Pending attempt is first checked with its provider (it may be paid or lost).
        var open = await FindPendingAttemptAsync(appointmentId, cancellationToken);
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
                        // BR-059: switching closes the previous checkout before a new one opens.
                        await openProvider.CancelCheckoutAsync(open.ProviderReference!, cancellationToken);
                        status = await openProvider.GetStatusAsync(open.ProviderReference!, cancellationToken);
                    }

                    await ApplyAndReverseAsync(open.PaymentID, openProvider, status, PaymentStatusReasonsFor.Superseded, cancellationToken);
                }
            }
            catch (PaymentProviderUnavailableException)
            {
                return Fail(MealPlanOutcome.Blocked, DepositPaymentMessages.ProviderUnavailable);
            }

            var after = await LoadAsync(open.PaymentID, cancellationToken);
            if (after?.Payment.Status == Succeeded)
            {
                return Fail(MealPlanOutcome.Conflict, DepositPaymentMessages.AlreadyConfirmed);
            }

            if (after?.Payment.Status == Pending)
            {
                return Fail(MealPlanOutcome.Conflict, DepositPaymentMessages.PreviousAttemptStillOpen);
            }
        }

        // 2. Read the frozen price and the hold, then open the checkout outside any transaction.
        var plan = await PlanAttemptAsync(appointmentId, cancellationToken);
        if (plan.Failure is not null)
        {
            return plan.Failure;
        }

        var paymentId = Guid.NewGuid();
        ProviderCheckout checkout;
        try
        {
            checkout = await provider.CreateCheckoutAsync(
                new ProviderCheckoutRequest(paymentId, plan.Amount, plan.Currency, canonical, plan.HoldDeadline),
                cancellationToken);
        }
        catch (PaymentProviderUnavailableException)
        {
            return Fail(MealPlanOutcome.Blocked, DepositPaymentMessages.ProviderUnavailable);
        }
        catch (ArgumentException)
        {
            // The hold ended between the check and the provider call.
            return Fail(MealPlanOutcome.Conflict, AppointmentHold.ExpiredMessage);
        }

        // 3. Record it under the appointment lock, re-checking everything.
        var recorded = await RecordAttemptAsync(
            userId, appointmentId, paymentId, canonical, provider, checkout, plan, cancellationToken);
        if (recorded is not null)
        {
            await TryCancelCheckoutAsync(provider, checkout.ProviderReference, cancellationToken);
            return recorded;
        }

        return await ViewAsync(paymentId, checkout.CheckoutPath, cancellationToken);
    }

    /// <summary>
    /// The app's return from the payment page. Asks the provider for the attempt's status and applies it;
    /// the return itself proves nothing (BR-057).
    /// </summary>
    public async Task<MealPlanResult<DepositAttemptView>> VerifyAttemptAsync(
        Guid userId,
        Guid appointmentId,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        var target = await OwnedAttemptAsync(userId, appointmentId, paymentId, cancellationToken);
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
                return Fail(MealPlanOutcome.Blocked, DepositPaymentMessages.ProviderUnavailable);
            }
        }

        return await ViewAsync(paymentId, checkoutPath: null, cancellationToken);
    }

    /// <summary>The user abandons an attempt. The provider closes the checkout first; a paid one is not lost.</summary>
    public async Task<MealPlanResult<DepositAttemptView>> CancelAttemptAsync(
        Guid userId,
        Guid appointmentId,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        var target = await OwnedAttemptAsync(userId, appointmentId, paymentId, cancellationToken);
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
                await ApplyAndReverseAsync(paymentId, provider, status, PaymentStatusReasonsFor.Abandoned, cancellationToken);
            }
            catch (PaymentProviderUnavailableException)
            {
                return Fail(MealPlanOutcome.Blocked, DepositPaymentMessages.ProviderUnavailable);
            }
        }

        return await ViewAsync(paymentId, checkoutPath: null, cancellationToken);
    }

    // ------------------------------------------------------------------ callbacks

    /// <summary>
    /// A provider callback (BR-057, BR-058). Checks signature and age, ignores a repeated event ID, then asks
    /// the provider for the payment's status and applies that. Records each verified event once in the
    /// append-only PaymentCallbackEvents log.
    /// </summary>
    public async Task<DepositCallbackOutcome> HandleCallbackAsync(
        string providerName,
        ProviderCallbackEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var provider = _catalog.ProviderNamed(providerName);
        if (provider is null)
        {
            return DepositCallbackOutcome.ProviderUnknown;
        }

        if (!_trusted.IsConfigured)
        {
            return DepositCallbackOutcome.RetryLater;
        }

        var read = provider.ReadCallback(envelope);
        if (read.Status != ProviderCallbackReadStatus.Valid || read.Hint is null)
        {
            return DepositCallbackOutcome.Rejected;
        }

        var hint = read.Hint;
        Guid? paymentId;
        var isFee = false;
        var isSubscription = false;
        await using (var scope = await _trusted.BeginAsync(cancellationToken))
        {
            var seen = await scope.Db.PaymentCallbackEvents.AsNoTracking()
                .AnyAsync(item => item.Provider == provider.Name && item.ProviderEventID == hint.EventId, cancellationToken);
            // FR-075: a clinic platform fee payment is handled by ClinicFeePaymentService after the same checks.
            var match = seen
                ? null
                : await scope.Db.Payments.AsNoTracking()
                    .Where(item => item.Provider == provider.Name
                        && item.ProviderReference == hint.ProviderReference
                        && (item.Purpose == Deposit
                            || (_fees != null && item.Purpose == FeePurpose)
                            || (_subscriptions != null && item.Purpose == DomainRules.PaymentPurposes.Subscription)))
                    .Select(item => new { item.PaymentID, item.Purpose })
                    .FirstOrDefaultAsync(cancellationToken);
            paymentId = match?.PaymentID;
            isFee = match?.Purpose == FeePurpose;
            // FR-083 (proposed): a subscription payment is checked by SubscriptionOperations after the same checks.
            isSubscription = match?.Purpose == DomainRules.PaymentPurposes.Subscription;
            await scope.CommitAsync(cancellationToken);
            if (seen)
            {
                return DepositCallbackOutcome.Replay;
            }
        }

        var outcome = DepositCallbackOutcome.PaymentNotFound;
        if (paymentId is Guid id)
        {
            try
            {
                var status = await provider.GetStatusAsync(hint.ProviderReference, cancellationToken);
                var changed = isFee
                    ? await _fees!.ApplyProviderStatusAsync(id, provider, status, cancellationToken)
                    : isSubscription
                        ? await _subscriptions!.ApplyProviderCheckAsync(id, provider, cancellationToken)
                        : await ApplyAndReverseAsync(id, provider, status, closingReason: null, cancellationToken);
                outcome = changed
                    ? DepositCallbackOutcome.Applied
                    : string.Equals(status.State.ToString(), hint.ClaimedState, StringComparison.Ordinal)
                        ? DepositCallbackOutcome.NoChange
                        : DepositCallbackOutcome.Unverified;
            }
            catch (PaymentProviderUnavailableException)
            {
                // Temporary: record nothing, so this event ID stays usable and a later delivery is verified again.
                return DepositCallbackOutcome.RetryLater;
            }
        }

        return await RecordCallbackAsync(provider.Name, hint.EventId, paymentId, outcome, cancellationToken);
    }

    // ------------------------------------------------------------------ appointment and background hooks

    /// <summary>
    /// After a PendingDeposit appointment is cancelled: closes its open attempt with the provider. A checkout
    /// that was paid meanwhile becomes RefundPending (AppointmentCancelled) and is reversed.
    /// </summary>
    public async Task CloseAttemptsForCancelledAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return;
        }

        var open = await FindPendingAttemptAsync(appointmentId, cancellationToken);
        var provider = _catalog.ProviderNamed(open?.Provider);
        if (open?.ProviderReference is not { } reference || provider is null)
        {
            return;
        }

        await provider.CancelCheckoutAsync(reference, cancellationToken);
        var status = await provider.GetStatusAsync(reference, cancellationToken);
        await ApplyAndReverseAsync(open.PaymentID, provider, status, PaymentStatusReasonsFor.AppointmentCancelled, cancellationToken);
    }

    /// <summary>
    /// Background check, run by <see cref="PaymentBackgroundProcessor"/> after the FR-068 hold sweep: Pending
    /// attempts past their expiry, or with no result after <see cref="CallbackBackupDelay"/>, are checked with their
    /// provider and the result applied. Uses no UserID. One attempt's failure never stops the rest of the batch.
    /// Returns how many attempts changed.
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
                    .Where(item => item.Purpose == Deposit && item.Status == Pending && item.AttemptExpiresAt != null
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
                // BR-063: stays Pending and is checked again on the next run.
            }
            catch (Exception exception) when (!(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                // Its transaction was rolled back, so the attempt is unchanged and is checked again next run.
                _logger.LogWarning(exception, "FR-069: background check of payment {PaymentId} failed; retried next run.", paymentId);
            }
        }

        return changed;
    }

    /// <summary>
    /// Background retry, run by <see cref="PaymentBackgroundProcessor"/>: RefundPending deposits with no recorded
    /// record loss get another reversal attempt. Record-lost payments are skipped (approved option b). One payment's
    /// failure never stops the rest of the batch. Returns how many were reversed.
    /// </summary>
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
                .Where(PaymentRecordLoss.AwaitingAutomaticReversal)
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
                // Nothing was recorded for it (rolled back); it stays RefundPending and is retried next run.
                _logger.LogWarning(exception, "FR-069: background reversal of payment {PaymentId} failed; retried next run.", paymentId);
            }
        }

        return reversed;
    }

    // ------------------------------------------------------------------ applying provider results

    /// <summary>Applies the provider's status; reverses at once when it produced RefundPending. True if the payment changed.</summary>
    private async Task<bool> ApplyAndReverseAsync(
        Guid paymentId,
        IPaymentProvider provider,
        ProviderPaymentStatus status,
        string? closingReason,
        CancellationToken cancellationToken)
    {
        var result = await ApplyStatusAsync(paymentId, provider, status, closingReason, cancellationToken);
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

    /// <summary>The one function that changes a Pending attempt. Returns the new status, or null if nothing changed.</summary>
    private async Task<string?> ApplyStatusAsync(
        Guid paymentId,
        IPaymentProvider provider,
        ProviderPaymentStatus status,
        string? closingReason,
        CancellationToken cancellationToken)
    {
        try
        {
            return await ApplyOnceAsync(paymentId, provider, status, closingReason, forcedRefundReason: null, cancellationToken);
        }
        catch (Exception exception) when (RefusalReason(exception) is { } reason)
        {
            // The database refused to confirm (its clock says the hold ended, or another deposit settled
            // first). The payment trigger raises this through SaveChanges (DbUpdateException); the
            // appointment trigger through the conditional UPDATE (PostgresException). The failed
            // transaction is rolled back; record the payment for reversal instead.
            _logger.LogWarning("FR-069: confirmation of payment {PaymentId} refused by the database ({Reason}); recording it for reversal.", paymentId, reason);
            return await ApplyOnceAsync(paymentId, provider, status, closingReason, reason, cancellationToken);
        }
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
        var appointmentId = await db.Payments.AsNoTracking()
            .Where(item => item.PaymentID == paymentId)
            .Select(item => (Guid?)item.AppointmentID)
            .FirstOrDefaultAsync(cancellationToken);
        if (appointmentId is not Guid appointmentKey)
        {
            await scope.CommitAsync(cancellationToken);
            return null;
        }

        await LockAsync(db, appointmentKey, paymentId, cancellationToken);
        var payment = await db.Payments.FirstAsync(item => item.PaymentID == paymentId, cancellationToken);
        var appointment = await db.Appointments.FirstOrDefaultAsync(item => item.AppointmentID == appointmentKey, cancellationToken);

        // Idempotent: only a Pending attempt is changed here, and only by the provider it belongs to.
        if (payment.Status != Pending || appointment is null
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
                next = await ApplyPaidAsync(db, payment, appointment, status, forcedRefundReason, now, cancellationToken);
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
                // The simulator lost its records in an API restart: this attempt can never be paid.
                // A real provider's "not found" can be temporary, so it stays Pending (Phase B).
                next = Close(payment, DomainRules.PaymentStatusReasons.ProviderRecordLost, now);
                break;
            default:
                // Pending (keep waiting), or an unexpected state: nothing is changed.
                break;
        }

        if (next is not null)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        await scope.CommitAsync(cancellationToken);
        return next;
    }

    private async Task<string> ApplyPaidAsync(
        ApplicationDbContext db,
        Payment payment,
        Appointment appointment,
        ProviderPaymentStatus status,
        string? forcedRefundReason,
        DateTime now,
        CancellationToken cancellationToken)
    {
        payment.VerifiedAt = now;
        payment.UpdatedAt = now;

        // BR-057: the provider's own amount and currency must equal the attempt's.
        if (status.Amount != payment.Amount
            || !string.Equals(status.Currency, payment.Currency, StringComparison.Ordinal))
        {
            return ToRefundPending(payment, DomainRules.PaymentStatusReasons.AmountMismatch);
        }

        var appointmentId = appointment.AppointmentID;
        var settled = await db.Payments.AsNoTracking().AnyAsync(
            item => item.AppointmentID == appointmentId && item.Purpose == Deposit
                && (item.Status == Succeeded || item.Status == Refunded) && item.PaymentID != payment.PaymentID,
            cancellationToken);
        var awaiting = AppointmentHold.IsPendingDeposit(appointment);
        var holdEnded = awaiting
            ? AppointmentHold.IsExpired(appointment, now)
            : now >= AppointmentHold.ExpiresAt(appointment.CreatedAt, appointment.StartsAt);

        if (forcedRefundReason is null && awaiting && !holdEnded && !settled)
        {
            payment.Status = Succeeded;
            await db.SaveChangesAsync(cancellationToken);
            if (!await AppointmentBookingService.TryTransitionStatusAsync(
                    db, appointment, AppointmentHold.PendingDepositStatus, AppointmentHold.BookedStatus, cancellationToken))
            {
                // Cannot happen under the appointment lock; never leave a settled deposit on an unconfirmed booking.
                throw new InvalidOperationException("The appointment changed while it was locked.");
            }

            return Succeeded;
        }

        var reason = forcedRefundReason
            ?? (settled || appointment.Status == AppointmentHold.BookedStatus
                ? DomainRules.PaymentStatusReasons.Duplicate
                : holdEnded ? DomainRules.PaymentStatusReasons.LateAfterHold
                : DomainRules.PaymentStatusReasons.AppointmentCancelled);

        // BR-052/BR-060: a late payment never confirms; its expired hold is released.
        if (reason == DomainRules.PaymentStatusReasons.LateAfterHold && awaiting)
        {
            await AppointmentBookingService.TryTransitionStatusAsync(
                db, appointment, AppointmentHold.PendingDepositStatus, AppointmentHold.CancelledStatus, cancellationToken);
        }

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

    /// <summary>
    /// Reverses a RefundPending deposit with its provider. Reversed only with a reversal reference; a
    /// failure counts an attempt; a simulator record loss is recorded once (option b). Returns the status after.
    /// </summary>
    private async Task<string?> ReverseAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        var current = await LoadAsync(paymentId, cancellationToken);
        if (current is null || !PaymentRecordLoss.IsAwaitingAutomaticReversal(current.Payment)
            || current.Payment.ProviderReference is not { } reference)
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
        await LockAsync(db, current.Payment.AppointmentID, paymentId, cancellationToken);
        var payment = await db.Payments.FirstAsync(item => item.PaymentID == paymentId, cancellationToken);
        if (!PaymentRecordLoss.IsAwaitingAutomaticReversal(payment))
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
        else if (!PaymentRecordLoss.TryMark(payment, provider, result, now))
        {
            // Failed, not supported, a real provider's missing record, or "reversed" without a reference:
            // never claimed as reversed. Counted, and retried later.
            payment.ReversalAttempts++;
            payment.UpdatedAt = now;
            _logger.LogWarning("FR-069: reversal of payment {PaymentId} not confirmed ({Code}).", paymentId, result.FailureCode ?? result.Outcome.ToString());
        }
        else
        {
            _logger.LogWarning("FR-069: simulator record of payment {PaymentId} is lost; kept RefundPending for manual reconciliation.", paymentId);
        }

        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return payment.Status;
    }

    // ------------------------------------------------------------------ attempt creation helpers

    private sealed record AttemptPlan(
        decimal Amount,
        string Currency,
        DateTimeOffset HoldDeadline,
        MealPlanResult<DepositAttemptView>? Failure);

    private async Task<AttemptPlan> PlanAttemptAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var appointment = await db.Appointments.AsNoTracking()
            .FirstOrDefaultAsync(item => item.AppointmentID == appointmentId, cancellationToken);
        var failure = appointment is null
            ? Fail(MealPlanOutcome.NotFound, DepositPaymentMessages.NotFound)
            : await RefusalAsync(db, appointment, UtcNow(), cancellationToken);
        await scope.CommitAsync(cancellationToken);
        if (failure is not null)
        {
            return new AttemptPlan(0, string.Empty, default, failure);
        }

        return new AttemptPlan(
            AppointmentBookingService.DepositOf(appointment!.ConsultationPriceSnapshot),
            appointment.ConsultationCurrency,
            new DateTimeOffset(DateTime.SpecifyKind(AppointmentHold.ExpiresAt(appointment.CreatedAt, appointment.StartsAt), DateTimeKind.Utc)),
            null);
    }

    /// <summary>Everything that stops a new attempt, checked before the checkout and again under the lock.</summary>
    private static async Task<MealPlanResult<DepositAttemptView>?> RefusalAsync(
        ApplicationDbContext db,
        Appointment appointment,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (appointment.Status == AppointmentHold.BookedStatus)
        {
            return Fail(MealPlanOutcome.Conflict, DepositPaymentMessages.AlreadyConfirmed);
        }

        if (!AppointmentHold.IsPendingDeposit(appointment))
        {
            return Fail(MealPlanOutcome.Conflict, DepositPaymentMessages.NotAwaitingDeposit);
        }

        if (AppointmentHold.IsExpired(appointment, now))
        {
            return Fail(MealPlanOutcome.Conflict, AppointmentHold.ExpiredMessage);
        }

        if (AppointmentBookingService.DepositOf(appointment.ConsultationPriceSnapshot) <= 0)
        {
            return Fail(MealPlanOutcome.InvalidRequest, DepositPaymentMessages.InvalidDeposit);
        }

        var id = appointment.AppointmentID;
        var payments = await db.Payments.AsNoTracking()
            .Where(item => item.AppointmentID == id && item.Purpose == Deposit)
            .Select(item => new { item.Status, item.AttemptExpiresAt })
            .ToListAsync(cancellationToken);
        if (payments.Any(item => item.Status is Succeeded or Refunded))
        {
            return Fail(MealPlanOutcome.Conflict, DepositPaymentMessages.AlreadyConfirmed);
        }

        if (payments.Any(item => item.Status == Pending))
        {
            return Fail(MealPlanOutcome.Conflict, DepositPaymentMessages.PreviousAttemptStillOpen);
        }

        // BR-059: FR-069 attempts (they carry AttemptExpiresAt), lost ones included.
        if (payments.Count(item => item.AttemptExpiresAt != null) >= MaxAttemptsPerAppointment)
        {
            return Fail(MealPlanOutcome.Conflict, DepositPaymentMessages.AttemptLimitReached);
        }

        return null;
    }

    private async Task<MealPlanResult<DepositAttemptView>?> RecordAttemptAsync(
        Guid userId,
        Guid appointmentId,
        Guid paymentId,
        string method,
        IPaymentProvider provider,
        ProviderCheckout checkout,
        AttemptPlan plan,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            await LockAsync(db, appointmentId, paymentId: null, cancellationToken);
            var appointment = await db.Appointments.AsNoTracking()
                .FirstOrDefaultAsync(item => item.AppointmentID == appointmentId, cancellationToken);
            var failure = appointment is null
                ? Fail(MealPlanOutcome.NotFound, DepositPaymentMessages.NotFound)
                : await RefusalAsync(db, appointment, UtcNow(), cancellationToken);
            if (failure is null
                && (AppointmentBookingService.DepositOf(appointment!.ConsultationPriceSnapshot) != plan.Amount
                    || appointment.ConsultationCurrency != plan.Currency))
            {
                failure = Fail(MealPlanOutcome.Conflict, DepositPaymentMessages.PreviousAttemptStillOpen);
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
                AppointmentID = appointmentId,
                Amount = plan.Amount,
                Currency = plan.Currency,
                Method = method,
                Purpose = Deposit,
                Provider = provider.Name,
                ProviderReference = checkout.ProviderReference,
                Status = Pending,
                AttemptExpiresAt = plan.HoldDeadline.UtcDateTime,
                CreatedAt = UtcNow(),
            });
            await db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception)
        {
            // A concurrent start won (UX_Payments_OnePendingDepositAttempt) or the database refused the
            // attempt (hold ended by its clock, appointment no longer awaiting a deposit).
            _logger.LogInformation("FR-069: attempt for appointment {AppointmentId} not recorded ({Reason}).", appointmentId, RefusalReason(exception) ?? "constraint");
            return RefusalReason(exception) == DomainRules.PaymentStatusReasons.LateAfterHold
                ? Fail(MealPlanOutcome.Conflict, AppointmentHold.ExpiredMessage)
                : Fail(MealPlanOutcome.Conflict, DepositPaymentMessages.PreviousAttemptStillOpen);
        }
    }

    private async Task TryCancelCheckoutAsync(IPaymentProvider provider, string reference, CancellationToken cancellationToken)
    {
        try
        {
            await provider.CancelCheckoutAsync(reference, cancellationToken);
        }
        catch (PaymentProviderUnavailableException)
        {
            // Never shown to the user and unrecorded here, so it can only expire unpaid at the hold deadline.
        }
    }

    // ------------------------------------------------------------------ reading

    private sealed record Loaded(Payment Payment, Appointment? Appointment, int OtherPaymentsBeingReturned = 0);

    private async Task<Loaded?> LoadAsync(Guid paymentId, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var payment = await scope.Db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(item => item.PaymentID == paymentId, cancellationToken);
        var appointment = payment?.AppointmentID is Guid appointmentId
            ? await scope.Db.Appointments.AsNoTracking()
                .FirstOrDefaultAsync(item => item.AppointmentID == appointmentId, cancellationToken)
            : null;
        // BR-060: other deposit payments of the same appointment still being returned stay visible.
        var othersBeingReturned = payment?.AppointmentID is Guid ownerAppointment
            ? await scope.Db.Payments.AsNoTracking()
                .CountAsync(
                    item => item.AppointmentID == ownerAppointment && item.Purpose == Deposit
                        && item.Status == RefundPending && item.PaymentID != paymentId,
                    cancellationToken)
            : 0;
        await scope.CommitAsync(cancellationToken);
        return payment is null ? null : new Loaded(payment, appointment, othersBeingReturned);
    }

    private async Task<Payment?> FindPendingAttemptAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var open = await scope.Db.Payments.AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.AppointmentID == appointmentId && item.Purpose == Deposit && item.Status == Pending
                    && item.ProviderReference != null,
                cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return open;
    }

    /// <summary>Ownership is checked under the user's own row-level security, like FR-063.</summary>
    private async Task<MealPlanResult<DepositAttemptView>?> CheckOwnerAsync(
        Guid userId,
        Guid appointmentId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var gate = await AppointmentBookingService.EnsureRegularUserAsync(scope.Db, userId, cancellationToken);
        var owned = gate is null && await scope.Db.Appointments.AsNoTracking()
            .AnyAsync(item => item.AppointmentID == appointmentId && item.UserID == userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        if (gate is not null)
        {
            return Fail(gate.Value);
        }

        return owned ? null : Fail(MealPlanOutcome.NotFound, DepositPaymentMessages.NotFound);
    }

    private sealed record OwnedAttempt(Payment? Payment, MealPlanResult<DepositAttemptView>? Failure);

    private async Task<OwnedAttempt> OwnedAttemptAsync(
        Guid userId,
        Guid appointmentId,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return new OwnedAttempt(null, Fail(MealPlanOutcome.Blocked, DepositPaymentMessages.TrustedUnavailable));
        }

        var owner = await CheckOwnerAsync(userId, appointmentId, cancellationToken);
        if (owner is not null)
        {
            return new OwnedAttempt(null, owner);
        }

        var loaded = await LoadAsync(paymentId, cancellationToken);
        if (loaded is null || loaded.Payment.AppointmentID != appointmentId || loaded.Payment.Purpose != Deposit)
        {
            return new OwnedAttempt(null, Fail(MealPlanOutcome.NotFound, DepositPaymentMessages.AttemptNotFound));
        }

        return new OwnedAttempt(loaded.Payment, null);
    }

    private async Task<MealPlanResult<DepositAttemptView>> ViewAsync(
        Guid paymentId,
        string? checkoutPath,
        CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(paymentId, cancellationToken);
        if (loaded is null)
        {
            return Fail(MealPlanOutcome.NotFound, DepositPaymentMessages.AttemptNotFound);
        }

        var payment = loaded.Payment;
        var provider = _catalog.ProviderNamed(payment.Provider);
        var isTest = provider?.IsTest ?? false;
        var recordLost = payment.RecordLostAt is not null;
        var notice = payment.Status switch
        {
            RefundPending when recordLost => DepositPaymentMessages.RecordLost,
            RefundPending => payment.StatusReason switch
            {
                "LateAfterHold" => DepositPaymentMessages.LatePayment,
                "Duplicate" => DepositPaymentMessages.DuplicatePayment,
                "AmountMismatch" => DepositPaymentMessages.AmountMismatchPayment,
                _ => DepositPaymentMessages.CancelledAppointmentPayment,
            },
            Reversed => DepositPaymentMessages.Returned,
            Failed => DepositPaymentMessages.Failed,
            _ => null,
        };

        return MealPlanResult<DepositAttemptView>.Ok(new DepositAttemptView(
            payment.PaymentID,
            payment.AppointmentID ?? Guid.Empty,
            payment.Method,
            payment.Provider,
            payment.Status,
            payment.StatusReason,
            payment.Amount,
            payment.Currency,
            payment.AttemptExpiresAt,
            payment.Status == Pending ? checkoutPath : null,
            isTest,
            isTest ? PaymentLabels.TestPayment : null,
            loaded.Appointment?.Status ?? string.Empty,
            recordLost,
            payment.Status == Reversed && isTest ? PaymentLabels.SimulatedReversal : null,
            notice,
            loaded.OtherPaymentsBeingReturned));
    }

    // ------------------------------------------------------------------ infrastructure

    private async Task<DepositCallbackOutcome> RecordCallbackAsync(
        string provider,
        string eventId,
        Guid? paymentId,
        DepositCallbackOutcome outcome,
        CancellationToken cancellationToken)
    {
        var stored = outcome switch
        {
            DepositCallbackOutcome.Applied => DomainRules.PaymentCallbackOutcomes.Applied,
            DepositCallbackOutcome.NoChange => DomainRules.PaymentCallbackOutcomes.NoChange,
            DepositCallbackOutcome.PaymentNotFound => DomainRules.PaymentCallbackOutcomes.PaymentNotFound,
            _ => DomainRules.PaymentCallbackOutcomes.Unverified,
        };

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            scope.Db.PaymentCallbackEvents.Add(new PaymentCallbackEvent
            {
                CallbackEventID = Guid.NewGuid(),
                Provider = provider,
                ProviderEventID = eventId,
                PaymentID = paymentId,
                Outcome = stored,
                ReceivedAt = UtcNow(),
            });
            await scope.Db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return outcome;
        }
        catch (DbUpdateException)
        {
            // UX_PaymentCallbackEvents_ProviderEvent: the same event was recorded concurrently.
            return DepositCallbackOutcome.Replay;
        }
    }

    /// <summary>Appointment row first, then the payment row: the same order everywhere, so no deadlock.</summary>
    private static async Task LockAsync(ApplicationDbContext db, Guid? appointmentId, Guid? paymentId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            return;
        }

        if (appointmentId is Guid appointmentKey)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM public.\"Appointments\" WHERE \"AppointmentID\" = {appointmentKey} FOR UPDATE",
                cancellationToken);
        }

        if (paymentId is Guid id)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM public.\"Payments\" WHERE \"PaymentID\" = {id} FOR UPDATE",
                cancellationToken);
        }
    }

    /// <summary>Maps a database refusal to the reason the payment is recorded for reversal; null if unrelated.</summary>
    internal static string? RefusalReason(Exception exception)
    {
        var message = string.Empty;
        for (var current = exception; current is not null; current = current.InnerException)
        {
            message += current.Message + "\n";
        }

        if (message.Contains("deposit_hold_expired", StringComparison.Ordinal)
            || message.Contains("appointment_not_awaiting_deposit", StringComparison.Ordinal))
        {
            return DomainRules.PaymentStatusReasons.LateAfterHold;
        }

        if (message.Contains("deposit_already_settled", StringComparison.Ordinal)
            || message.Contains("UX_Payments_OneSucceededDeposit", StringComparison.Ordinal))
        {
            return DomainRules.PaymentStatusReasons.Duplicate;
        }

        return null;
    }

    private DateTime UtcNow() => _clock.GetUtcNow().UtcDateTime;

    private static MealPlanResult<DepositAttemptView> Fail(MealPlanOutcome outcome, string? message = null) =>
        MealPlanResult<DepositAttemptView>.Fail(outcome, message);

    private static class PaymentStatusReasonsFor
    {
        public const string Superseded = "Superseded";
        public const string Abandoned = "Abandoned";
        public const string AppointmentCancelled = "AppointmentCancelled";
    }
}
