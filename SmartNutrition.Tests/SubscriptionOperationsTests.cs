using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Billing;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

// FR-083 (proposed) API layer: trusted-scope operations, controllers and the checkout sweeper. In-memory only.
public class SubscriptionOperationsTests
{
    private static readonly Guid UserId = Guid.Parse("b2000000-0000-4000-8000-000000000001");
    private static readonly Guid OtherUserId = Guid.Parse("b2000000-0000-4000-8000-000000000004");
    private static readonly Guid AdminId = Guid.Parse("b2000000-0000-4000-8000-000000000002");
    private static readonly Guid DietitianId = Guid.Parse("b2000000-0000-4000-8000-000000000003");

    [Fact]
    public async Task Checkout_and_provider_confirmation_commit_premium_through_the_trusted_scope()
    {
        var (operations, trusted, provider, _) = Setup();

        var checkout = await operations.CheckoutAsync(UserId, "Card", CancellationToken.None);
        provider.State = ProviderPaymentState.Paid;
        var confirm = await operations.ConfirmAsync(UserId, checkout.Value!.PaymentId, CancellationToken.None);
        var overview = await operations.OverviewAsync(UserId, CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.Ok, confirm.Outcome);
        Assert.Equal(2, trusted.Commits);
        Assert.Equal("Premium", overview.Status);
        Assert.Equal(25.00m, overview.Price);
        Assert.Equal(DomainRules.SubscriptionPeriodSources.Paid, Assert.Single(overview.Periods).Source);
    }

