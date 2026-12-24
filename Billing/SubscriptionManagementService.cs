using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Admin;
using SmartNutrition.Data;
using SmartNutrition.Payments;

namespace SmartNutrition.Billing;

// FR-083 (proposed working label; owner-approved business rules in
// Docs/implementation/fr083-business-rules-proposal.md). Backend foundation only.
//
// Every method works on the database context it is given. Callers pass the trusted backend scope
// (ITrustedDatabase), because payment writes require the trusted login, and commit it after a success.
// Premium is granted only by ConfirmAsync after the provider itself reports the payment as Paid, or by a
// platform administrator's grant. Payments are simulated (FR-069 provider); no real money is involved.

public enum SubscriptionOutcome
{
    Ok,
    NotFound,
    NotEligible,
    Forbidden,
    Invalid,
    AlreadyPremium,
    CheckoutOpen,
    DeletionPending,
    Suspended,
    NothingToChange
}

public sealed record SubscriptionResult<T>(SubscriptionOutcome Outcome, T? Value = default, string? Code = null)
{
    public static SubscriptionResult<T> Ok(T value) => new(SubscriptionOutcome.Ok, value);

    public static SubscriptionResult<T> Fail(SubscriptionOutcome outcome, string code) => new(outcome, default, code);
}

public sealed record SubscriptionCheckout(
    Guid PaymentId,
    Guid SubscriptionId,
    bool IsRenewal,
    string CheckoutPath,
    DateTimeOffset ExpiresAt,
    decimal Amount,
    string Currency);

public sealed record SubscriptionConfirmation(
    string PaymentStatus,
    string? SubscriptionStatus,
    DateOnly? EndDate,
    bool AlreadyApplied);

/// <summary>An admin change and the audit entry the caller records in the same trusted scope.</summary>
public sealed record SubscriptionAdminChange(Guid SubscriptionId, DateOnly EndDate, AdminAuditEntryRequest Audit);

/// <summary>
/// What a platform administrator sees of one regular user's subscription (read only). Status: Free (never had
/// Premium), Active, RenewalCancelled (active, will not renew), Cancelled (ended early by an administrator) or
/// Expired. No payment id, provider reference, checkout link or amount paid.
/// </summary>
public sealed record AdminSubscriptionView(
    string Plan,
    string Status,
    DateOnly? StartDate,
    DateOnly? EndDate,
    bool RenewalCancelled,
    bool CanRenew,
    IReadOnlyList<AdminSubscriptionPeriodView> Periods);

/// <summary>
/// One history period. EndDate is the original scheduled end; EffectiveEndDate is when it actually ended (the
/// administrator's cancellation date in the user's calendar, if earlier), or null when the period was cancelled
/// before it started.
/// </summary>
public sealed record AdminSubscriptionPeriodView(
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly? EffectiveEndDate,
    bool EndedEarly,
    bool EndedBeforeStart,
    string Source);

public sealed record SubscriptionPeriodView(
    DateOnly StartDate,
    DateOnly EndDate,
    string Source,
    bool HasPayment);

public sealed class SubscriptionManagementOptions
{
    /// <summary>M3 / C6: purchases by suspended users are refused only when suspension is enforced.</summary>
    public bool SuspensionEnforced { get; set; }
}

public sealed class SubscriptionManagementService
{
    private const int MaxReasonLength = 500;

    private static readonly string[] OpenDeletionStatuses =
    [
        DeletionRequestStatuses.Unreviewed,
        DeletionRequestStatuses.Pending,
        DeletionRequestStatuses.Processing,
        "Failed"
    ];

    private readonly IPaymentProvider _provider;
    private readonly TimeProvider _clock;
    private readonly SubscriptionManagementOptions _options;

    public SubscriptionManagementService(
        IPaymentProvider provider,
        TimeProvider clock,
        SubscriptionManagementOptions? options = null)
    {
        _provider = provider;
        _clock = clock;
        _options = options ?? new SubscriptionManagementOptions();
    }

    /// <summary>D4: one calendar month, end date inclusive (31 Jan → 27 Feb in a 28-day February).</summary>
    public static DateOnly OneMonthEnd(DateOnly start) => start.AddMonths(1).AddDays(-1);

    /// <summary>D5: renewal is allowed during the 7 days that end on the subscription's end date.</summary>
    public static bool InRenewalWindow(DateOnly endDate, DateOnly today) =>
        today <= endDate && endDate.DayNumber - today.DayNumber < DomainRules.SubscriptionPricing.RenewalWindowDays;

