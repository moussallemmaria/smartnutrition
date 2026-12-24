using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SmartNutrition.Admin;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

// FR-083 (proposed) review finding H1: on a paid confirmation the Succeeded payment is written before the
// subscription activation/renewal and the Paid period, in the same trusted transaction, and nothing is committed
// if a later write fails.
//
// What these in-memory tests can and cannot prove: they record the order of SaveChanges calls the service makes
// and that the trusted scope is never committed after a failure. They do NOT run the PostgreSQL triggers, the
// deferred constraint trigger or a real transaction rollback (the in-memory provider has no transactions); those
// need the approved isolated-database verification.
public class SubscriptionActivationOrderTests
{
    private static readonly Guid UserId = Guid.Parse("b5000000-0000-4000-8000-000000000001");

    [Fact]
    public async Task New_subscription_writes_the_succeeded_payment_before_activation_and_the_paid_period()
    {
        var w = World.Create(renewal: false);

        var result = await w.Service.ConfirmAsync(w.Db, w.PaymentId, default);

        Assert.Equal(SubscriptionOutcome.Ok, result.Outcome);
        Assert.Equal(2, w.Saves.Count);
        // First write: only the payment, already Succeeded and verified.
        var first = Assert.Single(w.Saves[0]);
        Assert.Equal(("Payment", EntityState.Modified, "Succeeded"), (first.Type, first.State, first.Status));
        Assert.True(first.Verified);
        // Second write: the activation and the Paid period; the payment is not written again.
        Assert.Contains(w.Saves[1], entry => entry is { Type: "Subscription", State: EntityState.Modified, Status: "Active" });
        Assert.Contains(w.Saves[1], entry => entry is { Type: "SubscriptionPeriod", State: EntityState.Added });
        Assert.DoesNotContain(w.Saves[1], entry => entry.Type == "Payment");
    }

    [Fact]
    public async Task Renewal_writes_the_succeeded_payment_before_the_extension_and_the_paid_period()
    {
        var w = World.Create(renewal: true);

        await w.Service.ConfirmAsync(w.Db, w.PaymentId, default);

        Assert.Equal(2, w.Saves.Count);
        Assert.Equal("Payment", Assert.Single(w.Saves[0]).Type);
        Assert.Contains(w.Saves[1], entry => entry is { Type: "Subscription", State: EntityState.Modified });
        Assert.Contains(w.Saves[1], entry => entry is { Type: "SubscriptionPeriod", State: EntityState.Added });
    }

    [Fact]
    public async Task Refused_payments_are_written_once_and_never_activate()
    {
        var w = World.Create(renewal: false, paidAmount: 20.00m);

        await w.Service.ConfirmAsync(w.Db, w.PaymentId, default);

        var only = Assert.Single(w.Saves);
        Assert.Contains(only, entry => entry is { Type: "Payment", Status: "RefundPending" });
        Assert.DoesNotContain(only, entry => entry.Type == "SubscriptionPeriod");
        Assert.DoesNotContain(only, entry => entry is { Type: "Subscription", Status: "Active" });
    }

    [Fact]
    public async Task A_failure_after_the_payment_write_commits_nothing()
    {
        var w = World.Create(renewal: false, failOnSave: 2);
        var trusted = new CountingTrusted(w.Db);
        var operations = new SubscriptionOperations(trusted, new Providers(w.Provider), new AdminAuditService(trusted, w.Clock), w.Clock);

        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.ConfirmAsync(UserId, w.PaymentId, default));