    [Fact]
    public async Task A_user_cannot_confirm_someone_elses_checkout()
    {
        var (operations, _, provider, _) = Setup();
        var checkout = await operations.CheckoutAsync(UserId, "Card", CancellationToken.None);
        provider.State = ProviderPaymentState.Paid;

        var result = await operations.ConfirmAsync(OtherUserId, checkout.Value!.PaymentId, CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.NotFound, result.Outcome);
        Assert.Equal("Free", (await operations.OverviewAsync(UserId, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Unsupported_method_commits_nothing()
    {
        var (operations, trusted, _, database) = Setup();

        var result = await operations.CheckoutAsync(UserId, "Cash", CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.Invalid, result.Outcome);
        Assert.Equal(0, trusted.Commits);
        await using var db = database();
        Assert.Empty(await db.Payments.ToListAsync());
    }

    [Fact]
    public async Task Admin_grant_and_its_audit_entry_commit_together()
    {
        var (operations, trusted, _, database) = Setup();

        var result = await operations.AdminGrantAsync(AdminActor.ForTests(AdminId), UserId, "Support compensation", CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.Ok, result.Outcome);
        Assert.Equal(1, trusted.Commits);
        await using var db = database();
        var entry = Assert.Single(await db.AdminAuditLog.ToListAsync());
        Assert.Equal("user.subscription_grant", entry.Action);
        Assert.Equal(AdminId, entry.ActorUserID);
    }

    [Fact]
    public async Task Non_admin_grant_is_refused_without_a_subscription_or_audit_entry()
    {
        var (operations, trusted, _, database) = Setup();

        var result = await operations.AdminGrantAsync(AdminActor.ForTests(DietitianId), UserId, "x", CancellationToken.None);

        Assert.Equal(SubscriptionOutcome.Forbidden, result.Outcome);
        Assert.Equal(0, trusted.Commits);
        await using var db = database();
        Assert.Empty(await db.Subscriptions.ToListAsync());
        Assert.Empty(await db.AdminAuditLog.ToListAsync());
    }

    [Fact]
    public async Task Background_expiry_closes_stale_checkouts_through_the_sweeper()
    {
        var (operations, _, provider, database) = Setup();
        await operations.CheckoutAsync(UserId, "Card", CancellationToken.None);
        var services = new ServiceCollection();
        services.AddScoped(_ => operations);
        await using var root = services.BuildServiceProvider();
        provider.Clock.Advance(TimeSpan.FromMinutes(16));

        var swept = await SubscriptionCheckoutSweeper.RunOnceAsync(
            root.GetRequiredService<IServiceScopeFactory>(), NullLogger.Instance, CancellationToken.None);

        Assert.Equal(1, swept);
        await using var db = database();
        Assert.Equal(DomainRules.PaymentStatuses.Failed, (await db.Payments.SingleAsync()).Status);
        Assert.Equal(DomainRules.SubscriptionStatuses.Cancelled, (await db.Subscriptions.SingleAsync()).Status);
    }

    [Fact]
    public async Task Sweeper_checks_nothing_without_the_trusted_connection()
    {
        var (operations, _, _, _) = Setup(trustedConfigured: false);

        Assert.Equal(0, await operations.ExpireStaleCheckoutsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Controllers_refuse_anonymous_callers_and_map_outcomes()
    {
        var (operations, _, _, _) = Setup();
        var anonymous = new PremiumSubscriptionController(operations, NullLogger<PremiumSubscriptionController>.Instance)
        {
            ControllerContext = Context(new ClaimsPrincipal(new ClaimsIdentity()))
        };
        Assert.IsType<UnauthorizedResult>(await anonymous.Checkout(new SubscriptionCheckoutRequest("Card"), CancellationToken.None));

        var dietitianAsAdmin = new AdminSubscriptionController(operations, NullLogger<AdminSubscriptionController>.Instance)
        {
            ControllerContext = Context(Principal(DietitianId))
        };
        var refused = Assert.IsType<ObjectResult>(await dietitianAsAdmin.Grant(UserId, new SubscriptionAdminRequest("x"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, refused.StatusCode);

        var admin = new AdminSubscriptionController(operations, NullLogger<AdminSubscriptionController>.Instance)
        {
            ControllerContext = Context(Principal(AdminId))
        };
        var self = Assert.IsType<ObjectResult>(await admin.Grant(AdminId, new SubscriptionAdminRequest("self"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, self.StatusCode);
        var noReason = Assert.IsType<ObjectResult>(await admin.Grant(UserId, new SubscriptionAdminRequest(null), CancellationToken.None));
        Assert.Equal(StatusCodes.Status400BadRequest, noReason.StatusCode);

        var user = new PremiumSubscriptionController(operations, NullLogger<PremiumSubscriptionController>.Instance)
        {
            ControllerContext = Context(Principal(UserId))
        };
        Assert.IsType<OkObjectResult>(await user.Checkout(new SubscriptionCheckoutRequest("Card"), CancellationToken.None));
        var second = Assert.IsType<ObjectResult>(await user.Checkout(new SubscriptionCheckoutRequest("Card"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Controllers_answer_503_without_the_trusted_connection()
    {
        var (operations, _, _, _) = Setup(trustedConfigured: false);
        var user = new PremiumSubscriptionController(operations, NullLogger<PremiumSubscriptionController>.Instance)
        {
            ControllerContext = Context(Principal(UserId))
        };

        var result = Assert.IsType<ObjectResult>(await user.Overview(CancellationToken.None));

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, result.StatusCode);
    }

    [Fact]
    public async Task Nfr008_a_payment_outage_answers_503_and_changes_nothing_then_works_again()
    {
        var (operations, trusted, provider, database) = Setup();
        var user = new PremiumSubscriptionController(operations, NullLogger<PremiumSubscriptionController>.Instance)
        {
            ControllerContext = Context(Principal(UserId))
        };

        provider.Down = true;
        var refused = Assert.IsType<ObjectResult>(await user.Checkout(new SubscriptionCheckoutRequest("Card"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, refused.StatusCode);
        Assert.Contains("Try again", Assert.IsType<ProblemDetails>(refused.Value).Title);
        Assert.Equal("30", user.Response.Headers.RetryAfter.ToString());
        Assert.Equal(0, trusted.Commits);

        provider.Down = false;
        var checkout = await operations.CheckoutAsync(UserId, "Card", CancellationToken.None);
        provider.Down = true;
        var notChecked = Assert.IsType<ObjectResult>(await user.Confirm(checkout.Value!.PaymentId, CancellationToken.None));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, notChecked.StatusCode);
        await using (var db = database())
        {
            Assert.Equal(DomainRules.PaymentStatuses.Pending, (await db.Payments.SingleAsync()).Status);
        }

        provider.Down = false;
        provider.State = ProviderPaymentState.Paid;
        Assert.IsType<OkObjectResult>(await user.Confirm(checkout.Value.PaymentId, CancellationToken.None));
        Assert.Equal("Premium", (await operations.OverviewAsync(UserId, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Nfr008_one_unreachable_checkout_does_not_stop_the_sweep_and_is_checked_again_later()
    {
        var (operations, _, provider, database) = Setup();
        var first = await operations.CheckoutAsync(UserId, "Card", CancellationToken.None);
        var second = await operations.CheckoutAsync(OtherUserId, "Card", CancellationToken.None);
        provider.Clock.Advance(TimeSpan.FromMinutes(16));

        provider.DownReference = "ref-" + first.Value!.PaymentId;
        Assert.Equal(1, await operations.ExpireStaleCheckoutsAsync(CancellationToken.None));
        await using (var db = database())
        {
            Assert.Equal(DomainRules.PaymentStatuses.Pending, (await db.Payments.FindAsync(first.Value.PaymentId))!.Status);
            Assert.Equal(DomainRules.PaymentStatuses.Failed, (await db.Payments.FindAsync(second.Value!.PaymentId))!.Status);
        }

        provider.DownReference = null;
        Assert.Equal(1, await operations.ExpireStaleCheckoutsAsync(CancellationToken.None));
    }

    private static (SubscriptionOperations Operations, FakeTrusted Trusted, Provider Provider, Func<ApplicationDbContext> Database) Setup(
        bool trustedConfigured = true)
    {
        var name = "fr083-api-" + Guid.NewGuid();
        ApplicationDbContext Database() => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name).Options);
        using (var db = Database())
        {
            db.Database.EnsureCreated();
            db.Users.AddRange(
                new User { UserID = UserId, FullName = "Subscriber", Email = "subscriber@example.test", Role = "User" },
                new User { UserID = OtherUserId, FullName = "Other", Email = "other@example.test", Role = "User" },
                new User { UserID = AdminId, FullName = "Admin", Email = "admin@example.test", Role = "Admin" },
                new User { UserID = DietitianId, FullName = "Dietitian", Email = "dietitian@example.test", Role = "Dietitian" });
            db.SaveChanges();
        }

        var clock = new Clock(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
        var trusted = new FakeTrusted(Database, trustedConfigured);
        var provider = new Provider(clock);
        var operations = new SubscriptionOperations(trusted, new Providers(provider), new AdminAuditService(trusted, clock), clock);
        return (operations, trusted, provider, Database);
    }

    private static ClaimsPrincipal Principal(Guid userId) =>
        new(new ClaimsIdentity([new Claim("sub", userId.ToString())], SupabaseAccessTokenValidator.AuthenticationType));

    private static ControllerContext Context(ClaimsPrincipal user) => new() { HttpContext = new DefaultHttpContext { User = user } };

    private sealed class FakeTrusted(Func<ApplicationDbContext> database, bool configured) : ITrustedDatabase
    {
        public int Commits { get; private set; }

        public bool IsConfigured => configured;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken)
        {
            if (!configured)
            {
                throw new UserDatabaseUnavailableException("not configured");
            }

            var db = database();
            return Task.FromResult(UserDatabaseScope.ForTests(db, _ =>
            {
                Commits++;
                return Task.CompletedTask;
            }));
        }
    }

    private sealed class Providers(IPaymentProvider provider) : ISubscriptionProviderSource
    {
        public IPaymentProvider? ProviderFor(string method) => provider.SupportedMethods.Contains(method) ? provider : null;

        public IPaymentProvider? ProviderNamed(string? providerName) => providerName == provider.Name ? provider : null;
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class Provider(Clock clock) : IPaymentProvider
    {
        public Clock Clock { get; } = clock;
        public ProviderPaymentState State { get; set; } = ProviderPaymentState.Pending;
        /// <summary>NFR-008: true = the payment service cannot be reached; a reference = only that checkout fails.</summary>
        public bool Down { get; set; }
        public string? DownReference { get; set; }
        public string Name => "Simulated";
        public bool IsTest => true;
        public IReadOnlyList<string> SupportedMethods { get; } = ["Card", "Whish", "OMT"];

        public Task<ProviderCheckout> CreateCheckoutAsync(ProviderCheckoutRequest request, CancellationToken cancellationToken) =>
            Down
                ? throw new PaymentProviderUnavailableException("down")
                : Task.FromResult(new ProviderCheckout("ref-" + request.PaymentId, "/pay/" + request.PaymentId, request.ExpiresAt));

        public Task<ProviderPaymentStatus> GetStatusAsync(string providerReference, CancellationToken cancellationToken) =>
            Down || providerReference == DownReference
                ? throw new PaymentProviderUnavailableException("down")
                : Task.FromResult(new ProviderPaymentStatus(
                State, State == ProviderPaymentState.Paid ? 25.00m : null, State == ProviderPaymentState.Paid ? "USD" : null, null, null));

        public ProviderCallbackReadResult ReadCallback(ProviderCallbackEnvelope envelope) => throw new NotSupportedException();

        public Task<string?> GetCheckoutPathAsync(string providerReference, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<bool> CancelCheckoutAsync(string providerReference, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<ProviderReversalResult> ReverseAsync(ProviderReversalRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
