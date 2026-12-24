using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Billing;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

// FR-083 (proposed): the platform administrator's read-only view of one user's subscription, and the minimized
// grant/cancel responses. In-memory only; no database, Supabase, provider or payment.
public class AdminSubscriptionViewTests
{
    private static readonly Guid UserId = Guid.Parse("b4000000-0000-4000-8000-000000000001");
    private static readonly Guid AdminId = Guid.Parse("b4000000-0000-4000-8000-000000000002");
    private static readonly Guid DietitianId = Guid.Parse("b4000000-0000-4000-8000-000000000003");
    private static readonly Guid ClinicAdminId = Guid.Parse("b4000000-0000-4000-8000-000000000004");
    private static readonly DateOnly Today = new(2026, 12, 23);

    // ------------------------------------------------------------------ authorization

    [Fact]
    public async Task Only_a_platform_administrator_can_read_a_users_subscription()
    {
        var w = World.Create();

        foreach (var caller in new[] { DietitianId, ClinicAdminId, UserId })
        {
            var result = await w.Operations.AdminViewAsync(AdminActor.ForTests(caller), UserId == caller ? AdminId : UserId, default);
            Assert.Equal(SubscriptionOutcome.Forbidden, result.Outcome);
            Assert.Equal("platform_admin_required", result.Code);
        }
    }

    [Fact]
    public async Task An_administrator_cannot_read_their_own_subscription()
    {
        var w = World.Create();

        var result = await w.Operations.AdminViewAsync(AdminActor.ForTests(AdminId), AdminId, default);

        Assert.Equal(SubscriptionOutcome.Forbidden, result.Outcome);
        Assert.Equal("cannot_act_on_own_account", result.Code);
    }

    [Fact]
    public async Task Only_regular_users_have_a_subscription_view()
    {
        var w = World.Create();

        var dietitian = await w.Operations.AdminViewAsync(AdminActor.ForTests(AdminId), DietitianId, default);
        var missing = await w.Operations.AdminViewAsync(AdminActor.ForTests(AdminId), Guid.NewGuid(), default);

        Assert.Equal(SubscriptionOutcome.NotEligible, dietitian.Outcome);
        Assert.Equal("only_regular_users_can_subscribe", dietitian.Code);
        Assert.Equal(SubscriptionOutcome.NotFound, missing.Outcome);
    }

    [Fact]
    public async Task Controller_maps_refusals_and_refuses_anonymous_callers()
    {
        var w = World.Create();

        Assert.IsType<UnauthorizedResult>(await w.Controller(new ClaimsPrincipal(new ClaimsIdentity())).View(UserId, default));
        var dietitian = Assert.IsType<ObjectResult>(await w.Controller(Principal(DietitianId)).View(UserId, default));
        Assert.Equal(StatusCodes.Status403Forbidden, dietitian.StatusCode);
        var own = Assert.IsType<ObjectResult>(await w.Controller(Principal(AdminId)).View(AdminId, default));
        Assert.Equal(StatusCodes.Status403Forbidden, own.StatusCode);
        Assert.Equal("cannot_act_on_own_account", Assert.IsType<ProblemDetails>(own.Value).Title);
    }

    // ------------------------------------------------------------------ states

    [Fact]
    public async Task Free_user_with_no_subscription_has_an_empty_history_and_nothing_is_written()
    {
        var w = World.Create();
        // An unpaid checkout that was closed never held Premium.
        w.AddSubscription(Today, Today.AddMonths(1).AddDays(-1), DomainRules.SubscriptionStatuses.Cancelled);

        var view = await w.ViewAsync();

        Assert.Equal("Free", view.Plan);
        Assert.Equal("Free", view.Status);
        Assert.Null(view.StartDate);
        Assert.Null(view.EndDate);
        Assert.False(view.RenewalCancelled);
        Assert.False(view.CanRenew);
        Assert.Empty(view.Periods);
        Assert.Equal(0, w.Trusted.Commits);
    }