    // ------------------------------------------------------------------ checkout (D1, D2, D5, D8, M1–M4)
    public async Task<SubscriptionResult<SubscriptionCheckout>> StartCheckoutAsync(
        ApplicationDbContext db,
        Guid userId,
        string method,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            return SubscriptionResult<SubscriptionCheckout>.Fail(SubscriptionOutcome.NotFound, "user_not_found");
        }

        if (!string.Equals(user.Role, "User", StringComparison.Ordinal))
        {
            return SubscriptionResult<SubscriptionCheckout>.Fail(SubscriptionOutcome.NotEligible, "only_regular_users_can_subscribe");
        }

        if (await HasOpenDeletionRequestAsync(db, userId, cancellationToken))
        {
            return SubscriptionResult<SubscriptionCheckout>.Fail(SubscriptionOutcome.DeletionPending, "deletion_pending");
        }

        if (_options.SuspensionEnforced
            && !string.Equals(user.AccountStatus, DomainRules.AccountStatuses.Active, StringComparison.Ordinal))
        {
            return SubscriptionResult<SubscriptionCheckout>.Fail(SubscriptionOutcome.Suspended, "account_suspended");
        }

        if (!DomainRules.PaymentMethods.All.Contains(method, StringComparer.Ordinal)
            || !_provider.SupportedMethods.Contains(method, StringComparer.Ordinal))
        {
            return SubscriptionResult<SubscriptionCheckout>.Fail(SubscriptionOutcome.Invalid, "unsupported_method");
        }

        // M4: one open subscription checkout per user.
        if (await db.Payments.AnyAsync(
                payment => payment.UserID == userId
                    && payment.Purpose == DomainRules.PaymentPurposes.Subscription
                    && payment.Status == DomainRules.PaymentStatuses.Pending,
                cancellationToken))
        {
            return SubscriptionResult<SubscriptionCheckout>.Fail(SubscriptionOutcome.CheckoutOpen, "checkout_already_open");
        }

        var now = _clock.GetUtcNow();
        var today = await TodayAsync(db, userId, now, cancellationToken);
        var active = await ActiveAsync(db, userId, cancellationToken);
        Subscription target;
        var isRenewal = false;
        if (active is not null && active.EndDate >= today)
        {
            if (!InRenewalWindow(active.EndDate, today))
            {
                return SubscriptionResult<SubscriptionCheckout>.Fail(SubscriptionOutcome.AlreadyPremium, "renewal_window_not_open");
            }

            target = active;
            isRenewal = true;
        }
        else
        {
            if (active is not null)
            {
                // C7: a lapsed subscription is closed as Expired before a new one starts (one-Active rule).
                active.Status = DomainRules.SubscriptionStatuses.Expired;
            }

            target = new Subscription
            {
                SubscriptionID = Guid.NewGuid(),
                UserID = userId,
                SubscriptionPlanID = DomainRules.Plans.Premium,
                StartDate = today,
                EndDate = today,
                Status = DomainRules.SubscriptionStatuses.Pending
            };
            db.Subscriptions.Add(target);
        }

        var paymentId = Guid.NewGuid();
        var expiresAt = now + DomainRules.SubscriptionPricing.CheckoutLifetime;
        var checkout = await _provider.CreateCheckoutAsync(
            new ProviderCheckoutRequest(
                paymentId,
                DomainRules.SubscriptionPricing.PremiumMonthlyAmount,
                DomainRules.SubscriptionPricing.Currency,
                method,
                expiresAt),
            cancellationToken);

        db.Payments.Add(new Payment
        {
            PaymentID = paymentId,
            UserID = userId,
            SubscriptionID = target.SubscriptionID,
            Amount = DomainRules.SubscriptionPricing.PremiumMonthlyAmount,
            Currency = DomainRules.SubscriptionPricing.Currency,
            Method = method,
            Purpose = DomainRules.PaymentPurposes.Subscription,
            Provider = _provider.Name,
            ProviderReference = checkout.ProviderReference,
            Status = DomainRules.PaymentStatuses.Pending,
            CreatedAt = now.UtcDateTime,
            AttemptExpiresAt = checkout.ExpiresAt.UtcDateTime
        });
        await db.SaveChangesAsync(cancellationToken);