        // The first write (payment only) happened inside the scope's transaction, the second (activation) was
        // attempted and failed, and the scope was never committed: on PostgreSQL the Succeeded payment is rolled
        // back with it.
        Assert.Equal(2, w.Saves.Count);
        Assert.Equal("Payment", Assert.Single(w.Saves[0]).Type);
        Assert.Equal(0, trusted.Commits);
    }

    [Fact]
    public async Task The_callback_route_commits_nothing_when_activation_fails()
    {
        var w = World.Create(renewal: false, failOnSave: 2);
        var trusted = new CountingTrusted(w.Db);
        var operations = new SubscriptionOperations(trusted, new Providers(w.Provider), new AdminAuditService(trusted, w.Clock), w.Clock);

        await Assert.ThrowsAsync<InvalidOperationException>(() => operations.ApplyProviderCheckAsync(w.PaymentId, w.Provider, default));

        Assert.Equal(0, trusted.Commits);
    }

    // ------------------------------------------------------------------ helpers

    private sealed record Saved(string Type, EntityState State, string? Status, bool Verified);

    private sealed class Recorder(int failOnSave) : SaveChangesInterceptor
    {
        public List<List<Saved>> Saves { get; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var entries = eventData.Context!.ChangeTracker.Entries()
                .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .Select(entry => new Saved(
                    entry.Metadata.ClrType.Name,
                    entry.State,
                    entry.Entity switch { Payment p => p.Status, Subscription s => s.Status, _ => null },
                    entry.Entity is Payment { VerifiedAt: not null }))
                .ToList();
            if (entries.Count > 0)
            {
                Saves.Add(entries);
                if (Saves.Count == failOnSave)
                {
                    throw new InvalidOperationException("simulated failure of the second write");
                }
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class World
    {
        public required ApplicationDbContext Db { get; init; }
        public required SubscriptionManagementService Service { get; init; }
        public required FakeProvider Provider { get; init; }
        public required Clock Clock { get; init; }
        public required Recorder Recorder { get; init; }
        public required Guid PaymentId { get; init; }

        public List<List<Saved>> Saves => Recorder.Saves;

        public static World Create(bool renewal, decimal paidAmount = 25.00m, int failOnSave = 0)
        {
            var name = "fr083-order-" + Guid.NewGuid();
            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name).Options;
            using (var seed = new ApplicationDbContext(options))
            {
                seed.Database.EnsureCreated();
                seed.Users.Add(new User { UserID = UserId, FullName = "Subscriber", Email = "order.user@example.test", Role = "User" });
                var subscriptionId = Guid.NewGuid();
                seed.Subscriptions.Add(new Subscription
                {
                    SubscriptionID = subscriptionId,
                    UserID = UserId,
                    SubscriptionPlanID = DomainRules.Plans.Premium,
                    StartDate = renewal ? new DateOnly(2026, 12, 1) : new DateOnly(2026, 12, 23),
                    EndDate = renewal ? new DateOnly(2026, 12, 28) : new DateOnly(2027, 1, 22),
                    Status = renewal ? DomainRules.SubscriptionStatuses.Active : DomainRules.SubscriptionStatuses.Pending
                });
                if (renewal)
                {
                    seed.SubscriptionPeriods.Add(new SubscriptionPeriod
                    {
                        SubscriptionPeriodID = Guid.NewGuid(),
                        SubscriptionID = subscriptionId,
                        StartDate = new DateOnly(2026, 12, 1),
                        EndDate = new DateOnly(2026, 12, 28),
                        Source = DomainRules.SubscriptionPeriodSources.Granted,
                        Reason = "Seed",
                        CreatedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)
                    });
                }

                seed.Payments.Add(new Payment
                {
                    PaymentID = PaymentIdFor(name),
                    UserID = UserId,
                    SubscriptionID = subscriptionId,
                    Amount = 25.00m,
                    Currency = "USD",
                    Method = "Card",
                    Purpose = DomainRules.PaymentPurposes.Subscription,
                    Provider = "Simulated",
                    ProviderReference = "ref-order",
                    Status = DomainRules.PaymentStatuses.Pending,
                    CreatedAt = new DateTime(2026, 12, 23, 9, 55, 0, DateTimeKind.Utc),
                    AttemptExpiresAt = new DateTime(2026, 12, 23, 10, 10, 0, DateTimeKind.Utc)
                });
                seed.SaveChanges();
            }

            var recorder = new Recorder(failOnSave);
            var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(name)
                .AddInterceptors(recorder)
                .Options);
            var clock = new Clock(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
            var provider = new FakeProvider(paidAmount);
            return new World
            {
                Db = db,
                Service = new SubscriptionManagementService(provider, clock),
                Provider = provider,
                Clock = clock,
                Recorder = recorder,
                PaymentId = PaymentIdFor(name)
            };
        }

        private static Guid PaymentIdFor(string name) =>
            new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(name)));
    }

    private sealed class CountingTrusted(ApplicationDbContext db) : ITrustedDatabase
    {
        public int Commits { get; private set; }

        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken)
        {
            // The recorded context is shared, so the test sees every write the operation makes.
            var scope = UserDatabaseScope.ForTests(db, _ =>
            {
                Commits++;
                return Task.CompletedTask;
            });
            return Task.FromResult(scope);
        }
    }

    private sealed class Providers(IPaymentProvider provider) : ISubscriptionProviderSource
    {
        public IPaymentProvider? ProviderFor(string method) => provider;

        public IPaymentProvider? ProviderNamed(string? providerName) => providerName == provider.Name ? provider : null;
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeProvider(decimal paidAmount) : IPaymentProvider
    {
        public string Name => "Simulated";
        public bool IsTest => true;
        public IReadOnlyList<string> SupportedMethods { get; } = ["Card"];

        public Task<ProviderCheckout> CreateCheckoutAsync(ProviderCheckoutRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderPaymentStatus> GetStatusAsync(string providerReference, CancellationToken cancellationToken) =>
            Task.FromResult(new ProviderPaymentStatus(ProviderPaymentState.Paid, paidAmount, "USD", null, null));

        public ProviderCallbackReadResult ReadCallback(ProviderCallbackEnvelope envelope) => throw new NotSupportedException();

        public Task<string?> GetCheckoutPathAsync(string providerReference, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<bool> CancelCheckoutAsync(string providerReference, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<ProviderReversalResult> ReverseAsync(ProviderReversalRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new ProviderReversalResult(ProviderReversalOutcome.Failed, null, null, "test"));
    }
}
