using Microsoft.EntityFrameworkCore;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

// FR-083 (proposed) backend foundation: simulated provider fake, in-memory database. No real money.
public class SubscriptionManagementServiceTests
{
    private static readonly Guid UserId = Guid.Parse("a1000000-0000-4000-8000-000000000001");
    private static readonly Guid AdminId = Guid.Parse("a1000000-0000-4000-8000-000000000002");
    private static readonly Guid DietitianId = Guid.Parse("a1000000-0000-4000-8000-000000000003");

    [Fact]
    public async Task Checkout_creates_a_pending_subscription_and_a_25_usd_payment_without_granting_premium()
    {
        var (db, provider, clock, service) = Setup();

        var result = await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.Ok, result.Outcome);
        var payment = await db.Payments.SingleAsync();
        Assert.Equal(25.00m, payment.Amount);
        Assert.Equal("USD", payment.Currency);
        Assert.Equal(DomainRules.PaymentPurposes.Subscription, payment.Purpose);
        Assert.Equal(DomainRules.PaymentStatuses.Pending, payment.Status);
        Assert.Equal(clock.GetUtcNow().UtcDateTime.AddMinutes(15), payment.AttemptExpiresAt);
        var subscription = await db.Subscriptions.SingleAsync();
        Assert.Equal(DomainRules.SubscriptionStatuses.Pending, subscription.Status);
        Assert.False(await IsPremiumAsync(db, clock));
        Assert.Equal(25.00m, provider.LastRequest!.Amount);
    }

    [Fact]
    public async Task Provider_confirmed_payment_activates_one_month_and_records_a_paid_period()
    {
        var (db, provider, clock, service) = Setup();
        var checkout = (await service.StartCheckoutAsync(db, UserId, "Whish", CancellationToken.None)).Value!;
        provider.State = ProviderPaymentState.Paid;

        var confirmed = await service.ConfirmAsync(db, checkout.PaymentId, CancellationToken.None);

        Assert.Equal(DomainRules.PaymentStatuses.Succeeded, confirmed.Value!.PaymentStatus);
        var subscription = await db.Subscriptions.SingleAsync();
        Assert.Equal(DomainRules.SubscriptionStatuses.Active, subscription.Status);
        Assert.Equal(new DateOnly(2026, 12, 23), subscription.StartDate);
        Assert.Equal(new DateOnly(2027, 1, 22), subscription.EndDate);
        var period = await db.SubscriptionPeriods.SingleAsync();
        Assert.Equal(DomainRules.SubscriptionPeriodSources.Paid, period.Source);
        Assert.Equal(checkout.PaymentId, period.PaymentID);
        Assert.True(await IsPremiumAsync(db, clock));
    }

    [Fact]
    public async Task Unpaid_status_check_never_activates_premium()
    {
        var (db, provider, clock, service) = Setup();
        var checkout = (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Value!;

        await service.ConfirmAsync(db, checkout.PaymentId, CancellationToken.None);

        Assert.Equal(DomainRules.PaymentStatuses.Pending, (await db.Payments.SingleAsync()).Status);
        Assert.False(await IsPremiumAsync(db, clock));
    }

    [Theory]
    [InlineData(ProviderPaymentState.Declined, "Declined")]
    [InlineData(ProviderPaymentState.Cancelled, "Abandoned")]
    [InlineData(ProviderPaymentState.Expired, "Expired")]
    public async Task Failed_payment_cancels_the_pending_subscription(ProviderPaymentState state, string reason)
    {
        var (db, provider, clock, service) = Setup();
        var checkout = (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Value!;
        provider.State = state;

        await service.ConfirmAsync(db, checkout.PaymentId, CancellationToken.None);

        var payment = await db.Payments.SingleAsync();
        Assert.Equal(DomainRules.PaymentStatuses.Failed, payment.Status);
        Assert.Equal(reason, payment.StatusReason);
        Assert.Equal(DomainRules.SubscriptionStatuses.Cancelled, (await db.Subscriptions.SingleAsync()).Status);
        Assert.False(await IsPremiumAsync(db, clock));
    }

    [Fact]
    public async Task Duplicate_callbacks_are_idempotent()
    {
        var (db, provider, _, service) = Setup();
        var checkout = (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Value!;
        provider.State = ProviderPaymentState.Paid;

        await service.ConfirmAsync(db, checkout.PaymentId, CancellationToken.None);
        var second = await service.ConfirmAsync(db, checkout.PaymentId, CancellationToken.None);

        Assert.True(second.Value!.AlreadyApplied);
        Assert.Single(await db.SubscriptionPeriods.ToListAsync());
        Assert.Equal(new DateOnly(2027, 1, 22), (await db.Subscriptions.SingleAsync()).EndDate);
    }

    [Fact]
    public async Task Mismatched_paid_amount_is_not_activated_and_goes_to_reversal()
    {
        var (db, provider, clock, service) = Setup();
        var checkout = (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Value!;
        provider.State = ProviderPaymentState.Paid;
        provider.PaidAmount = 2.50m;

        await service.ConfirmAsync(db, checkout.PaymentId, CancellationToken.None);

        var payment = await db.Payments.SingleAsync();
        Assert.Equal(DomainRules.PaymentStatuses.RefundPending, payment.Status);
        Assert.Equal(DomainRules.PaymentStatusReasons.AmountMismatch, payment.StatusReason);
        Assert.False(await IsPremiumAsync(db, clock));
    }

    [Fact]
    public async Task Open_checkout_expires_after_15_minutes_and_is_closed_with_the_provider()
    {
        var (db, provider, clock, service) = Setup();
        await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(16));

        var swept = await service.ExpireStaleCheckoutsAsync(db, CancellationToken.None);

        Assert.Equal(1, swept);
        Assert.Equal(1, provider.Cancelled);
        Assert.Equal(DomainRules.PaymentStatuses.Failed, (await db.Payments.SingleAsync()).Status);
        Assert.Equal(DomainRules.SubscriptionStatuses.Cancelled, (await db.Subscriptions.SingleAsync()).Status);
    }

    [Fact]
    public async Task Only_one_open_checkout_and_only_regular_users_may_buy()
    {
        var (db, _, _, service) = Setup();
        await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.CheckoutOpen, (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Outcome);
        Assert.Equal(SubscriptionOutcome.NotEligible, (await service.StartCheckoutAsync(db, DietitianId, "Card", CancellationToken.None)).Outcome);
        Assert.Equal(SubscriptionOutcome.NotEligible, (await service.StartCheckoutAsync(db, AdminId, "Card", CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task No_checkout_while_account_deletion_is_pending()
    {
        var (db, _, _, service) = Setup();
        db.AccountDeletionRequests.Add(new AccountDeletionRequest
        {
            DeletionRequestID = Guid.NewGuid(),
            UserID = UserId,
            Status = DeletionRequestStatuses.Pending
        });
        await db.SaveChangesAsync();

        var result = await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.DeletionPending, result.Outcome);
        Assert.Empty(await db.Payments.ToListAsync());
    }

    [Fact]
    public async Task Suspended_user_is_refused_only_when_suspension_is_enforced()
    {
        var (db, provider, clock, _) = Setup();
        (await db.Users.SingleAsync(user => user.UserID == UserId)).AccountStatus = DomainRules.AccountStatuses.Suspended;
        await db.SaveChangesAsync();

        var enforced = new SubscriptionManagementService(provider, clock, new SubscriptionManagementOptions { SuspensionEnforced = true });
        var off = new SubscriptionManagementService(provider, clock);

        Assert.Equal(SubscriptionOutcome.Suspended, (await enforced.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Outcome);
        Assert.Equal(SubscriptionOutcome.Ok, (await off.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Renewal_is_refused_outside_the_7_day_window_and_extends_the_same_subscription_inside_it()
    {
        var (db, provider, clock, service) = Setup();
        var first = (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Value!;
        provider.State = ProviderPaymentState.Paid;
        await service.ConfirmAsync(db, first.PaymentId, CancellationToken.None);

        provider.State = ProviderPaymentState.Pending;
        Assert.Equal(SubscriptionOutcome.AlreadyPremium, (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Outcome);

        clock.Advance(TimeSpan.FromDays(25)); // 17 Jan, end date 22 Jan: inside the window
        var renewal = (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Value!;
        Assert.True(renewal.IsRenewal);
        Assert.Equal(first.SubscriptionId, renewal.SubscriptionId);
        provider.State = ProviderPaymentState.Paid;
        await service.ConfirmAsync(db, renewal.PaymentId, CancellationToken.None);

        var subscription = await db.Subscriptions.SingleAsync();
        Assert.Equal(new DateOnly(2027, 2, 22), subscription.EndDate);
        Assert.Equal(2, await db.SubscriptionPeriods.CountAsync());
    }

    [Fact]
    public async Task Purchase_after_expiry_closes_the_old_subscription_as_expired()
    {
        var (db, provider, clock, service) = Setup();
        var first = (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Value!;
        provider.State = ProviderPaymentState.Paid;
        await service.ConfirmAsync(db, first.PaymentId, CancellationToken.None);
        clock.Advance(TimeSpan.FromDays(40));
        Assert.False(await IsPremiumAsync(db, clock));

        provider.State = ProviderPaymentState.Pending;
        var second = (await service.StartCheckoutAsync(db, UserId, "OMT", CancellationToken.None)).Value!;

        Assert.False(second.IsRenewal);
        Assert.Equal(DomainRules.SubscriptionStatuses.Expired, (await db.Subscriptions.SingleAsync(item => item.SubscriptionID == first.SubscriptionId)).Status);
        Assert.Equal(DomainRules.SubscriptionStatuses.Pending, (await db.Subscriptions.SingleAsync(item => item.SubscriptionID == second.SubscriptionId)).Status);
        Assert.Equal(0, await db.Subscriptions.CountAsync(item => item.Status == DomainRules.SubscriptionStatuses.Active));
    }

    [Fact]
    public async Task User_cancellation_keeps_premium_until_the_end_date_and_can_be_undone()
    {
        var (db, provider, clock, service) = Setup();
        var checkout = (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Value!;
        provider.State = ProviderPaymentState.Paid;
        await service.ConfirmAsync(db, checkout.PaymentId, CancellationToken.None);

        var cancelled = await service.CancelRenewalAsync(db, UserId, CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.Ok, cancelled.Outcome);
        var subscription = await db.Subscriptions.SingleAsync();
        Assert.Equal(DomainRules.SubscriptionStatuses.Active, subscription.Status);
        Assert.NotNull(subscription.UserCancelledAt);
        Assert.True(await IsPremiumAsync(db, clock));

        Assert.Equal(SubscriptionOutcome.Ok, (await service.UndoCancellationAsync(db, UserId, CancellationToken.None)).Outcome);
        Assert.Null((await db.Subscriptions.SingleAsync()).UserCancelledAt);
    }

    [Fact]
    public async Task Admin_grant_needs_a_platform_admin_and_a_reason_and_never_the_admins_own_account()
    {
        var (db, _, _, service) = Setup();

        Assert.Equal(SubscriptionOutcome.Forbidden, (await service.AdminGrantAsync(db, DietitianId, UserId, "support", CancellationToken.None)).Outcome);
        Assert.Equal(SubscriptionOutcome.Invalid, (await service.AdminGrantAsync(db, AdminId, UserId, "  ", CancellationToken.None)).Outcome);
        Assert.Equal(SubscriptionOutcome.Forbidden, (await service.AdminGrantAsync(db, AdminId, AdminId, "self", CancellationToken.None)).Outcome);
        Assert.Empty(await db.Subscriptions.ToListAsync());
    }

    [Fact]
    public async Task Admin_grant_gives_one_granted_month_and_extends_an_existing_premium_month()
    {
        var (db, provider, clock, service) = Setup();

        var grant = await service.AdminGrantAsync(db, AdminId, UserId, "Support compensation", CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.Ok, grant.Outcome);
        Assert.Equal(new DateOnly(2027, 1, 22), grant.Value!.EndDate);
        Assert.Equal("user.subscription_grant", grant.Value.Audit.Action);
        Assert.Equal("Support compensation", grant.Value.Audit.After!["reason"]!.GetValue<string>());
        Assert.True(await IsPremiumAsync(db, clock));

        var again = await service.AdminGrantAsync(db, AdminId, UserId, "Second month", CancellationToken.None);
        Assert.Equal(new DateOnly(2027, 2, 22), again.Value!.EndDate);
        Assert.Single(await db.Subscriptions.ToListAsync());
        var periods = await service.HistoryAsync(db, UserId, CancellationToken.None);
        Assert.Equal(2, periods.Count);
        Assert.All(periods, period => Assert.Equal(DomainRules.SubscriptionPeriodSources.Granted, period.Source));
    }

    [Fact]
    public async Task Admin_cancellation_ends_premium_immediately_with_an_audited_reason()
    {
        var (db, provider, clock, service) = Setup();
        var checkout = (await service.StartCheckoutAsync(db, UserId, "Card", CancellationToken.None)).Value!;
        provider.State = ProviderPaymentState.Paid;
        await service.ConfirmAsync(db, checkout.PaymentId, CancellationToken.None);

        var cancelled = await service.AdminCancelAsync(db, AdminId, UserId, "Chargeback review", CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.Ok, cancelled.Outcome);
        Assert.Equal("user.subscription_cancel", cancelled.Value!.Audit.Action);
        Assert.False(await IsPremiumAsync(db, clock));
        Assert.Equal(DomainRules.PaymentStatuses.Succeeded, (await db.Payments.SingleAsync()).Status); // no refund
    }

    [Fact]
    public void One_month_end_is_inclusive_and_clamped_to_short_months()
    {
        Assert.Equal(new DateOnly(2027, 1, 22), SubscriptionManagementService.OneMonthEnd(new DateOnly(2026, 12, 23)));
        Assert.Equal(new DateOnly(2027, 2, 27), SubscriptionManagementService.OneMonthEnd(new DateOnly(2027, 1, 31)));
        Assert.True(SubscriptionManagementService.InRenewalWindow(new DateOnly(2027, 1, 22), new DateOnly(2027, 1, 16)));
        Assert.False(SubscriptionManagementService.InRenewalWindow(new DateOnly(2027, 1, 22), new DateOnly(2027, 1, 15)));
        Assert.False(SubscriptionManagementService.InRenewalWindow(new DateOnly(2027, 1, 22), new DateOnly(2027, 1, 23)));
    }

    private static (ApplicationDbContext Db, FakeProvider Provider, FakeClock Clock, SubscriptionManagementService Service) Setup()
    {
        var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase("fr083-" + Guid.NewGuid())
            .Options);
        db.Database.EnsureCreated(); // seeds plans and entitlements
        db.Users.AddRange(
            new User { UserID = UserId, FullName = "Subscriber", Email = "subscriber@example.test", Role = "User" },
            new User { UserID = AdminId, FullName = "Admin", Email = "admin@example.test", Role = "Admin" },
            new User { UserID = DietitianId, FullName = "Dietitian", Email = "dietitian@example.test", Role = "Dietitian" });
        db.SaveChanges();
        var provider = new FakeProvider();
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
        return (db, provider, clock, new SubscriptionManagementService(provider, clock));
    }

    private static async Task<bool> IsPremiumAsync(ApplicationDbContext db, FakeClock clock)
    {
        var access = await PlanAccess.LoadAsync(db, UserId, UserLocalCalendar.Today(clock.GetUtcNow(), null), CancellationToken.None);
        return access.IsPremium;
    }

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeProvider : IPaymentProvider
    {
        public ProviderPaymentState State { get; set; } = ProviderPaymentState.Pending;
        public decimal? PaidAmount { get; set; }
        public ProviderCheckoutRequest? LastRequest { get; private set; }
        public int Cancelled { get; private set; }

        public string Name => "Simulator";
        public bool IsTest => true;
        public IReadOnlyList<string> SupportedMethods { get; } = ["Card", "Whish", "OMT"];

        public Task<ProviderCheckout> CreateCheckoutAsync(ProviderCheckoutRequest request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new ProviderCheckout("ref-" + request.PaymentId, "/checkout/" + request.PaymentId, request.ExpiresAt));
        }

        public Task<ProviderPaymentStatus> GetStatusAsync(string providerReference, CancellationToken cancellationToken) =>
            Task.FromResult(new ProviderPaymentStatus(
                State,
                State == ProviderPaymentState.Paid ? PaidAmount ?? 25.00m : null,
                State == ProviderPaymentState.Paid ? "USD" : null,
                null,
                null));

        public Task<bool> CancelCheckoutAsync(string providerReference, CancellationToken cancellationToken)
        {
            Cancelled++;
            return Task.FromResult(true);
        }

        public Task<string?> GetCheckoutPathAsync(string providerReference, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(null);

        public ProviderCallbackReadResult ReadCallback(ProviderCallbackEnvelope envelope) =>
            throw new NotSupportedException();

        public Task<ProviderReversalResult> ReverseAsync(ProviderReversalRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