        return SubscriptionResult<SubscriptionCheckout>.Ok(new SubscriptionCheckout(
            paymentId,
            target.SubscriptionID,
            isRenewal,
            checkout.CheckoutPath,
            checkout.ExpiresAt,
            DomainRules.SubscriptionPricing.PremiumMonthlyAmount,
            DomainRules.SubscriptionPricing.Currency));
    }

    // ------------------------------------------------------------------ activation (D8): provider is the only proof
    public async Task<SubscriptionResult<SubscriptionConfirmation>> ConfirmAsync(
        ApplicationDbContext db,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        var payment = await db.Payments.FirstOrDefaultAsync(
            item => item.PaymentID == paymentId && item.Purpose == DomainRules.PaymentPurposes.Subscription,
            cancellationToken);
        if (payment?.SubscriptionID is null || payment.UserID is null)
        {
            return SubscriptionResult<SubscriptionConfirmation>.Fail(SubscriptionOutcome.NotFound, "payment_not_found");
        }

        var subscription = await db.Subscriptions.FirstAsync(
            item => item.SubscriptionID == payment.SubscriptionID, cancellationToken);
        if (!string.Equals(payment.Status, DomainRules.PaymentStatuses.Pending, StringComparison.Ordinal))
        {
            // Idempotent: a repeated callback or status check changes nothing.
            return SubscriptionResult<SubscriptionConfirmation>.Ok(new SubscriptionConfirmation(
                payment.Status, subscription.Status, subscription.EndDate, AlreadyApplied: true));
        }

        var now = _clock.GetUtcNow();
        var status = await _provider.GetStatusAsync(payment.ProviderReference!, cancellationToken);
        switch (status.State)
        {
            case ProviderPaymentState.Paid:
                await ApplyPaidAsync(db, payment, subscription, status, now, cancellationToken);
                break;
            case ProviderPaymentState.Declined:
                Fail(payment, subscription, DomainRules.PaymentStatusReasons.Declined, now);
                break;
            case ProviderPaymentState.Cancelled:
                Fail(payment, subscription, DomainRules.PaymentStatusReasons.Abandoned, now);
                break;
            case ProviderPaymentState.Expired:
                Fail(payment, subscription, DomainRules.PaymentStatusReasons.Expired, now);
                break;
            default:
                // Still open at the provider: close it once the 15-minute checkout has passed (M4).
                if (payment.AttemptExpiresAt is DateTime expiry && now.UtcDateTime >= expiry)
                {
                    await _provider.CancelCheckoutAsync(payment.ProviderReference!, cancellationToken);
                    Fail(payment, subscription, DomainRules.PaymentStatusReasons.Expired, now);
                }

                break;
        }

        await db.SaveChangesAsync(cancellationToken);
        return SubscriptionResult<SubscriptionConfirmation>.Ok(new SubscriptionConfirmation(
            payment.Status, subscription.Status, subscription.EndDate, AlreadyApplied: false));
    }

    /// <summary>Checks every open subscription checkout past its expiry (background sweep).</summary>
    public async Task<int> ExpireStaleCheckoutsAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var due = await db.Payments
            .Where(item => item.Purpose == DomainRules.PaymentPurposes.Subscription
                && item.Status == DomainRules.PaymentStatuses.Pending
                && item.AttemptExpiresAt != null
                && item.AttemptExpiresAt <= now)
            .Select(item => item.PaymentID)
            .ToListAsync(cancellationToken);
        foreach (var paymentId in due)
        {
            await ConfirmAsync(db, paymentId, cancellationToken);
        }

        return due.Count;
    }

    private async Task ApplyPaidAsync(
        ApplicationDbContext db,
        Payment payment,
        Subscription subscription,
        ProviderPaymentStatus status,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        payment.VerifiedAt = now.UtcDateTime;
        payment.UpdatedAt = now.UtcDateTime;
        if (status.Amount != payment.Amount
            || !string.Equals(status.Currency, payment.Currency, StringComparison.Ordinal))
        {
            // Never activate on a mismatched amount; the FR-069 reversal path returns the money.
            payment.Status = DomainRules.PaymentStatuses.RefundPending;
            payment.StatusReason = DomainRules.PaymentStatusReasons.AmountMismatch;
            CancelIfPending(subscription);
            return;
        }

        var userId = payment.UserID!.Value;
        var today = await TodayAsync(db, userId, now, cancellationToken);
        if (string.Equals(subscription.Status, DomainRules.SubscriptionStatuses.Pending, StringComparison.Ordinal))
        {
            var otherActive = await db.Subscriptions.AnyAsync(
                item => item.UserID == userId
                    && item.SubscriptionID != subscription.SubscriptionID
                    && item.Status == DomainRules.SubscriptionStatuses.Active
                    && item.EndDate >= today,
                cancellationToken);
            if (otherActive)
            {
                payment.Status = DomainRules.PaymentStatuses.RefundPending;
                payment.StatusReason = DomainRules.PaymentStatusReasons.Duplicate;
                CancelIfPending(subscription);
                return;
            }

            await SaveSucceededPaymentFirstAsync(db, payment, cancellationToken);
            await ExpireLapsedAsync(db, userId, subscription.SubscriptionID, cancellationToken);
            subscription.StartDate = today;
            subscription.EndDate = OneMonthEnd(today);
            subscription.Status = DomainRules.SubscriptionStatuses.Active;
            AddPeriod(db, subscription.SubscriptionID, today, subscription.EndDate, payment.PaymentID, null, null, now);
        }
        else if (string.Equals(subscription.Status, DomainRules.SubscriptionStatuses.Active, StringComparison.Ordinal)
            && subscription.EndDate >= today)
        {
            // D5 early renewal: the same subscription gains one month; renewing undoes a cancellation (C1).
            await SaveSucceededPaymentFirstAsync(db, payment, cancellationToken);
            var start = subscription.EndDate.AddDays(1);
            subscription.EndDate = OneMonthEnd(start);
            subscription.UserCancelledAt = null;
            AddPeriod(db, subscription.SubscriptionID, start, subscription.EndDate, payment.PaymentID, null, null, now);
        }
        else
        {
            // The renewed subscription ended or was cancelled by an administrator before payment arrived.
            payment.Status = DomainRules.PaymentStatuses.RefundPending;
            payment.StatusReason = DomainRules.PaymentStatusReasons.LateAfterHold;
            return;
        }

        // The caller's SaveChanges writes the activation or renewal and the Paid period (second write).
    }

    /// <summary>
    /// H1: the database checks (protect_subscription_write, protect_subscription_period_write) require the payment
    /// to be Succeeded and verified when the subscription is activated and the Paid period inserted. EF does not
    /// promise the order of unrelated row writes in one SaveChanges, so the payment is written first. Both writes
    /// run in the caller's single trusted transaction (UserDatabaseScope): nothing is committed until the caller
    /// commits, and a later failure rolls the payment back too.
    /// </summary>
    private static async Task SaveSucceededPaymentFirstAsync(
        ApplicationDbContext db, Payment payment, CancellationToken cancellationToken)
    {
        payment.Status = DomainRules.PaymentStatuses.Succeeded;
        await db.SaveChangesAsync(cancellationToken);
    }

    private static void Fail(Payment payment, Subscription subscription, string reason, DateTimeOffset now)
    {
        payment.Status = DomainRules.PaymentStatuses.Failed;
        payment.StatusReason = reason;
        payment.UpdatedAt = now.UtcDateTime;
        CancelIfPending(subscription);
    }

    private static void CancelIfPending(Subscription subscription)
    {
        if (string.Equals(subscription.Status, DomainRules.SubscriptionStatuses.Pending, StringComparison.Ordinal))
        {
            subscription.Status = DomainRules.SubscriptionStatuses.Cancelled;
        }
    }

    // ------------------------------------------------------------------ user cancellation (D6, C1, C2)
    public async Task<SubscriptionResult<DateOnly>> CancelRenewalAsync(
        ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        await SetUserCancellationAsync(db, userId, cancel: true, cancellationToken);

    public async Task<SubscriptionResult<DateOnly>> UndoCancellationAsync(
        ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        await SetUserCancellationAsync(db, userId, cancel: false, cancellationToken);

    private async Task<SubscriptionResult<DateOnly>> SetUserCancellationAsync(
        ApplicationDbContext db, Guid userId, bool cancel, CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        var today = await TodayAsync(db, userId, now, cancellationToken);
        var active = await ActiveAsync(db, userId, cancellationToken);
        if (active is null || active.EndDate < today)
        {
            return SubscriptionResult<DateOnly>.Fail(SubscriptionOutcome.NotFound, "no_active_subscription");
        }

        if (cancel == (active.UserCancelledAt is not null))
        {
            return SubscriptionResult<DateOnly>.Fail(SubscriptionOutcome.NothingToChange, cancel ? "already_cancelled" : "not_cancelled");
        }

        // The row stays Active, so Premium lasts until EndDate (PlanAccess reads Active rows only).
        active.UserCancelledAt = cancel ? now.UtcDateTime : null;
        await db.SaveChangesAsync(cancellationToken);
        return SubscriptionResult<DateOnly>.Ok(active.EndDate);
    }

    // ------------------------------------------------------------------ administrator actions (D9, C3, C4)
    public async Task<SubscriptionResult<SubscriptionAdminChange>> AdminGrantAsync(
        ApplicationDbContext db, Guid adminId, Guid userId, string? reason, CancellationToken cancellationToken)
    {
        var check = await CheckAdminActionAsync(db, adminId, userId, reason, cancellationToken);
        if (check is not null)
        {
            return check;
        }

        var now = _clock.GetUtcNow();
        var today = await TodayAsync(db, userId, now, cancellationToken);
        var active = await ActiveAsync(db, userId, cancellationToken);
        Subscription target;
        DateOnly start;
        if (active is not null && active.EndDate >= today)
        {
            // C3: an existing Premium user gains one more month, recorded as Granted.
            target = active;
            start = active.EndDate.AddDays(1);
        }
        else
        {
            if (active is not null)
            {
                active.Status = DomainRules.SubscriptionStatuses.Expired;
            }

            start = today;
            target = new Subscription
            {
                SubscriptionID = Guid.NewGuid(),
                UserID = userId,
                SubscriptionPlanID = DomainRules.Plans.Premium,
                StartDate = today,
                Status = DomainRules.SubscriptionStatuses.Active
            };
            db.Subscriptions.Add(target);
        }

        var before = target.EndDate;
        target.EndDate = OneMonthEnd(start);
        AddPeriod(db, target.SubscriptionID, start, target.EndDate, null, adminId, reason!.Trim(), now);
        await db.SaveChangesAsync(cancellationToken);

        return SubscriptionResult<SubscriptionAdminChange>.Ok(new SubscriptionAdminChange(
            target.SubscriptionID,
            target.EndDate,
            Audit("user.subscription_grant", userId, reason,
                new JsonObject { ["endDate"] = before == default ? null : before.ToString("yyyy-MM-dd") },
                new JsonObject { ["endDate"] = target.EndDate.ToString("yyyy-MM-dd"), ["source"] = DomainRules.SubscriptionPeriodSources.Granted })));
    }

    public async Task<SubscriptionResult<SubscriptionAdminChange>> AdminCancelAsync(
        ApplicationDbContext db, Guid adminId, Guid userId, string? reason, CancellationToken cancellationToken)
    {
        var check = await CheckAdminActionAsync(db, adminId, userId, reason, cancellationToken);
        if (check is not null)
        {
            return check;
        }

        var today = await TodayAsync(db, userId, _clock.GetUtcNow(), cancellationToken);
        var active = await ActiveAsync(db, userId, cancellationToken);
        if (active is null || active.EndDate < today)
        {
            return SubscriptionResult<SubscriptionAdminChange>.Fail(SubscriptionOutcome.NotFound, "no_active_subscription");
        }

        // C4: immediate end, no refund. EndDate and the periods keep their scheduled ends (history shows the
        // effective end from AdminCancelledAt).
        active.Status = DomainRules.SubscriptionStatuses.Cancelled;
        active.AdminCancelledAt = _clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(cancellationToken);
        return SubscriptionResult<SubscriptionAdminChange>.Ok(new SubscriptionAdminChange(
            active.SubscriptionID,
            active.EndDate,
            Audit("user.subscription_cancel", userId, reason,
                new JsonObject { ["status"] = DomainRules.SubscriptionStatuses.Active },
                new JsonObject { ["status"] = DomainRules.SubscriptionStatuses.Cancelled })));
    }

    private static async Task<SubscriptionResult<SubscriptionAdminChange>?> CheckAdminActionAsync(
        ApplicationDbContext db, Guid adminId, Guid userId, string? reason, CancellationToken cancellationToken)
    {
        // Same order as before: role, own account, reason, then the target account.
        var caller = await CheckAdminCallerAsync(db, adminId, userId, cancellationToken);
        if (caller is { } callerFailure)
        {
            return SubscriptionResult<SubscriptionAdminChange>.Fail(callerFailure.Outcome, callerFailure.Code);
        }

        var trimmed = reason?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxReasonLength)
        {
            return SubscriptionResult<SubscriptionAdminChange>.Fail(SubscriptionOutcome.Invalid, "reason_required");
        }

        var target = await CheckAdminTargetAsync(db, userId, cancellationToken);
        return target is { } targetFailure
            ? SubscriptionResult<SubscriptionAdminChange>.Fail(targetFailure.Outcome, targetFailure.Code)
            : null;
    }

    private static async Task<(SubscriptionOutcome Outcome, string Code)?> CheckAdminCallerAsync(
        ApplicationDbContext db, Guid adminId, Guid userId, CancellationToken cancellationToken)
    {
        var admin = await db.Users.AsNoTracking().FirstOrDefaultAsync(item => item.UserID == adminId, cancellationToken);
        if (admin is null || !string.Equals(admin.Role, "Admin", StringComparison.Ordinal))
        {
            return (SubscriptionOutcome.Forbidden, "platform_admin_required");
        }

        return adminId == userId ? (SubscriptionOutcome.Forbidden, "cannot_act_on_own_account") : null;
    }

    private static async Task<(SubscriptionOutcome Outcome, string Code)?> CheckAdminTargetAsync(
        ApplicationDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        var target = await db.Users.AsNoTracking().FirstOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (target is null)
        {
            return (SubscriptionOutcome.NotFound, "user_not_found");
        }

        return string.Equals(target.Role, "User", StringComparison.Ordinal)
            ? null
            : (SubscriptionOutcome.NotEligible, "only_regular_users_can_subscribe");
    }

    /// <summary>
    /// Read only: one regular user's plan, dates, renewal state and Paid/Granted history for a platform
    /// administrator. The same caller and target checks as grant and cancel; never writes.
    /// </summary>
    public async Task<SubscriptionResult<AdminSubscriptionView>> AdminViewAsync(
        ApplicationDbContext db, Guid adminId, Guid userId, CancellationToken cancellationToken)
    {
        var failure = await CheckAdminCallerAsync(db, adminId, userId, cancellationToken)
            ?? await CheckAdminTargetAsync(db, userId, cancellationToken);
        if (failure is { } refused)
        {
            return SubscriptionResult<AdminSubscriptionView>.Fail(refused.Outcome, refused.Code);
        }

        var today = await TodayAsync(db, userId, _clock.GetUtcNow(), cancellationToken);
        var subscriptions = await db.Subscriptions.AsNoTracking()
            .Where(item => item.UserID == userId)
            .ToListAsync(cancellationToken);
        var ids = subscriptions.Select(item => item.SubscriptionID).ToList();
        var periods = await db.SubscriptionPeriods.AsNoTracking()
            .Where(period => ids.Contains(period.SubscriptionID))
            .OrderBy(period => period.StartDate)
            .Select(period => new { period.SubscriptionID, period.StartDate, period.EndDate, period.Source })
            .ToListAsync(cancellationToken);

        var active = subscriptions
            .Where(item => item.Status == DomainRules.SubscriptionStatuses.Active && item.EndDate >= today)
            .OrderByDescending(item => item.EndDate)
            .FirstOrDefault();
        // Only subscriptions that ever held a period count as past Premium (an unpaid checkout never did).
        var latestHeld = subscriptions
            .Where(item => periods.Any(period => period.SubscriptionID == item.SubscriptionID))
            .OrderByDescending(item => item.EndDate)
            .FirstOrDefault();

        // The administrator's cancellation date of each subscription, in the user's calendar.
        var cancelledOn = new Dictionary<Guid, DateOnly>();
        foreach (var item in subscriptions.Where(item => item.AdminCancelledAt is not null))
        {
            var at = new DateTimeOffset(DateTime.SpecifyKind(item.AdminCancelledAt!.Value, DateTimeKind.Utc));
            cancelledOn[item.SubscriptionID] = await TodayAsync(db, userId, at, cancellationToken);
        }

        string status;
        if (active is not null)
        {
            status = active.UserCancelledAt is null ? "Active" : "RenewalCancelled";
        }
        else if (latestHeld is null)
        {
            status = "Free";
        }
        else
        {
            status = latestHeld.Status == DomainRules.SubscriptionStatuses.Cancelled ? "Cancelled" : "Expired";
        }

        DateOnly? lastEnd = latestHeld is null
            ? null
            : cancelledOn.TryGetValue(latestHeld.SubscriptionID, out var latestCancelled) && latestCancelled < latestHeld.EndDate
                ? latestCancelled
                : latestHeld.EndDate;

        return SubscriptionResult<AdminSubscriptionView>.Ok(new AdminSubscriptionView(
            active is null ? "Free" : "Premium",
            status,
            active?.StartDate ?? latestHeld?.StartDate,
            active?.EndDate ?? lastEnd,
            active?.UserCancelledAt is not null,
            active is not null && InRenewalWindow(active.EndDate, today),
            periods.Select(period => EffectivePeriod(
                    period.StartDate,
                    period.EndDate,
                    period.Source,
                    cancelledOn.TryGetValue(period.SubscriptionID, out var on) ? on : null))
                .ToList()));
    }

    private static AdminSubscriptionPeriodView EffectivePeriod(DateOnly start, DateOnly end, string source, DateOnly? cancelledOn)
    {
        if (cancelledOn is not { } on || on >= end)
        {
            return new AdminSubscriptionPeriodView(start, end, end, false, false, source);
        }

        return on < start
            ? new AdminSubscriptionPeriodView(start, end, null, false, true, source)
            : new AdminSubscriptionPeriodView(start, end, on, true, false, source);
    }

    private static AdminAuditEntryRequest Audit(string action, Guid userId, string? reason, JsonObject before, JsonObject after)
    {
        after["reason"] = reason!.Trim();
        return new AdminAuditEntryRequest(action, DomainRules.AdminAudit.User, userId.ToString(), before, after);
    }

    // ------------------------------------------------------------------ history (D15, C8)
    public async Task<IReadOnlyList<SubscriptionPeriodView>> HistoryAsync(
        ApplicationDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        var ids = db.Subscriptions.Where(item => item.UserID == userId).Select(item => item.SubscriptionID);
        return await db.SubscriptionPeriods
            .Where(period => ids.Contains(period.SubscriptionID))
            .OrderBy(period => period.StartDate)
            .Select(period => new SubscriptionPeriodView(period.StartDate, period.EndDate, period.Source, period.PaymentID != null))
            .ToListAsync(cancellationToken);
    }

    // ------------------------------------------------------------------ helpers
    private static Task<Subscription?> ActiveAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        db.Subscriptions
            .Where(item => item.UserID == userId && item.Status == DomainRules.SubscriptionStatuses.Active)
            .OrderByDescending(item => item.EndDate)
            .FirstOrDefaultAsync(cancellationToken);

    private static async Task ExpireLapsedAsync(
        ApplicationDbContext db, Guid userId, Guid keep, CancellationToken cancellationToken)
    {
        var lapsed = await db.Subscriptions
            .Where(item => item.UserID == userId
                && item.SubscriptionID != keep
                && item.Status == DomainRules.SubscriptionStatuses.Active)
            .ToListAsync(cancellationToken);
        foreach (var item in lapsed)
        {
            item.Status = DomainRules.SubscriptionStatuses.Expired;
        }
    }

    private static Task<bool> HasOpenDeletionRequestAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        db.AccountDeletionRequests.AnyAsync(
            request => request.UserID == userId && OpenDeletionStatuses.Contains(request.Status),
            cancellationToken);

    private static async Task<DateOnly> TodayAsync(
        ApplicationDbContext db, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var timeZone = await db.UserProfiles
            .Where(profile => profile.UserID == userId)
            .Select(profile => profile.TimeZone)
            .FirstOrDefaultAsync(cancellationToken);
        return UserLocalCalendar.Today(now, timeZone);
    }

    private static void AddPeriod(
        ApplicationDbContext db,
        Guid subscriptionId,
        DateOnly start,
        DateOnly end,
        Guid? paymentId,
        Guid? grantedBy,
        string? reason,
        DateTimeOffset now) =>
        db.SubscriptionPeriods.Add(new SubscriptionPeriod
        {
            SubscriptionPeriodID = Guid.NewGuid(),
            SubscriptionID = subscriptionId,
            StartDate = start,
            EndDate = end,
            Source = paymentId is null ? DomainRules.SubscriptionPeriodSources.Granted : DomainRules.SubscriptionPeriodSources.Paid,
            PaymentID = paymentId,
            GrantedByUserID = grantedBy,
            Reason = reason,
            CreatedAt = now.UtcDateTime
        });
}