    [Fact]
    public async Task Active_subscription_shows_dates_and_renewal_eligibility()
    {
        var w = World.Create();
        var id = w.AddSubscription(new DateOnly(2026, 11, 28), new DateOnly(2026, 12, 27), DomainRules.SubscriptionStatuses.Active);
        w.AddPeriod(id, new DateOnly(2026, 11, 28), new DateOnly(2026, 12, 27), DomainRules.SubscriptionPeriodSources.Paid);

        var view = await w.ViewAsync();

        Assert.Equal("Premium", view.Plan);
        Assert.Equal("Active", view.Status);
        Assert.Equal(new DateOnly(2026, 11, 28), view.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 27), view.EndDate);
        Assert.True(view.CanRenew);
        Assert.False(view.RenewalCancelled);
    }

    [Fact]
    public async Task Renewal_cancelled_by_the_user_stays_premium_until_the_end_date()
    {
        var w = World.Create();
        var id = w.AddSubscription(Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionStatuses.Active, userCancelled: true);
        w.AddPeriod(id, Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionPeriodSources.Paid);

        var view = await w.ViewAsync();

        Assert.Equal("Premium", view.Plan);
        Assert.Equal("RenewalCancelled", view.Status);
        Assert.True(view.RenewalCancelled);
        Assert.False(view.CanRenew);
    }

    [Fact]
    public async Task Cancelled_by_an_administrator_and_expired_subscriptions_read_as_free()
    {
        var cancelled = World.Create();
        var c = cancelled.AddSubscription(Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionStatuses.Cancelled);
        cancelled.AddPeriod(c, Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionPeriodSources.Granted);
        var expired = World.Create();
        var e = expired.AddSubscription(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), DomainRules.SubscriptionStatuses.Active);
        expired.AddPeriod(e, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), DomainRules.SubscriptionPeriodSources.Paid);

        var cancelledView = await cancelled.ViewAsync();
        var expiredView = await expired.ViewAsync();

        Assert.Equal(("Free", "Cancelled"), (cancelledView.Plan, cancelledView.Status));
        Assert.Equal(("Free", "Expired"), (expiredView.Plan, expiredView.Status));
        Assert.Equal(new DateOnly(2026, 10, 31), expiredView.EndDate);
        Assert.False(expiredView.CanRenew);
    }

    [Fact]
    public async Task History_lists_paid_and_granted_periods_in_order()
    {
        var w = World.Create();
        var id = w.AddSubscription(new DateOnly(2026, 11, 23), new DateOnly(2027, 1, 22), DomainRules.SubscriptionStatuses.Active);
        w.AddPeriod(id, new DateOnly(2026, 12, 23), new DateOnly(2027, 1, 22), DomainRules.SubscriptionPeriodSources.Granted, grantedBy: AdminId);
        w.AddPeriod(id, new DateOnly(2026, 11, 23), new DateOnly(2026, 12, 22), DomainRules.SubscriptionPeriodSources.Paid, paymentId: Guid.NewGuid());

        var view = await w.ViewAsync();

        Assert.Equal(
            new[] { DomainRules.SubscriptionPeriodSources.Paid, DomainRules.SubscriptionPeriodSources.Granted },
            view.Periods.Select(period => period.Source));
        Assert.Equal(new DateOnly(2026, 11, 23), view.Periods[0].StartDate);
    }

    [Fact]
    public async Task The_view_never_exposes_payment_provider_checkout_or_grant_reason_details()
    {
        var w = World.Create();
        var id = w.AddSubscription(Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionStatuses.Active);
        w.AddPeriod(id, Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionPeriodSources.Granted, grantedBy: AdminId, reason: "Private note");

        var ok = Assert.IsType<OkObjectResult>(await w.Controller(Principal(AdminId)).View(UserId, default));
        var json = JsonSerializer.Serialize(ok.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        foreach (var forbidden in new[] { "payment", "provider", "reference", "checkout", "amount", "reason", "Private note", "grantedBy", "AdminCancelledAt", "cancelledAt", AdminId.ToString(), id.ToString() })
        {
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(
            new[] { "Plan", "Status", "StartDate", "EndDate", "RenewalCancelled", "CanRenew", "Periods" },
            typeof(AdminSubscriptionView).GetProperties().Select(property => property.Name));
        Assert.Equal(
            new[] { "StartDate", "EndDate", "EffectiveEndDate", "EndedEarly", "EndedBeforeStart", "Source" },
            typeof(AdminSubscriptionPeriodView).GetProperties().Select(property => property.Name));
    }

    // ------------------------------------------------------------------ minimized grant/cancel responses

    [Fact]
    public async Task Grant_returns_only_the_new_status_and_end_date_while_the_full_audit_is_stored()
    {
        var w = World.Create();

        var ok = Assert.IsType<OkObjectResult>(
            await w.Controller(Principal(AdminId)).Grant(UserId, new SubscriptionAdminRequest("Support compensation"), default));
        var json = JsonSerializer.Serialize(ok.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal("""{"status":"Active","endDate":"2027-01-22"}""", json);
        await using var db = w.Database();
        var entry = Assert.Single(await db.AdminAuditLog.ToListAsync());
        Assert.Equal("user.subscription_grant", entry.Action);
        Assert.Contains("Support compensation", JsonSerializer.Serialize(entry), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancel_returns_only_the_cancelled_status_without_the_old_end_date()
    {
        var w = World.Create();
        var id = w.AddSubscription(Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionStatuses.Active);
        w.AddPeriod(id, Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionPeriodSources.Paid);

        var ok = Assert.IsType<OkObjectResult>(
            await w.Controller(Principal(AdminId)).Cancel(UserId, new SubscriptionAdminRequest("Abuse report"), default));
        var json = JsonSerializer.Serialize(ok.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal("""{"status":"Cancelled","endDate":null}""", json);
        Assert.Equal(new[] { "Status", "EndDate" }, typeof(SubscriptionAdminChangeResponse).GetProperties().Select(p => p.Name));
        Assert.Equal("Cancelled", (await w.ViewAsync()).Status);
    }

    [Fact]
    public async Task Refused_changes_keep_the_problem_code_and_return_no_body()
    {
        var w = World.Create();

        var refused = Assert.IsType<ObjectResult>(
            await w.Controller(Principal(AdminId)).Cancel(UserId, new SubscriptionAdminRequest("x"), default));

        Assert.Equal(StatusCodes.Status404NotFound, refused.StatusCode);
        Assert.Equal("no_active_subscription", Assert.IsType<ProblemDetails>(refused.Value).Title);
    }

    // ------------------------------------------------------------------ admin cancellation history (approved 2026-12-23)

    [Fact]
    public async Task Admin_cancel_records_the_time_and_keeps_the_original_scheduled_end_dates()
    {
        var w = World.Create();
        var id = w.AddSubscription(new DateOnly(2026, 12, 10), new DateOnly(2027, 1, 9), DomainRules.SubscriptionStatuses.Active);
        w.AddPeriod(id, new DateOnly(2026, 12, 10), new DateOnly(2027, 1, 9), DomainRules.SubscriptionPeriodSources.Paid, paymentId: Guid.NewGuid());

        var result = await w.Operations.AdminCancelAsync(AdminActor.ForTests(AdminId), UserId, "Chargeback", default);

        Assert.Equal(SubscriptionOutcome.Ok, result.Outcome);
        await using var db = w.Database();
        var subscription = await db.Subscriptions.SingleAsync();
        Assert.Equal(DomainRules.SubscriptionStatuses.Cancelled, subscription.Status);
        Assert.Equal(new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc), subscription.AdminCancelledAt);
        Assert.Equal(new DateOnly(2027, 1, 9), subscription.EndDate);
        Assert.Equal(new DateOnly(2027, 1, 9), (await db.SubscriptionPeriods.SingleAsync()).EndDate);
        Assert.Null(subscription.UserCancelledAt);
    }

    [Fact]
    public async Task A_shortened_period_shows_the_cancellation_date_as_its_effective_end()
    {
        var w = World.Create();
        var id = w.AddSubscription(new DateOnly(2026, 12, 10), new DateOnly(2027, 1, 9), DomainRules.SubscriptionStatuses.Active);
        w.AddPeriod(id, new DateOnly(2026, 12, 10), new DateOnly(2027, 1, 9), DomainRules.SubscriptionPeriodSources.Paid, paymentId: Guid.NewGuid());
        await w.Operations.AdminCancelAsync(AdminActor.ForTests(AdminId), UserId, "Chargeback", default);

        var view = await w.ViewAsync();

        var period = Assert.Single(view.Periods);
        Assert.Equal(new DateOnly(2027, 1, 9), period.EndDate);
        Assert.Equal(Today, period.EffectiveEndDate);
        Assert.True(period.EndedEarly);
        Assert.False(period.EndedBeforeStart);
        Assert.Equal(("Free", "Cancelled", (DateOnly?)Today), (view.Plan, view.Status, view.EndDate));
    }

    [Fact]
    public async Task A_future_period_cancelled_before_it_started_has_no_effective_end()
    {
        var w = World.Create();
        var id = w.AddSubscription(new DateOnly(2026, 12, 10), new DateOnly(2027, 2, 9), DomainRules.SubscriptionStatuses.Active);
        w.AddPeriod(id, new DateOnly(2026, 12, 10), new DateOnly(2027, 1, 9), DomainRules.SubscriptionPeriodSources.Paid, paymentId: Guid.NewGuid());
        w.AddPeriod(id, new DateOnly(2027, 1, 10), new DateOnly(2027, 2, 9), DomainRules.SubscriptionPeriodSources.Granted, grantedBy: AdminId);
        await w.Operations.AdminCancelAsync(AdminActor.ForTests(AdminId), UserId, "Abuse", default);

        var view = await w.ViewAsync();

        Assert.Equal(new[] { "Paid", "Granted" }, view.Periods.Select(period => period.Source));
        var future = view.Periods[1];
        Assert.Null(future.EffectiveEndDate);
        Assert.True(future.EndedBeforeStart);
        Assert.False(future.EndedEarly);
        Assert.Equal(new DateOnly(2027, 2, 9), future.EndDate);
        Assert.True(view.Periods[0].EndedEarly);
    }

    [Fact]
    public async Task History_without_an_admin_cancellation_is_unchanged()
    {
        var w = World.Create();
        var id = w.AddSubscription(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), DomainRules.SubscriptionStatuses.Expired);
        w.AddPeriod(id, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), DomainRules.SubscriptionPeriodSources.Paid, paymentId: Guid.NewGuid());
        var renewal = w.AddSubscription(Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionStatuses.Active, userCancelled: true);
        w.AddPeriod(renewal, Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionPeriodSources.Granted, grantedBy: AdminId);

        var view = await w.ViewAsync();

        Assert.All(view.Periods, period =>
        {
            Assert.Equal(period.EndDate, period.EffectiveEndDate);
            Assert.False(period.EndedEarly);
            Assert.False(period.EndedBeforeStart);
        });
        Assert.Equal("RenewalCancelled", view.Status);
    }

    [Fact]
    public async Task User_renewal_cancellation_never_sets_the_admin_cancellation_time()
    {
        var w = World.Create();
        var id = w.AddSubscription(Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionStatuses.Active);
        w.AddPeriod(id, Today, new DateOnly(2027, 1, 22), DomainRules.SubscriptionPeriodSources.Granted, grantedBy: AdminId);

        Assert.Equal(SubscriptionOutcome.Ok, (await w.Operations.CancelRenewalAsync(UserId, default)).Outcome);

        await using var db = w.Database();
        var subscription = await db.Subscriptions.SingleAsync();
        Assert.Null(subscription.AdminCancelledAt);
        Assert.NotNull(subscription.UserCancelledAt);
        Assert.Equal(DomainRules.SubscriptionStatuses.Active, subscription.Status);
    }

    // ------------------------------------------------------------------ helpers

    private static ClaimsPrincipal Principal(Guid userId) =>
        new(new ClaimsIdentity([new Claim("sub", userId.ToString())], SupabaseAccessTokenValidator.AuthenticationType));

    private sealed class World
    {
        private World(Func<ApplicationDbContext> database, CountingTrusted trusted, SubscriptionOperations operations)
        {
            Database = database;
            Trusted = trusted;
            Operations = operations;
        }

        public Func<ApplicationDbContext> Database { get; }
        public CountingTrusted Trusted { get; }
        public SubscriptionOperations Operations { get; }

        public static World Create()
        {
            var name = "fr083-admin-view-" + Guid.NewGuid();
            ApplicationDbContext Database() => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(name).Options);
            using (var db = Database())
            {
                db.Database.EnsureCreated();
                db.Users.AddRange(
                    new User { UserID = UserId, FullName = "Subscriber", Email = "view.user@example.test", Role = "User" },
                    new User { UserID = AdminId, FullName = "Admin", Email = "view.admin@example.test", Role = "Admin" },
                    new User { UserID = DietitianId, FullName = "Dietitian", Email = "view.dietitian@example.test", Role = "Dietitian" },
                    new User { UserID = ClinicAdminId, FullName = "Clinic", Email = "view.clinic@example.test", Role = "ClinicAdmin" });
                db.SaveChanges();
            }

            var clock = new FixedClock(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
            var trusted = new CountingTrusted(Database);
            var operations = new SubscriptionOperations(trusted, new NoProviders(), new AdminAuditService(trusted, clock), clock);
            return new World(Database, trusted, operations);
        }

        public AdminSubscriptionController Controller(ClaimsPrincipal user) =>
            new(Operations, NullLogger<AdminSubscriptionController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
            };

        public async Task<AdminSubscriptionView> ViewAsync()
        {
            var result = await Operations.AdminViewAsync(AdminActor.ForTests(AdminId), UserId, default);
            Assert.Equal(SubscriptionOutcome.Ok, result.Outcome);
            return result.Value!;
        }

        public Guid AddSubscription(DateOnly start, DateOnly end, string status, bool userCancelled = false)
        {
            using var db = Database();
            var subscription = new Subscription
            {
                SubscriptionID = Guid.NewGuid(),
                UserID = UserId,
                SubscriptionPlanID = DomainRules.Plans.Premium,
                StartDate = start,
                EndDate = end,
                Status = status,
                UserCancelledAt = userCancelled ? new DateTime(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc) : null
            };
            db.Subscriptions.Add(subscription);
            db.SaveChanges();
            return subscription.SubscriptionID;
        }

        public void AddPeriod(Guid subscriptionId, DateOnly start, DateOnly end, string source, Guid? grantedBy = null, Guid? paymentId = null, string? reason = null)
        {
            using var db = Database();
            db.SubscriptionPeriods.Add(new SubscriptionPeriod
            {
                SubscriptionPeriodID = Guid.NewGuid(),
                SubscriptionID = subscriptionId,
                StartDate = start,
                EndDate = end,
                Source = source,
                PaymentID = paymentId,
                GrantedByUserID = grantedBy,
                Reason = reason ?? (grantedBy is null ? null : "Granted"),
                CreatedAt = new DateTime(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc)
            });
            db.SaveChanges();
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

    private sealed class NoProviders : ISubscriptionProviderSource
    {
        public IPaymentProvider? ProviderFor(string method) => null;

        public IPaymentProvider? ProviderNamed(string? providerName) => null;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
