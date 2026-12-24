using Microsoft.EntityFrameworkCore;
using SmartNutrition.Admin;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

// FR-083 (proposed) backend integration: subscription payments through the existing FR-069 provider callback
// route, payment failure and reversal cases, and the FR-077 suspension switch. In-memory only; simulated
// provider; no database, Supabase or real payment.
public class SubscriptionPaymentIntegrationTests
{
    private static readonly Guid UserId = Guid.Parse("b3000000-0000-4000-8000-000000000001");

    // ------------------------------------------------------------------ provider callback route

    [Fact]
    public async Task Verified_callback_activates_premium_only_after_the_provider_confirms_and_a_replay_changes_nothing()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        w.Provider.State = ProviderPaymentState.Paid;

        var outcome = await w.Deposits().HandleCallbackAsync(w.Provider.Name, Callback("evt-1", checkout.ReferenceHint, "Paid"), default);
        var replay = await w.Deposits().HandleCallbackAsync(w.Provider.Name, Callback("evt-1", checkout.ReferenceHint, "Paid"), default);

        Assert.Equal(DepositCallbackOutcome.Applied, outcome);
        Assert.Equal(DepositCallbackOutcome.Replay, replay);
        await using var db = w.Database();
        var payment = await db.Payments.SingleAsync();
        Assert.Equal(DomainRules.PaymentStatuses.Succeeded, payment.Status);
        Assert.NotNull(payment.VerifiedAt);
        Assert.Equal(DomainRules.SubscriptionStatuses.Active, (await db.Subscriptions.SingleAsync()).Status);
        Assert.Single(await db.SubscriptionPeriods.ToListAsync());
        Assert.Single(await db.PaymentCallbackEvents.ToListAsync());
    }

    [Fact]
    public async Task Duplicate_callback_with_a_new_event_id_does_not_extend_or_duplicate_premium()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        w.Provider.State = ProviderPaymentState.Paid;
        await w.Deposits().HandleCallbackAsync(w.Provider.Name, Callback("evt-1", checkout.ReferenceHint, "Paid"), default);

        var second = await w.Deposits().HandleCallbackAsync(w.Provider.Name, Callback("evt-2", checkout.ReferenceHint, "Paid"), default);

        Assert.Equal(DepositCallbackOutcome.NoChange, second);
        await using var db = w.Database();
        Assert.Single(await db.SubscriptionPeriods.ToListAsync());
        Assert.Equal(new DateOnly(2027, 1, 22), (await db.Subscriptions.SingleAsync()).EndDate);
    }

    [Fact]
    public async Task Callback_claiming_paid_is_not_trusted_when_the_provider_still_reports_pending()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();

        var outcome = await w.Deposits().HandleCallbackAsync(w.Provider.Name, Callback("evt-1", checkout.ReferenceHint, "Paid"), default);

        Assert.Equal(DepositCallbackOutcome.Unverified, outcome);
        await using var db = w.Database();
        Assert.Equal(DomainRules.PaymentStatuses.Pending, (await db.Payments.SingleAsync()).Status);
        Assert.Equal(DomainRules.SubscriptionStatuses.Pending, (await db.Subscriptions.SingleAsync()).Status);
        Assert.Empty(await db.SubscriptionPeriods.ToListAsync());
    }

    [Fact]
    public async Task Declined_payment_fails_with_a_reason_and_grants_nothing()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        w.Provider.State = ProviderPaymentState.Declined;

        var outcome = await w.Deposits().HandleCallbackAsync(w.Provider.Name, Callback("evt-1", checkout.ReferenceHint, "Declined"), default);

        Assert.Equal(DepositCallbackOutcome.Applied, outcome);
        await using var db = w.Database();
        var payment = await db.Payments.SingleAsync();
        Assert.Equal(DomainRules.PaymentStatuses.Failed, payment.Status);
        Assert.Equal(DomainRules.PaymentStatusReasons.Declined, payment.StatusReason);
        Assert.Equal(DomainRules.SubscriptionStatuses.Cancelled, (await db.Subscriptions.SingleAsync()).Status);
        Assert.Empty(await db.SubscriptionPeriods.ToListAsync());
    }

    [Fact]
    public async Task Without_subscription_operations_a_subscription_callback_is_not_applied()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        w.Provider.State = ProviderPaymentState.Paid;

        var outcome = await w.Deposits(withSubscriptions: false)
            .HandleCallbackAsync(w.Provider.Name, Callback("evt-1", checkout.ReferenceHint, "Paid"), default);

        Assert.Equal(DepositCallbackOutcome.PaymentNotFound, outcome);
        await using var db = w.Database();
        Assert.Equal(DomainRules.PaymentStatuses.Pending, (await db.Payments.SingleAsync()).Status);
    }

    [Fact]
    public async Task Provider_outage_during_a_callback_commits_nothing_and_records_no_event()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        var commitsBefore = w.Trusted.Commits;
        w.Provider.Unavailable = true;

        var outcome = await w.Deposits().HandleCallbackAsync(w.Provider.Name, Callback("evt-1", checkout.ReferenceHint, "Paid"), default);

        Assert.Equal(DepositCallbackOutcome.RetryLater, outcome);
        // Only the read-only lookup scope committed; no payment or subscription write and no callback event.
        Assert.Equal(commitsBefore + 1, w.Trusted.Commits);
        await using var db = w.Database();
        Assert.Equal(DomainRules.PaymentStatuses.Pending, (await db.Payments.SingleAsync()).Status);
        Assert.Empty(await db.PaymentCallbackEvents.ToListAsync());
    }

    // ------------------------------------------------------------------ amount, currency, verification

    [Theory]
    [InlineData(20.00, "USD")]
    [InlineData(25.00, "EUR")]
    public async Task Wrong_amount_or_currency_never_activates_and_the_payment_is_reversed(double amount, string currency)
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        w.Provider.State = ProviderPaymentState.Paid;
        w.Provider.PaidAmount = (decimal)amount;
        w.Provider.PaidCurrency = currency;

        var outcome = await w.Deposits().HandleCallbackAsync(w.Provider.Name, Callback("evt-1", checkout.ReferenceHint, "Paid"), default);

        Assert.Equal(DepositCallbackOutcome.Applied, outcome);
        await using var db = w.Database();
        var payment = await db.Payments.SingleAsync();
        Assert.Equal(DomainRules.PaymentStatuses.Reversed, payment.Status);
        Assert.Equal(DomainRules.PaymentStatusReasons.AmountMismatch, payment.StatusReason);
        Assert.Equal("rev-" + payment.ProviderReference, payment.ReversalReference);
        Assert.Equal(25.00m, payment.Amount);
        Assert.Equal("USD", payment.Currency);
        Assert.Equal(DomainRules.SubscriptionStatuses.Cancelled, (await db.Subscriptions.SingleAsync()).Status);
        Assert.Empty(await db.SubscriptionPeriods.ToListAsync());
        Assert.Equal(1, w.Provider.Reversals);
    }

    [Fact]
    public async Task Premium_is_never_granted_from_the_frontend_request_alone()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();

        // The app asks to confirm while the provider has not been paid.
        var result = await w.Operations.ConfirmAsync(UserId, checkout.PaymentId, default);

        Assert.Equal(SubscriptionOutcome.Ok, result.Outcome);
        Assert.Equal(DomainRules.PaymentStatuses.Pending, result.Value!.PaymentStatus);
        await using var db = w.Database();
        var payment = await db.Payments.SingleAsync();
        Assert.Null(payment.VerifiedAt);
        Assert.Equal("Free", (await w.Operations.OverviewAsync(UserId, default)).Status);
    }

    [Fact]
    public async Task A_failed_payment_cannot_later_become_succeeded()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        w.Provider.State = ProviderPaymentState.Declined;
        await w.Operations.ConfirmAsync(UserId, checkout.PaymentId, default);
        w.Provider.State = ProviderPaymentState.Paid;

        var later = await w.Deposits().HandleCallbackAsync(w.Provider.Name, Callback("evt-9", checkout.ReferenceHint, "Paid"), default);

        Assert.NotEqual(DepositCallbackOutcome.Applied, later);
        await using var db = w.Database();
        Assert.Equal(DomainRules.PaymentStatuses.Failed, (await db.Payments.SingleAsync()).Status);
        Assert.Empty(await db.SubscriptionPeriods.ToListAsync());
    }

    [Fact]
    public async Task Provider_outage_during_confirmation_commits_nothing()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        var commitsBefore = w.Trusted.Commits;
        w.Provider.Unavailable = true;

        await Assert.ThrowsAsync<PaymentProviderUnavailableException>(
            () => w.Operations.ConfirmAsync(UserId, checkout.PaymentId, default));

        Assert.Equal(commitsBefore, w.Trusted.Commits);
        await using var db = w.Database();
        Assert.Equal(DomainRules.PaymentStatuses.Pending, (await db.Payments.SingleAsync()).Status);
    }

    // ------------------------------------------------------------------ reversal handling

    [Fact]
    public async Task Unconfirmed_reversal_stays_refund_pending_and_the_sweeper_retries_it()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        w.Provider.State = ProviderPaymentState.Paid;
        w.Provider.PaidAmount = 10.00m;
        w.Provider.ReversalOutcome = ProviderReversalOutcome.Failed;

        await w.Deposits().HandleCallbackAsync(w.Provider.Name, Callback("evt-1", checkout.ReferenceHint, "Paid"), default);
        await using (var db = w.Database())
        {
            var payment = await db.Payments.SingleAsync();
            Assert.Equal(DomainRules.PaymentStatuses.RefundPending, payment.Status);
            Assert.Equal(1, payment.ReversalAttempts);
            Assert.Null(payment.ReversalReference);
            Assert.NotNull(payment.ProviderReference);
        }

        w.Provider.ReversalOutcome = ProviderReversalOutcome.Reversed;
        await w.Operations.ExpireStaleCheckoutsAsync(default);

        await using var after = w.Database();
        var reversed = await after.Payments.SingleAsync();
        Assert.Equal(DomainRules.PaymentStatuses.Reversed, reversed.Status);
        Assert.Equal(2, reversed.ReversalAttempts);
    }

    [Fact]
    public async Task Reversal_reported_without_a_reference_is_never_claimed_as_reversed()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        w.Provider.State = ProviderPaymentState.Paid;
        w.Provider.PaidCurrency = "EUR";
        w.Provider.OmitReversalReference = true;

        await w.Operations.ConfirmAsync(UserId, checkout.PaymentId, default);

        await using var db = w.Database();
        var payment = await db.Payments.SingleAsync();
        Assert.Equal(DomainRules.PaymentStatuses.RefundPending, payment.Status);
        Assert.Null(payment.ReversalReference);
    }

    [Fact]
    public async Task Reversal_is_not_repeated_once_the_payment_is_reversed()
    {
        var w = World.Create();
        var checkout = await w.CheckoutAsync();
        w.Provider.State = ProviderPaymentState.Paid;
        w.Provider.PaidAmount = 30.00m;
        await w.Operations.ConfirmAsync(UserId, checkout.PaymentId, default);

        await w.Operations.ReverseRefundAsync(checkout.PaymentId, w.Provider, default);
        await w.Operations.ExpireStaleCheckoutsAsync(default);

        Assert.Equal(1, w.Provider.Reversals);
    }

    // ------------------------------------------------------------------ suspension switch (FR-077)

    [Fact]
    public async Task Suspended_account_can_buy_while_the_existing_suspension_switch_is_off()
    {
        var w = World.Create(suspendUser: true, gate: new AdminAccountSuspensionGate(Enabled: false));

        var result = await w.Operations.CheckoutAsync(UserId, "Card", default);

        Assert.Equal(SubscriptionOutcome.Ok, result.Outcome);
    }

    [Fact]
    public async Task Suspended_account_is_refused_when_the_existing_suspension_switch_is_on()
    {
        var w = World.Create(suspendUser: true, gate: new AdminAccountSuspensionGate(Enabled: true));

        var result = await w.Operations.CheckoutAsync(UserId, "Card", default);

        Assert.Equal(SubscriptionOutcome.Suspended, result.Outcome);
        await using var db = w.Database();
        Assert.Empty(await db.Payments.ToListAsync());
        Assert.Empty(await db.Subscriptions.ToListAsync());
    }

    [Fact]
    public async Task Active_account_can_buy_when_the_switch_is_on_and_the_switch_defaults_to_off()
    {
        var on = World.Create(gate: new AdminAccountSuspensionGate(Enabled: true));
        Assert.Equal(SubscriptionOutcome.Ok, (await on.Operations.CheckoutAsync(UserId, "Card", default)).Outcome);

        // No gate registered (tests, builds without FR-077): enforcement stays off.
        var none = World.Create(suspendUser: true, gate: null);
        Assert.Equal(SubscriptionOutcome.Ok, (await none.Operations.CheckoutAsync(UserId, "Card", default)).Outcome);
    }

    [Fact]
    public void Operations_take_the_suspension_switch_from_the_registered_gate_not_a_separate_setting()
    {
        var constructor = Assert.Single(typeof(SubscriptionOperations).GetConstructors());
        Assert.Contains(constructor.GetParameters(), p => p.ParameterType == typeof(AdminAccountSuspensionGate));
        Assert.DoesNotContain(constructor.GetParameters(), p => p.ParameterType.Name.Contains("IOptions", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ helpers

    private static ProviderCallbackEnvelope Callback(string eventId, string reference, string claimed) =>
        new(new Dictionary<string, string> { ["event"] = eventId, ["state"] = claimed }, reference);

    private sealed record StartedCheckout(Guid PaymentId, string ReferenceHint);

    private sealed class World
    {
        private World(Func<ApplicationDbContext> database, CountingTrusted trusted, FakeProvider provider, SubscriptionOperations operations, Clock clock)
        {
            Database = database;
            Trusted = trusted;
            Provider = provider;
            Operations = operations;
            Clock = clock;
        }

        public Func<ApplicationDbContext> Database { get; }
        public CountingTrusted Trusted { get; }
        public FakeProvider Provider { get; }
        public SubscriptionOperations Operations { get; }
        public Clock Clock { get; }

        public static World Create(bool suspendUser = false, AdminAccountSuspensionGate? gate = null)
        {
            var name = "fr083-int-" + Guid.NewGuid();
            ApplicationDbContext Database() => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name).Options);
            using (var db = Database())
            {
                db.Database.EnsureCreated();
                db.Users.Add(new User
                {
                    UserID = UserId,
                    FullName = "Subscriber",
                    Email = "subscriber.int@example.test",
                    Role = "User",
                    AccountStatus = suspendUser ? DomainRules.AccountStatuses.Suspended : DomainRules.AccountStatuses.Active
                });
                db.SaveChanges();
            }

            var clock = new Clock(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
            var trusted = new CountingTrusted(Database);
            var provider = new FakeProvider();
            var operations = new SubscriptionOperations(
                trusted, new Providers(provider), new AdminAuditService(trusted, clock), clock, gate);
            return new World(Database, trusted, provider, operations, clock);
        }

        public DepositPaymentService Deposits(bool withSubscriptions = true) =>
            new(new NoUserDatabase(), Trusted, new PaymentMethodCatalog(PaymentMethodPlan.AllDisabled, [Provider]), Clock,
                logger: null, fees: null, subscriptions: withSubscriptions ? Operations : null);

        public async Task<StartedCheckout> CheckoutAsync()
        {
            var result = await Operations.CheckoutAsync(UserId, "Card", default);
            Assert.Equal(SubscriptionOutcome.Ok, result.Outcome);
            await using var db = Database();
            var reference = (await db.Payments.SingleAsync(p => p.PaymentID == result.Value!.PaymentId)).ProviderReference!;
            return new StartedCheckout(result.Value!.PaymentId, reference);
        }
    }

    private sealed class CountingTrusted(Func<ApplicationDbContext> database) : ITrustedDatabase
    {
        public int Commits { get; private set; }

        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(database(), _ =>
            {
                Commits++;
                return Task.CompletedTask;
            }));
    }

    private sealed class NoUserDatabase : IUserDatabase
    {
        public bool IsConfigured => false;

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The callback route must not use the user-scoped database.");
    }

    private sealed class Providers(IPaymentProvider provider) : ISubscriptionProviderSource
    {
        public IPaymentProvider? ProviderFor(string method) => provider.SupportedMethods.Contains(method) ? provider : null;

        public IPaymentProvider? ProviderNamed(string? providerName) => providerName == provider.Name ? provider : null;
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeProvider : IPaymentProvider
    {
        public ProviderPaymentState State { get; set; } = ProviderPaymentState.Pending;
        public decimal PaidAmount { get; set; } = 25.00m;
        public string PaidCurrency { get; set; } = "USD";
        public bool Unavailable { get; set; }
        public ProviderReversalOutcome ReversalOutcome { get; set; } = ProviderReversalOutcome.Reversed;
        public bool OmitReversalReference { get; set; }
        public int Reversals { get; private set; }
        public string Name => "Simulated";
        public bool IsTest => true;
        public IReadOnlyList<string> SupportedMethods { get; } = ["Card", "Whish", "OMT"];

        public Task<ProviderCheckout> CreateCheckoutAsync(ProviderCheckoutRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new ProviderCheckout("ref-" + request.PaymentId, "/pay/" + request.PaymentId, request.ExpiresAt));

        public Task<ProviderPaymentStatus> GetStatusAsync(string providerReference, CancellationToken cancellationToken)
        {
            if (Unavailable)
            {
                throw new PaymentProviderUnavailableException("simulated outage");
            }

            var paid = State == ProviderPaymentState.Paid;
            return Task.FromResult(new ProviderPaymentStatus(State, paid ? PaidAmount : null, paid ? PaidCurrency : null, null, null));
        }

        // Stands in for the signature and age checks: every envelope here counts as a verified callback.
        public ProviderCallbackReadResult ReadCallback(ProviderCallbackEnvelope envelope) =>
            new(ProviderCallbackReadStatus.Valid, new ProviderCallbackHint(
                envelope.Headers["event"], envelope.Body, envelope.Headers["state"], DateTimeOffset.UtcNow));

        public Task<string?> GetCheckoutPathAsync(string providerReference, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<bool> CancelCheckoutAsync(string providerReference, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<ProviderReversalResult> ReverseAsync(ProviderReversalRequest request, CancellationToken cancellationToken)
        {
            Reversals++;
            Assert.Equal(25.00m, request.Amount);
            Assert.Equal("USD", request.Currency);
            var reference = ReversalOutcome == ProviderReversalOutcome.Reversed && !OmitReversalReference
                ? "rev-" + request.ProviderReference
                : null;
            return Task.FromResult(new ProviderReversalResult(ReversalOutcome, reference, null, null));
        }
    }
}
