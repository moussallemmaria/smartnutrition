using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Models.Payments;
using SmartNutrition.Payments;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-069 Phase 3: deposit attempt processing against the simulated provider and the in-memory database.
/// The PostgreSQL rules (locks, triggers, unique indexes) are covered by the rollback-only database tests;
/// here a save interceptor stands in for a database refusal where a race needs one.
/// </summary>
public sealed class DepositPaymentServiceTests
{
    private const string Isolated = "Fr060Isolated";
    internal static readonly DateTimeOffset Start = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTime HoldCreated = Start.UtcDateTime.AddMinutes(-5);
    private static readonly DateTime HoldDeadline = HoldCreated.AddMinutes(30);

    // ---------- Attempt creation, amount and method ----------

    [Fact]
    public async Task Start_records_a_pending_attempt_for_half_the_frozen_price_that_expires_with_the_hold()
    {
        var fx = await Fx.CreateAsync();
        var result = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var view = result.Value!;
        Assert.Equal(("Pending", 27.50m, "USD", "Card", "Simulated"), (view.Status, view.Amount, view.Currency, view.Method, view.Provider));
        Assert.Equal(HoldDeadline, view.AttemptExpiresAt);
        Assert.StartsWith("/api/payments/simulated/checkout/", view.CheckoutPath);
        Assert.True(view.IsTest);
        Assert.Equal("Test payment – no money moved", view.TestLabel);
        Assert.Equal("PendingDeposit", view.AppointmentStatus);

        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(fx.UserId, row.UserID);
        Assert.StartsWith("sim-", row.ProviderReference);
        Assert.Null(row.StatusReason);
        var status = await fx.Simulator.GetStatusAsync(row.ProviderReference!, default);
        Assert.Equal(ProviderPaymentState.Pending, status.State);
    }

    [Theory]
    [InlineData(55.55, "LBP", 27.78)]
    [InlineData(0.03, "EUR", 0.02)]
    public async Task Amount_and_currency_come_only_from_the_appointment_snapshot(decimal price, string currency, decimal deposit)
    {
        var fx = await Fx.CreateAsync(price: price, currency: currency);
        await using (var db = fx.Context())
        {
            // A later price change by the dietitian never changes an existing appointment's deposit.
            var dietitian = await db.Dietitians.FirstAsync(item => item.DietitianID == fx.DietitianId);
            dietitian.ConsultationPrice = 999m;
            await db.SaveChangesAsync();
        }

        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        Assert.Equal((deposit, currency), (view.Amount, view.Currency));
    }

    [Fact]
    public async Task A_zero_price_appointment_cannot_start_an_attempt()
    {
        var fx = await Fx.CreateAsync(price: 0m);
        var result = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default);
        Assert.Equal((MealPlanOutcome.InvalidRequest, DepositPaymentMessages.InvalidDeposit), (result.Outcome, result.Message));
        Assert.Empty(await fx.PaymentsAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bitcoin")]
    [InlineData("IsolatedTest")]
    public async Task Unknown_methods_are_refused_before_anything_is_recorded(string? method)
    {
        var fx = await Fx.CreateAsync();
        var result = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, method, default);
        Assert.Equal((MealPlanOutcome.InvalidRequest, DepositPaymentMessages.MethodUnavailable), (result.Outcome, result.Message));
        Assert.Empty(await fx.PaymentsAsync());
        Assert.Equal(0, fx.Provider.CheckoutsCreated);
    }

    [Theory]
    [InlineData("card", "Card")]
    [InlineData(" WHISH ", "Whish")]
    [InlineData("omt", "OMT")]
    public async Task Method_names_are_matched_without_case_and_stored_canonically(string given, string stored)
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, given, default)).Value!;
        Assert.Equal(stored, view.Method);
    }

    [Fact]
    public async Task A_method_that_is_not_enabled_is_refused_and_no_methods_means_payments_are_unavailable()
    {
        var fx = await Fx.CreateAsync(methods: ("Simulated", "Disabled", "Disabled"));
        var service = fx.Service();
        Assert.Equal(new[] { "Card" }, service.ListMethods().Select(item => item.Method));
        var whish = await service.StartAttemptAsync(fx.UserId, fx.AppointmentId, "Whish", default);
        Assert.Equal(DepositPaymentMessages.MethodUnavailable, whish.Message);

        var off = await Fx.CreateAsync(methods: ("Disabled", "Disabled", "Disabled"));
        var none = await off.Service().StartAttemptAsync(off.UserId, off.AppointmentId, "Card", default);
        Assert.Empty(off.Service().ListMethods());
        Assert.Equal((MealPlanOutcome.InvalidRequest, DepositPaymentMessages.PaymentsUnavailable), (none.Outcome, none.Message));
    }

    [Fact]
    public async Task Only_the_owning_regular_user_can_start_and_a_missing_trusted_connection_blocks()
    {
        var fx = await Fx.CreateAsync();
        var stranger = await fx.Service().StartAttemptAsync(fx.OtherUserId, fx.AppointmentId, "Card", default);
        Assert.Equal(MealPlanOutcome.NotFound, stranger.Outcome);
        var dietitian = await fx.Service().StartAttemptAsync(fx.DietitianId, fx.AppointmentId, "Card", default);
        Assert.Equal(MealPlanOutcome.NotRegularUser, dietitian.Outcome);

        fx.TrustedConfigured = false;
        var blocked = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default);
        Assert.Equal((MealPlanOutcome.Blocked, DepositPaymentMessages.TrustedUnavailable), (blocked.Outcome, blocked.Message));
        Assert.Empty(await fx.PaymentsAsync());
    }

    // ---------- Hold (FR-068) ----------

    [Fact]
    public async Task An_expired_hold_refuses_a_new_attempt_and_contacts_no_provider()
    {
        var fx = await Fx.CreateAsync();
        fx.Clock.Set(new DateTimeOffset(HoldDeadline, TimeSpan.Zero));
        var result = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default);

        Assert.Equal((MealPlanOutcome.Conflict, AppointmentHold.ExpiredMessage), (result.Outcome, result.Message));
        Assert.Empty(await fx.PaymentsAsync());
        Assert.Equal(0, fx.Provider.CheckoutsCreated);
    }

    [Fact]
    public async Task A_hold_that_ends_at_the_start_time_bounds_the_attempt()
    {
        var fx = await Fx.CreateAsync(startsIn: TimeSpan.FromMinutes(10));
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        Assert.Equal(Start.UtcDateTime.AddMinutes(10), view.AttemptExpiresAt);
    }

    [Theory]
    [InlineData("Cancelled", "That appointment is not awaiting a deposit.")]
    [InlineData("Completed", "That appointment is not awaiting a deposit.")]
    [InlineData("Booked", "This appointment is already confirmed.")]
    public async Task Only_pending_deposit_appointments_can_be_paid(string status, string message)
    {
        var fx = await Fx.CreateAsync(status: status);
        var result = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default);
        Assert.Equal((MealPlanOutcome.Conflict, message), (result.Outcome, result.Message));
        Assert.Empty(await fx.PaymentsAsync());
    }

    [Fact]
    public async Task Retries_and_method_switches_never_extend_the_hold()
    {
        var fx = await Fx.CreateAsync();
        var service = fx.Service();
        foreach (var (minute, method) in new[] { (0, "Card"), (8, "Whish"), (16, "OMT"), (24, "Card") })
        {
            fx.Clock.Set(Start.AddMinutes(minute));
            var view = (await service.StartAttemptAsync(fx.UserId, fx.AppointmentId, method, default)).Value!;
            Assert.Equal(HoldDeadline, view.AttemptExpiresAt);
        }

        await using var db = fx.Context();
        Assert.Equal(HoldCreated, (await db.Appointments.SingleAsync()).CreatedAt);
        Assert.Equal(1, await db.Payments.CountAsync(item => item.Status == "Pending"));
    }

    // ---------- One Pending attempt, switching, limit ----------

    [Fact]
    public async Task Starting_again_with_the_same_method_resumes_the_open_attempt()
    {
        var fx = await Fx.CreateAsync();
        var first = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var second = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "card", default)).Value!;

        Assert.Equal(first.PaymentId, second.PaymentId);
        Assert.Equal(first.CheckoutPath, second.CheckoutPath);
        Assert.Single(await fx.PaymentsAsync());
        Assert.Equal(1, fx.Provider.CheckoutsCreated);
    }

    [Fact]
    public async Task Switching_method_supersedes_the_previous_attempt_and_closes_its_checkout()
    {
        var fx = await Fx.CreateAsync();
        var card = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var whish = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Whish", default)).Value!;

        Assert.NotEqual(card.PaymentId, whish.PaymentId);
        var old = await fx.PaymentAsync(card.PaymentId);
        Assert.Equal(("Failed", "Superseded"), (old.Status, old.StatusReason));
        Assert.Equal(ProviderPaymentState.Cancelled, (await fx.Simulator.GetStatusAsync(old.ProviderReference!, default)).State);
        Assert.False(fx.Simulator.Submit(old.ProviderReference!, Fx.Token(card.CheckoutPath!), SimulatedCheckoutAction.Pay).Accepted);
        Assert.Equal(new[] { "Whish" }, (await fx.PaymentsAsync()).Where(item => item.Status == "Pending").Select(item => item.Method));
    }

    [Fact]
    public async Task Switching_after_the_previous_checkout_was_paid_confirms_instead_of_opening_another()
    {
        var fx = await Fx.CreateAsync();
        var card = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        await fx.PayAsync(card, verify: false);

        var switched = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Whish", default);
        Assert.Equal((MealPlanOutcome.Conflict, DepositPaymentMessages.AlreadyConfirmed), (switched.Outcome, switched.Message));
        Assert.Equal("Succeeded", (await fx.PaymentAsync(card.PaymentId)).Status);
        Assert.Equal("Booked", await fx.AppointmentStatusAsync());
        Assert.Single(await fx.PaymentsAsync());
    }

    [Fact]
    public async Task The_eleventh_attempt_is_refused()
    {
        var fx = await Fx.CreateAsync();
        string[] methods = ["Card", "Whish", "OMT"];
        for (var i = 0; i < 10; i++)
        {
            var started = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, methods[i % 3], default);
            Assert.Equal(MealPlanOutcome.Success, started.Outcome);
        }

        // The tenth is still open; switching would need an eleventh.
        var eleventh = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Whish", default);
        Assert.Equal((MealPlanOutcome.Conflict, DepositPaymentMessages.AttemptLimitReached), (eleventh.Outcome, eleventh.Message));
        Assert.Equal(10, (await fx.PaymentsAsync()).Count);
        Assert.Equal(10, fx.Provider.CheckoutsCreated);
    }

    [Fact]
    public async Task Lost_attempts_count_towards_the_limit_and_legacy_deposits_do_not()
    {
        var fx = await Fx.CreateAsync();
        await using (var db = fx.Context())
        {
            for (var i = 0; i < 9; i++)
            {
                db.Payments.Add(fx.Row("Failed", "ProviderRecordLost", reference: $"sim-lost-{i}"));
            }

            // An FR-063 isolated test row has no AttemptExpiresAt and is not an FR-069 attempt.
            var legacy = fx.Row("Failed", "Declined", reference: "legacy");
            legacy.AttemptExpiresAt = null;
            db.Payments.Add(legacy);
            await db.SaveChangesAsync();
        }

        Assert.Equal(MealPlanOutcome.Success, (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Outcome);
        var refused = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "OMT", default);
        Assert.Equal(DepositPaymentMessages.AttemptLimitReached, refused.Message);
    }

    [Fact]
    public async Task After_a_simulator_restart_the_lost_attempt_is_closed_and_replaced()
    {
        var fx = await Fx.CreateAsync();
        var before = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        fx.RestartSimulator();

        var after = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        Assert.NotEqual(before.PaymentId, after.PaymentId);
        var lost = await fx.PaymentAsync(before.PaymentId);
        Assert.Equal(("Failed", "ProviderRecordLost"), (lost.Status, lost.StatusReason));
        Assert.Equal("Pending", after.Status);
    }

    [Fact]
    public async Task A_concurrent_start_that_loses_the_database_race_closes_its_unused_checkout()
    {
        var fx = await Fx.CreateAsync();
        fx.Refusal = context => context.ChangeTracker.Entries<Payment>().Any(entry => entry.State == EntityState.Added)
            ? "23505: duplicate key value violates unique constraint \"UX_Payments_OnePendingDepositAttempt\""
            : null;

        var result = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default);
        Assert.Equal((MealPlanOutcome.Conflict, DepositPaymentMessages.PreviousAttemptStillOpen), (result.Outcome, result.Message));
        Assert.Empty(await fx.PaymentsAsync());
        Assert.Equal(1, fx.Provider.CheckoutsCancelled);
    }

    [Fact]
    public async Task Parallel_starts_with_the_same_method_leave_one_pending_attempt()
    {
        var fx = await Fx.CreateAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)));

        Assert.All(results, item => Assert.True(
            item.Outcome == MealPlanOutcome.Success || item.Message == DepositPaymentMessages.PreviousAttemptStillOpen));
        Assert.Single(await fx.PaymentsAsync(), item => item.Status == "Pending");
    }

    // ---------- Provider outcomes and the app's return ----------

    [Fact]
    public async Task Returning_from_the_payment_page_without_paying_confirms_nothing()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var back = (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!;

        Assert.Equal("Pending", back.Status);
        Assert.Null(back.CheckoutPath);
        Assert.Equal("PendingDeposit", back.AppointmentStatus);
        Assert.Null((await fx.PaymentAsync(view.PaymentId)).VerifiedAt);
    }

    [Fact]
    public async Task A_paid_checkout_is_confirmed_only_by_the_backend_check_and_only_once()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        fx.Simulator.Submit((await fx.PaymentAsync(view.PaymentId)).ProviderReference!, Fx.Token(view.CheckoutPath!), SimulatedCheckoutAction.Pay);

        // Paid at the provider, but nothing is recorded until the backend asks.
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
        Assert.Equal("PendingDeposit", await fx.AppointmentStatusAsync());

        var verified = (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!;
        Assert.Equal(("Succeeded", "Booked"), (verified.Status, verified.AppointmentStatus));
        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(Start.UtcDateTime, row.VerifiedAt);

        fx.Clock.Set(Start.AddMinutes(1));
        await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default);
        Assert.Equal(Start.UtcDateTime, (await fx.PaymentAsync(view.PaymentId)).VerifiedAt);
        Assert.Single(await fx.PaymentsAsync(), item => item.Status == "Succeeded");
    }

    [Theory]
    [InlineData(SimulatedCheckoutAction.Decline, "Declined")]
    [InlineData(SimulatedCheckoutAction.Cancel, "Abandoned")]
    public async Task Declined_or_cancelled_checkouts_fail_and_a_new_attempt_can_start(SimulatedCheckoutAction action, string reason)
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        fx.Simulator.Submit((await fx.PaymentAsync(view.PaymentId)).ProviderReference!, Fx.Token(view.CheckoutPath!), action);

        var after = (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!;
        Assert.Equal(("Failed", reason, DepositPaymentMessages.Failed), (after.Status, after.StatusReason, after.Notice));
        Assert.Equal("PendingDeposit", after.AppointmentStatus);
        Assert.Equal(MealPlanOutcome.Success, (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Outcome);
    }

    [Fact]
    public async Task The_user_can_abandon_an_attempt_and_its_checkout_can_no_longer_be_paid()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var cancelled = (await fx.Service().CancelAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!;

        Assert.Equal(("Failed", "Abandoned"), (cancelled.Status, cancelled.StatusReason));
        var reference = (await fx.PaymentAsync(view.PaymentId)).ProviderReference!;
        Assert.False(fx.Simulator.Submit(reference, Fx.Token(view.CheckoutPath!), SimulatedCheckoutAction.Pay).Accepted);
    }

    [Fact]
    public async Task Abandoning_an_attempt_that_was_already_paid_confirms_it_instead()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        await fx.PayAsync(view, verify: false);

        var result = (await fx.Service().CancelAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!;
        Assert.Equal(("Succeeded", "Booked"), (result.Status, result.AppointmentStatus));
    }

    [Fact]
    public async Task Another_users_attempt_cannot_be_verified_or_cancelled()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        Assert.Equal(MealPlanOutcome.NotFound, (await fx.Service().VerifyAttemptAsync(fx.OtherUserId, fx.AppointmentId, view.PaymentId, default)).Outcome);
        Assert.Equal(MealPlanOutcome.NotFound, (await fx.Service().CancelAttemptAsync(fx.OtherUserId, fx.AppointmentId, view.PaymentId, default)).Outcome);
        Assert.Equal(MealPlanOutcome.NotFound, (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, Guid.NewGuid(), default)).Outcome);
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
    }

    [Fact]
    public async Task An_unavailable_provider_gives_a_clear_error_records_nothing_and_can_be_retried()
    {
        var fx = await Fx.CreateAsync();
        fx.Provider.Unavailable = true;
        var down = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default);
        Assert.Equal((MealPlanOutcome.Blocked, DepositPaymentMessages.ProviderUnavailable), (down.Outcome, down.Message));
        Assert.Empty(await fx.PaymentsAsync());

        fx.Provider.Unavailable = false;
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        await fx.PayAsync(view, verify: false);

        fx.Provider.Unavailable = true;
        var check = await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default);
        Assert.Equal((MealPlanOutcome.Blocked, DepositPaymentMessages.ProviderUnavailable), (check.Outcome, check.Message));
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
        var switching = await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Whish", default);
        Assert.Equal(MealPlanOutcome.Blocked, switching.Outcome);
        Assert.Single(await fx.PaymentsAsync());

        fx.Provider.Unavailable = false;
        var retried = (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!;
        Assert.Equal("Succeeded", retried.Status);
    }

    // ---------- Callbacks ----------

    [Fact]
    public async Task A_signed_callback_triggers_the_backend_check_and_its_event_is_logged_once()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var callback = await fx.PayAsync(view, verify: false);
        var statusChecks = fx.Provider.StatusChecks;

        Assert.Equal(DepositCallbackOutcome.Applied, await fx.Service().HandleCallbackAsync("Simulated", callback, default));
        Assert.Equal(statusChecks + 1, fx.Provider.StatusChecks);
        Assert.Equal(("Succeeded", "Booked"), ((await fx.PaymentAsync(view.PaymentId)).Status, await fx.AppointmentStatusAsync()));

        Assert.Equal(DepositCallbackOutcome.Replay, await fx.Service().HandleCallbackAsync("Simulated", callback, default));
        Assert.Equal(statusChecks + 1, fx.Provider.StatusChecks);
        await using var db = fx.Context();
        var logged = await db.PaymentCallbackEvents.SingleAsync();
        Assert.Equal(("Simulated", "Applied", view.PaymentId), (logged.Provider, logged.Outcome, logged.PaymentID));
        Assert.Equal(callback.Headers[SimulatedPaymentProvider.EventIdHeader], logged.ProviderEventID);
    }

    [Fact]
    public async Task A_callback_after_the_app_already_confirmed_is_recorded_as_no_change()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var callback = await fx.PayAsync(view, verify: true);
        Assert.Equal(DepositCallbackOutcome.NoChange, await fx.Service().HandleCallbackAsync("Simulated", callback, default));
    }

    [Fact]
    public async Task Callbacks_with_a_bad_signature_old_timestamp_or_bad_body_are_rejected_and_not_logged()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var callback = await fx.PayAsync(view, verify: false);
        var headers = callback.Headers.ToDictionary(pair => pair.Key, pair => pair.Value);

        var forged = new Dictionary<string, string>(headers) { [SimulatedPaymentProvider.SignatureHeader] = "v1=" + new string('0', 64) };
        Assert.Equal(DepositCallbackOutcome.Rejected, await fx.Service().HandleCallbackAsync("Simulated", callback with { Headers = forged }, default));
        Assert.Equal(DepositCallbackOutcome.Rejected, await fx.Service().HandleCallbackAsync("Simulated", callback with { Body = callback.Body + " " }, default));
        Assert.Equal(DepositCallbackOutcome.Rejected, await fx.Service().HandleCallbackAsync("Simulated", callback with { Headers = new Dictionary<string, string>() }, default));
        Assert.Equal(DepositCallbackOutcome.ProviderUnknown, await fx.Service().HandleCallbackAsync("Stripe", callback, default));

        fx.Clock.Set(Start.AddMinutes(6));
        Assert.Equal(DepositCallbackOutcome.Rejected, await fx.Service().HandleCallbackAsync("Simulated", callback, default));

        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
        await using var db = fx.Context();
        Assert.Empty(await db.PaymentCallbackEvents.ToListAsync());
    }

    [Fact]
    public async Task A_valid_callback_claiming_payment_confirms_nothing_when_the_provider_says_otherwise()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var reference = (await fx.PaymentAsync(view.PaymentId)).ProviderReference!;
        fx.Provider.CallbackOverride = new ProviderCallbackReadResult(
            ProviderCallbackReadStatus.Valid, new ProviderCallbackHint("evt-claim", reference, "Paid", Start));

        var outcome = await fx.Service().HandleCallbackAsync("Simulated", new ProviderCallbackEnvelope(new Dictionary<string, string>(), "{}"), default);
        Assert.Equal(DepositCallbackOutcome.Unverified, outcome);
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
        Assert.Equal("PendingDeposit", await fx.AppointmentStatusAsync());
        await using var db = fx.Context();
        Assert.Equal("Unverified", (await db.PaymentCallbackEvents.SingleAsync()).Outcome);
    }

    [Fact]
    public async Task A_callback_for_an_unknown_reference_is_logged_as_payment_not_found()
    {
        var fx = await Fx.CreateAsync();
        var stray = await fx.Simulator.CreateCheckoutAsync(new ProviderCheckoutRequest(Guid.NewGuid(), 27.50m, "USD", "Card", Start.AddMinutes(20)), default);
        var callback = fx.Simulator.Submit(stray.ProviderReference, Fx.Token(stray.CheckoutPath), SimulatedCheckoutAction.Pay).Callback!;

        Assert.Equal(DepositCallbackOutcome.PaymentNotFound, await fx.Service().HandleCallbackAsync("Simulated", callback, default));
        await using var db = fx.Context();
        var logged = await db.PaymentCallbackEvents.SingleAsync();
        Assert.Equal(("PaymentNotFound", (Guid?)null), (logged.Outcome, logged.PaymentID));
        Assert.Empty(await db.Payments.ToListAsync());
    }

    [Fact]
    public async Task A_callback_while_the_provider_is_unreachable_is_not_used_up_and_a_later_delivery_settles_it()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var callback = await fx.PayAsync(view, verify: false);

        // Phase 4 decision 4: a verification outage records nothing, so the event ID is not consumed.
        fx.Provider.Unavailable = true;
        Assert.Equal(DepositCallbackOutcome.RetryLater, await fx.Service().HandleCallbackAsync("Simulated", callback, default));
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
        await using (var db = fx.Context())
        {
            Assert.Empty(await db.PaymentCallbackEvents.ToListAsync());
        }

        fx.Provider.Unavailable = false;
        Assert.Equal(DepositCallbackOutcome.Applied, await fx.Service().HandleCallbackAsync("Simulated", callback, default));
        Assert.Equal("Succeeded", (await fx.PaymentAsync(view.PaymentId)).Status);

        // Once processed, the same event is replay-protected.
        Assert.Equal(DepositCallbackOutcome.Replay, await fx.Service().HandleCallbackAsync("Simulated", callback, default));
        await using var after = fx.Context();
        Assert.Equal("Applied", (await after.PaymentCallbackEvents.SingleAsync()).Outcome);
    }

    [Fact]
    public async Task Repeated_outages_never_consume_the_event_and_signature_checks_still_apply_first()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var callback = await fx.PayAsync(view, verify: false);

        fx.Provider.Unavailable = true;
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(DepositCallbackOutcome.RetryLater, await fx.Service().HandleCallbackAsync("Simulated", callback, default));
        }

        var forged = callback.Headers.ToDictionary(pair => pair.Key, pair => pair.Value);
        forged[SimulatedPaymentProvider.SignatureHeader] = "v1=" + new string('0', 64);
        Assert.Equal(DepositCallbackOutcome.Rejected, await fx.Service().HandleCallbackAsync("Simulated", callback with { Headers = forged }, default));

        fx.Clock.Set(Start.AddMinutes(6));
        fx.Provider.Unavailable = false;
        Assert.Equal(DepositCallbackOutcome.Rejected, await fx.Service().HandleCallbackAsync("Simulated", callback, default));
        await using var db = fx.Context();
        Assert.Empty(await db.PaymentCallbackEvents.ToListAsync());
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
    }

    [Fact]
    public async Task A_callback_without_a_trusted_connection_asks_for_a_retry_and_records_nothing()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var callback = await fx.PayAsync(view, verify: false);
        fx.TrustedConfigured = false;
        Assert.Equal(DepositCallbackOutcome.RetryLater, await fx.Service().HandleCallbackAsync("Simulated", callback, default));
        Assert.Equal(DepositCallbackOutcome.ProviderUnknown, await fx.Service().HandleCallbackAsync("Stripe", callback, default));
    }

    // ---------- Phase 4 service additions ----------

    [Fact]
    public async Task The_current_attempt_is_the_open_one_and_reading_it_changes_nothing()
    {
        var fx = await Fx.CreateAsync();
        var card = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var whish = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Whish", default)).Value!;
        await fx.PayAsync(whish, verify: false);
        var checks = fx.Provider.StatusChecks;

        var current = await fx.Service().GetCurrentAttemptAsync(fx.UserId, fx.AppointmentId, default);
        Assert.Equal(MealPlanOutcome.Success, current.Outcome);
        Assert.Equal((whish.PaymentId, "Pending"), (current.Value!.PaymentId, current.Value.Status));
        Assert.Null(current.Value.CheckoutPath);
        Assert.Equal(checks, fx.Provider.StatusChecks);
        Assert.Equal("Pending", (await fx.PaymentAsync(whish.PaymentId)).Status);
        Assert.Equal("PendingDeposit", await fx.AppointmentStatusAsync());
        Assert.NotEqual(card.PaymentId, current.Value.PaymentId);
    }

    [Fact]
    public async Task Without_an_open_attempt_the_newest_is_current()
    {
        var fx = await Fx.CreateAsync();
        var first = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        fx.Clock.Set(Start.AddMinutes(1));
        await fx.Service().CancelAttemptAsync(fx.UserId, fx.AppointmentId, first.PaymentId, default);
        var second = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "OMT", default)).Value!;
        await fx.Service().CancelAttemptAsync(fx.UserId, fx.AppointmentId, second.PaymentId, default);

        var current = (await fx.Service().GetCurrentAttemptAsync(fx.UserId, fx.AppointmentId, default)).Value!;
        Assert.Equal((second.PaymentId, "Failed", "Abandoned"), (current.PaymentId, current.Status, current.StatusReason));
    }

    [Fact]
    public async Task The_current_attempt_is_only_shown_to_its_owner()
    {
        var fx = await Fx.CreateAsync();
        Assert.Equal(MealPlanOutcome.NotFound, (await fx.Service().GetCurrentAttemptAsync(fx.UserId, fx.AppointmentId, default)).Outcome);
        await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default);
        Assert.Equal(MealPlanOutcome.NotFound, (await fx.Service().GetCurrentAttemptAsync(fx.OtherUserId, fx.AppointmentId, default)).Outcome);
        Assert.Equal(MealPlanOutcome.NotRegularUser, (await fx.Service().GetCurrentAttemptAsync(fx.DietitianId, fx.AppointmentId, default)).Outcome);
        fx.TrustedConfigured = false;
        Assert.Equal(MealPlanOutcome.Blocked, (await fx.Service().GetCurrentAttemptAsync(fx.UserId, fx.AppointmentId, default)).Outcome);
    }

    [Fact]
    public async Task A_simulated_checkout_choice_goes_through_the_callback_path_and_backend_verification()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var reference = (await fx.PaymentAsync(view.PaymentId)).ProviderReference!;
        var checks = fx.Provider.StatusChecks;

        var outcome = await fx.Service().SubmitSimulatedCheckoutAsync(reference, Fx.Token(view.CheckoutPath!), SimulatedCheckoutAction.Pay, default);
        Assert.Equal(SimulatedSubmissionOutcome.Submitted, outcome);
        Assert.Equal(checks + 1, fx.Provider.StatusChecks);
        Assert.Equal(("Succeeded", "Booked"), ((await fx.PaymentAsync(view.PaymentId)).Status, await fx.AppointmentStatusAsync()));
        await using var db = fx.Context();
        Assert.Equal("Applied", (await db.PaymentCallbackEvents.SingleAsync()).Outcome);

        var again = await fx.Service().SubmitSimulatedCheckoutAsync(reference, Fx.Token(view.CheckoutPath!), SimulatedCheckoutAction.Pay, default);
        Assert.Equal(SimulatedSubmissionOutcome.Closed, again);
    }

    [Theory]
    [InlineData(SimulatedCheckoutAction.Decline, "Declined")]
    [InlineData(SimulatedCheckoutAction.Cancel, "Abandoned")]
    public async Task Declining_or_cancelling_on_the_checkout_page_fails_the_attempt(SimulatedCheckoutAction action, string reason)
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var reference = (await fx.PaymentAsync(view.PaymentId)).ProviderReference!;
        Assert.Equal(SimulatedSubmissionOutcome.Submitted,
            await fx.Service().SubmitSimulatedCheckoutAsync(reference, Fx.Token(view.CheckoutPath!), action, default));
        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("Failed", reason), (row.Status, row.StatusReason));
    }

    [Fact]
    public async Task Unknown_references_and_wrong_tokens_get_the_same_not_found_and_change_nothing()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var reference = (await fx.PaymentAsync(view.PaymentId)).ProviderReference!;

        Assert.Equal(SimulatedSubmissionOutcome.NotFound,
            await fx.Service().SubmitSimulatedCheckoutAsync(reference, "wrong-token", SimulatedCheckoutAction.Pay, default));
        Assert.Equal(SimulatedSubmissionOutcome.NotFound,
            await fx.Service().SubmitSimulatedCheckoutAsync("sim-unknown", Fx.Token(view.CheckoutPath!), SimulatedCheckoutAction.Pay, default));
        Assert.Equal(SimulatedSubmissionOutcome.NotFound,
            await fx.Service().SubmitSimulatedCheckoutAsync(reference, "", SimulatedCheckoutAction.Pay, default));
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
        Assert.Equal(ProviderPaymentState.Pending, (await fx.Simulator.GetStatusAsync(reference, default)).State);

        var off = await Fx.CreateAsync(methods: ("Disabled", "Disabled", "Disabled"));
        Assert.Equal(SimulatedSubmissionOutcome.NotFound,
            await off.Service().SubmitSimulatedCheckoutAsync(reference, Fx.Token(view.CheckoutPath!), SimulatedCheckoutAction.Pay, default));
        Assert.False(off.Service().SimulatedMethodsEnabled);
        Assert.True(fx.Service().SimulatedMethodsEnabled);
    }

    [Fact]
    public async Task A_checkout_payment_during_a_provider_outage_stays_pending_and_is_settled_later()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var reference = (await fx.PaymentAsync(view.PaymentId)).ProviderReference!;
        fx.Provider.StatusUnavailable = true;

        Assert.Equal(SimulatedSubmissionOutcome.Submitted,
            await fx.Service().SubmitSimulatedCheckoutAsync(reference, Fx.Token(view.CheckoutPath!), SimulatedCheckoutAction.Pay, default));
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
        await using (var db = fx.Context())
        {
            Assert.Empty(await db.PaymentCallbackEvents.ToListAsync());
        }

        fx.Provider.StatusUnavailable = false;
        var verified = await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default);
        Assert.Equal("Succeeded", verified.Value!.Status);
    }

    [Fact]
    public async Task The_isolated_test_deposit_is_refused_while_simulated_payment_is_enabled()
    {
        var fx = await Fx.CreateAsync();
        var booking = new AppointmentBookingService(
            fx, fx, fx.Clock, new FakeHostEnvironment(Isolated),
            Microsoft.Extensions.Options.Options.Create(new AppointmentBookingOptions { IsolatedTestDepositsEnabled = true }),
            fx.Service());
        var refused = await booking.PayDepositAsync(
            fx.UserId, fx.AppointmentId, new SmartNutrition.Models.Professional.PayAppointmentDepositRequest { Method = "Card", IsolatedTestSettle = true }, default);
        Assert.Equal((MealPlanOutcome.InvalidRequest, DepositPaymentMessages.TestDepositsDisabled), (refused.Outcome, refused.Message));
        Assert.Empty(await fx.PaymentsAsync());
        Assert.Equal("PendingDeposit", await fx.AppointmentStatusAsync());

        var off = await Fx.CreateAsync(methods: ("Disabled", "Disabled", "Disabled"));
        var allowed = new AppointmentBookingService(
            off, off, off.Clock, new FakeHostEnvironment(Isolated),
            Microsoft.Extensions.Options.Options.Create(new AppointmentBookingOptions { IsolatedTestDepositsEnabled = true }),
            off.Service());
        var paid = await allowed.PayDepositAsync(
            off.UserId, off.AppointmentId, new SmartNutrition.Models.Professional.PayAppointmentDepositRequest { Method = "Card", IsolatedTestSettle = true }, default);
        Assert.Equal((MealPlanOutcome.Success, "Booked"), (paid.Outcome, paid.Value!.Status));
    }

    [Fact]
    public async Task Concurrent_callbacks_and_returns_settle_the_deposit_exactly_once()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var callback = await fx.PayAsync(view, verify: false);

        var work = new List<Task>();
        for (var i = 0; i < 5; i++)
        {
            work.Add(fx.Service().HandleCallbackAsync("Simulated", callback, default));
            work.Add(fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default));
        }

        await Task.WhenAll(work);
        var payments = await fx.PaymentsAsync();
        Assert.Equal(new[] { "Succeeded" }, payments.Select(item => item.Status));
        Assert.Equal("Booked", await fx.AppointmentStatusAsync());
        await using var db = fx.Context();
        Assert.Single(await db.PaymentCallbackEvents.ToListAsync());
    }

    // ---------- Late and duplicate payments, reversal ----------

    [Fact]
    public async Task A_payment_after_the_hold_never_confirms_and_is_reversed_with_the_simulated_label()
    {
        var fx = await Fx.CreateAsync(lateWindow: true);
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        fx.Clock.Set(new DateTimeOffset(HoldDeadline.AddMinutes(2), TimeSpan.Zero));
        await fx.PayAsync(view, verify: false);

        var after = (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!;
        Assert.Equal(("Reversed", "LateAfterHold", "Cancelled"), (after.Status, after.StatusReason, after.AppointmentStatus));
        Assert.Equal("Simulated reversal – no real refund", after.ReversalLabel);
        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.StartsWith("simrev-", row.ReversalReference);
        Assert.Equal(1, row.ReversalAttempts);
        Assert.DoesNotContain(await fx.PaymentsAsync(), item => item.Status == "Succeeded");
    }

    [Fact]
    public async Task When_the_database_clock_refuses_confirmation_the_payment_is_recorded_for_reversal()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        await fx.PayAsync(view, verify: false);
        var refusedOnce = false;
        fx.Refusal = context =>
        {
            if (refusedOnce || !context.ChangeTracker.Entries<Payment>().Any(entry => entry.Entity.Status == "Succeeded" && entry.State == EntityState.Modified))
            {
                return null;
            }

            refusedOnce = true;
            return "P0001: deposit_hold_expired";
        };

        var after = (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!;
        Assert.True(refusedOnce);
        Assert.Equal(("Reversed", "LateAfterHold", "Cancelled"), (after.Status, after.StatusReason, after.AppointmentStatus));
    }

    [Fact]
    public async Task A_second_settlement_for_a_paid_appointment_is_a_duplicate_and_the_booking_is_kept()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        await fx.PayAsync(view, verify: false);
        await using (var db = fx.Context())
        {
            // Another deposit settled first (for example an FR-063 isolated test settlement).
            var settled = fx.Row("Succeeded", null, reference: "fr063-isolated-test");
            settled.Provider = "IsolatedTest";
            settled.AttemptExpiresAt = null;
            db.Payments.Add(settled);
            (await db.Appointments.SingleAsync()).Status = "Booked";
            await db.SaveChangesAsync();
        }

        var after = (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!;
        Assert.Equal(("Reversed", "Duplicate", "Booked"), (after.Status, after.StatusReason, after.AppointmentStatus));
        Assert.Single(await fx.PaymentsAsync(), item => item.Status == "Succeeded");
    }

    [Fact]
    public async Task A_paid_amount_that_differs_from_the_attempt_is_never_confirmed_and_reversal_needs_a_matching_amount()
    {
        var fx = await Fx.CreateAsync();
        var checkout = await fx.Simulator.CreateCheckoutAsync(new ProviderCheckoutRequest(Guid.NewGuid(), 20.00m, "USD", "Card", Start.AddMinutes(20)), default);
        var row = fx.Row("Pending", null, reference: checkout.ProviderReference);
        await using (var db = fx.Context())
        {
            db.Payments.Add(row);
            await db.SaveChangesAsync();
        }

        fx.Simulator.Submit(checkout.ProviderReference, Fx.Token(checkout.CheckoutPath), SimulatedCheckoutAction.Pay);
        var after = (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, row.PaymentID, default)).Value!;

        Assert.Equal(("RefundPending", "AmountMismatch", "PendingDeposit"), (after.Status, after.StatusReason, after.AppointmentStatus));
        var stored = await fx.PaymentAsync(row.PaymentID);
        Assert.Null(stored.ReversalReference);
        Assert.Equal(1, stored.ReversalAttempts);
    }

    [Fact]
    public async Task A_failed_reversal_stays_refund_pending_and_a_later_retry_reverses_it()
    {
        var fx = await Fx.CreateAsync(lateWindow: true, forceReversalFailure: true);
        var view = await fx.LatePaymentAsync();
        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("RefundPending", "LateAfterHold", 1), (row.Status, row.StatusReason, row.ReversalAttempts));
        Assert.Null(row.ReversalReference);
        Assert.Equal(DepositPaymentMessages.LatePayment, (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!.Notice);

        Assert.Equal(0, await fx.Service().RetryReversalsAsync(50, default));
        fx.Options.Simulated.ForceReversalFailure = false;
        Assert.Equal(1, await fx.Service().RetryReversalsAsync(50, default));

        row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("Reversed", "LateAfterHold"), (row.Status, row.StatusReason));
        Assert.Equal(4, row.ReversalAttempts);
        Assert.Equal(0, await fx.Service().RetryReversalsAsync(50, default));
    }

    [Fact]
    public async Task A_reversal_reported_without_a_reference_is_not_marked_reversed()
    {
        var fx = await Fx.CreateAsync(lateWindow: true);
        fx.Provider.ReversalOverride = new ProviderReversalResult(ProviderReversalOutcome.Reversed, null, PaymentLabels.SimulatedReversal, null);
        var view = await fx.LatePaymentAsync();

        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal("RefundPending", row.Status);
        Assert.Null(row.ReversalReference);
    }

    [Fact]
    public async Task A_lost_record_during_reversal_keeps_the_reason_is_marked_once_and_is_skipped_afterwards()
    {
        var fx = await Fx.CreateAsync(lateWindow: true, forceReversalFailure: true);
        var view = await fx.LatePaymentAsync();
        fx.RestartSimulator();
        fx.Options.Simulated.ForceReversalFailure = false;

        Assert.Equal(0, await fx.Service().RetryReversalsAsync(50, default));
        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("RefundPending", "LateAfterHold"), (row.Status, row.StatusReason));
        Assert.Equal(Start.UtcDateTime.AddMinutes(-5).AddMinutes(32), row.RecordLostAt);
        Assert.Null(row.ReversalReference);
        var attempts = row.ReversalAttempts;

        var reversalCalls = fx.Provider.ReversalCalls;
        fx.Clock.Set(Start.AddHours(1));
        Assert.Equal(0, await fx.Service().RetryReversalsAsync(50, default));
        var shown = (await fx.Service().VerifyAttemptAsync(fx.UserId, fx.AppointmentId, view.PaymentId, default)).Value!;
        Assert.Equal(reversalCalls, fx.Provider.ReversalCalls);
        Assert.True(shown.RecordLost);
        Assert.Equal(DepositPaymentMessages.RecordLost, shown.Notice);
        Assert.Null(shown.ReversalLabel);

        row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(Start.UtcDateTime.AddMinutes(27), row.RecordLostAt);
        Assert.Equal(attempts, row.ReversalAttempts);
        Assert.Equal("LateAfterHold", row.StatusReason);
    }

    // ---------- Background checks ----------

    [Fact]
    public async Task The_backup_check_settles_quiet_attempts_expires_old_ones_and_leaves_recent_ones()
    {
        var fx = await Fx.CreateAsync();
        var paid = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        await fx.PayAsync(paid, verify: false);
        Assert.Equal(0, await fx.Service().VerifyDueAttemptsAsync(50, default));

        fx.Clock.Set(Start.AddSeconds(59));
        Assert.Equal(0, await fx.Service().VerifyDueAttemptsAsync(50, default));
        fx.Clock.Set(Start.AddSeconds(60));
        Assert.Equal(1, await fx.Service().VerifyDueAttemptsAsync(50, default));
        Assert.Equal("Succeeded", (await fx.PaymentAsync(paid.PaymentId)).Status);

        var other = await Fx.CreateAsync();
        var unpaid = (await other.Service().StartAttemptAsync(other.UserId, other.AppointmentId, "Card", default)).Value!;
        other.Clock.Set(new DateTimeOffset(HoldDeadline, TimeSpan.Zero));
        Assert.Equal(1, await other.Service().VerifyDueAttemptsAsync(50, default));
        var expired = await other.PaymentAsync(unpaid.PaymentId);
        Assert.Equal(("Failed", "Expired"), (expired.Status, expired.StatusReason));
    }

    [Fact]
    public async Task The_backup_check_keeps_attempts_pending_while_the_provider_is_down()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        fx.Clock.Set(new DateTimeOffset(HoldDeadline, TimeSpan.Zero));
        fx.Provider.Unavailable = true;
        Assert.Equal(0, await fx.Service().VerifyDueAttemptsAsync(50, default));
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
    }

    // ---------- FR-065 / FR-068 preservation ----------

    [Fact]
    public async Task Cancelling_an_unpaid_appointment_closes_its_attempt()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var cancelled = await fx.Booking().CancelAsync(fx.UserId, fx.AppointmentId, default);

        Assert.Equal(("Cancelled", "Failed"), (cancelled.Value!.Status, cancelled.Value.PaymentStatus));
        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("Failed", "AppointmentCancelled"), (row.Status, row.StatusReason));
        Assert.False(fx.Simulator.Submit(row.ProviderReference!, Fx.Token(view.CheckoutPath!), SimulatedCheckoutAction.Pay).Accepted);
    }

    [Fact]
    public async Task A_checkout_paid_just_before_cancellation_is_reversed_and_the_appointment_stays_cancelled()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        await fx.PayAsync(view, verify: false);
        await fx.Booking().CancelAsync(fx.UserId, fx.AppointmentId, default);

        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("Reversed", "AppointmentCancelled"), (row.Status, row.StatusReason));
        Assert.Equal("Cancelled", await fx.AppointmentStatusAsync());
    }

    [Fact]
    public async Task Cancellation_still_succeeds_when_the_provider_is_down()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        fx.Provider.Unavailable = true;
        var cancelled = await fx.Booking().CancelAsync(fx.UserId, fx.AppointmentId, default);

        Assert.Equal(MealPlanOutcome.Success, cancelled.Outcome);
        Assert.Equal("Cancelled", await fx.AppointmentStatusAsync());
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
        fx.Provider.Unavailable = false;
        fx.Clock.Set(new DateTimeOffset(HoldDeadline, TimeSpan.Zero));
        Assert.Equal(1, await fx.Service().VerifyDueAttemptsAsync(50, default));
        Assert.Equal(("Failed", "Expired"), ((await fx.PaymentAsync(view.PaymentId)).Status, (await fx.PaymentAsync(view.PaymentId)).StatusReason));
    }

    [Fact]
    public async Task The_booking_shows_the_settled_deposit_even_when_a_later_attempt_exists()
    {
        var fx = await Fx.CreateAsync(status: "Booked");
        await using (var db = fx.Context())
        {
            var settled = fx.Row("Succeeded", null, reference: "settled");
            settled.CreatedAt = Start.UtcDateTime.AddMinutes(-4);
            var later = fx.Row("Reversed", "Duplicate", reference: "later");
            later.CreatedAt = Start.UtcDateTime.AddMinutes(-1);
            db.Payments.AddRange(settled, later);
            await db.SaveChangesAsync();
        }

        var shown = await fx.Booking().GetMineAsync(fx.UserId, fx.AppointmentId, default);
        Assert.Equal("Succeeded", shown.Value!.PaymentStatus);
    }

    [Theory]
    [InlineData("RefundPending", "Duplicate", 1)]
    [InlineData("Failed", "Declined", 0)]
    [InlineData("Reversed", "Duplicate", 0)]
    public async Task The_current_attempt_keeps_the_settled_deposit_and_counts_payments_being_returned(
        string laterStatus, string laterReason, int expectedBeingReturned)
    {
        // Approval clarification 5: a later failed or returned attempt never hides the settled deposit.
        var fx = await Fx.CreateAsync(status: "Booked");
        Payment settled;
        await using (var db = fx.Context())
        {
            settled = fx.Row("Succeeded", null, reference: "settled");
            settled.CreatedAt = Start.UtcDateTime.AddMinutes(-4);
            var later = fx.Row(laterStatus, laterReason, reference: "later");
            later.CreatedAt = Start.UtcDateTime.AddMinutes(-1);
            db.Payments.AddRange(settled, later);
            await db.SaveChangesAsync();
        }

        var current = (await fx.Service().GetCurrentAttemptAsync(fx.UserId, fx.AppointmentId, default)).Value!;
        Assert.Equal((settled.PaymentID, "Succeeded"), (current.PaymentId, current.Status));
        // BR-060: a payment still being returned stays visible next to the settled deposit.
        Assert.Equal(expectedBeingReturned, current.OtherPaymentsBeingReturned);
        Assert.Equal(expectedBeingReturned, PaymentAttemptResponse.From(current, includeCheckoutPath: false).OtherPaymentsBeingReturned);
    }

    [Fact]
    public async Task A_refunded_deposit_after_a_dietitian_cancellation_stays_the_current_attempt()
    {
        var fx = await Fx.CreateAsync(status: "Cancelled");
        Payment refunded;
        await using (var db = fx.Context())
        {
            refunded = fx.Row("Refunded", null, reference: "settled");
            refunded.CreatedAt = Start.UtcDateTime.AddMinutes(-4);
            var later = fx.Row("Failed", "Abandoned", reference: "later");
            later.CreatedAt = Start.UtcDateTime.AddMinutes(-1);
            db.Payments.AddRange(refunded, later);
            await db.SaveChangesAsync();
        }

        var current = (await fx.Service().GetCurrentAttemptAsync(fx.UserId, fx.AppointmentId, default)).Value!;
        Assert.Equal((refunded.PaymentID, "Refunded", 0), (current.PaymentId, current.Status, current.OtherPaymentsBeingReturned));
    }

    [Fact]
    public async Task An_open_attempt_reports_no_other_payment_being_returned()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        Assert.Equal(("Pending", 0), (view.Status, view.OtherPaymentsBeingReturned));
    }

    [Fact]
    public async Task Without_payment_processing_the_booking_service_cancels_exactly_as_before()
    {
        var fx = await Fx.CreateAsync();
        var plain = new AppointmentBookingService(fx, fx, fx.Clock, new FakeHostEnvironment("Production"));
        var cancelled = await plain.CancelAsync(fx.UserId, fx.AppointmentId, default);
        Assert.Equal(("Cancelled", (string?)null), (cancelled.Value!.Status, cancelled.Value.PaymentStatus));
    }

    // ---------- FR-004 ----------

    [Fact]
    public async Task Background_processing_works_for_anonymized_payments_without_a_user()
    {
        var fx = await Fx.CreateAsync(lateWindow: true, forceReversalFailure: true);
        var view = await fx.LatePaymentAsync();
        await using (var db = fx.Context())
        {
            (await db.Payments.SingleAsync()).UserID = null;
            db.Users.Remove(await db.Users.SingleAsync(item => item.UserID == fx.UserId));
            await db.SaveChangesAsync();
        }

        fx.Options.Simulated.ForceReversalFailure = false;
        Assert.Equal(1, await fx.Service().RetryReversalsAsync(50, default));
        Assert.Equal("Reversed", (await fx.PaymentAsync(view.PaymentId)).Status);
    }

    [Fact]
    public async Task A_payment_whose_reference_was_cleared_is_never_sent_for_reversal_or_claimed_reversed()
    {
        var fx = await Fx.CreateAsync(lateWindow: true, forceReversalFailure: true);
        var view = await fx.LatePaymentAsync();
        await using (var db = fx.Context())
        {
            (await db.Payments.SingleAsync()).ProviderReference = null;
            await db.SaveChangesAsync();
        }

        fx.Options.Simulated.ForceReversalFailure = false;
        var calls = fx.Provider.ReversalCalls;
        Assert.Equal(0, await fx.Service().RetryReversalsAsync(50, default));
        Assert.Equal(calls, fx.Provider.ReversalCalls);
        Assert.Equal("RefundPending", (await fx.PaymentAsync(view.PaymentId)).Status);
    }

    [Fact]
    public async Task Views_and_logs_carry_no_card_or_wallet_data()
    {
        var properties = typeof(DepositAttemptView).GetProperties().Select(item => item.Name.ToLowerInvariant()).ToList();
        foreach (var forbidden in new[] { "card", "cvv", "pin", "pan", "token", "secret", "password", "reference" })
        {
            Assert.DoesNotContain(properties, name => name.Contains(forbidden, StringComparison.Ordinal) && name != "providerreference");
        }

        Assert.DoesNotContain("ProviderReference", typeof(DepositAttemptView).GetProperties().Select(item => item.Name));
        await Task.CompletedTask;
    }

    // ---------- Fixture ----------

    /// <summary>In-memory FR-069 fixture; the Phase 4 endpoint tests host the real controllers on it.</summary>
    internal sealed class Fx : IUserDatabase, ITrustedDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString();
        private readonly (string Card, string Whish, string Omt) _methods;

        private Fx((string, string, string) methods, PaymentOptions options)
        {
            _methods = methods;
            Options = options;
            Provider = new CountingProvider(NewSimulator());
        }

        public Guid UserId { get; } = Guid.NewGuid();
        public Guid OtherUserId { get; } = Guid.NewGuid();
        public Guid DietitianId { get; } = Guid.NewGuid();
        public Guid AppointmentId { get; } = Guid.NewGuid();
        public AdjustableClock Clock { get; } = new(Start);
        public PaymentOptions Options { get; }
        public CountingProvider Provider { get; private set; }
        public SimulatedPaymentProvider Simulator => Provider.Inner;
        public bool TrustedConfigured { get; set; } = true;
        public Func<DbContext, string?>? Refusal { get; set; }

        /// <summary>FR-073: stands in for a PostgreSQL trigger refusal that carries its own exception.</summary>
        public Func<DbContext, Exception?>? Failure { get; set; }

        public bool IsConfigured => true;

        bool ITrustedDatabase.IsConfigured => TrustedConfigured;

        public static async Task<Fx> CreateAsync(
            decimal price = 55m,
            string currency = "USD",
            string status = "PendingDeposit",
            TimeSpan? startsIn = null,
            (string, string, string)? methods = null,
            bool lateWindow = false,
            bool forceReversalFailure = false)
        {
            var options = new PaymentOptions
            {
                Simulated = { LatePaymentWindowEnabled = lateWindow, ForceReversalFailure = forceReversalFailure },
            };
            var fx = new Fx(methods ?? ("Simulated", "Simulated", "Simulated"), options);
            await using var db = fx.Context();
            db.Users.AddRange(
                new User { UserID = fx.UserId, FullName = "Payer", Email = $"{fx.UserId:N}@user.test", Role = "User", CreatedAt = HoldCreated },
                new User { UserID = fx.OtherUserId, FullName = "Other", Email = $"{fx.OtherUserId:N}@user.test", Role = "User", CreatedAt = HoldCreated },
                new User { UserID = fx.DietitianId, FullName = "Dietitian", Email = $"{fx.DietitianId:N}@dietitian.test", Role = "Dietitian", CreatedAt = HoldCreated });
            db.Dietitians.Add(new Dietitian
            {
                DietitianID = fx.DietitianId,
                VerificationStatus = "Verified",
                ConsultationPrice = price,
                ConsultationCurrency = currency,
                OffersOnline = true,
            });
            var starts = Start.UtcDateTime + (startsIn ?? TimeSpan.FromDays(2));
            db.Appointments.Add(new Appointment
            {
                AppointmentID = fx.AppointmentId,
                UserID = fx.UserId,
                DietitianID = fx.DietitianId,
                StartsAt = starts,
                EndsAt = starts.AddHours(1),
                Mode = "Online",
                Status = status,
                ConsultationPriceSnapshot = price,
                ConsultationCurrency = currency,
                RequiredDepositAmount = AppointmentBookingService.DepositOf(price),
                CreatedAt = HoldCreated,
            });
            await db.SaveChangesAsync();
            return fx;
        }

        public DepositPaymentService Service() => new(this, this, Catalog(), Clock);

        public PaymentMethodCatalog Catalog()
        {
            var values = IsolatedValues();
            values["Payments:Methods:Card"] = _methods.Card;
            values["Payments:Methods:Whish"] = _methods.Whish;
            values["Payments:Methods:OMT"] = _methods.Omt;
            var plan = PaymentMethodPlan.Resolve(Configuration(values), new FakeHostEnvironment(Isolated));
            return new PaymentMethodCatalog(plan, plan.UsesSimulated ? new IPaymentProvider[] { Provider } : Array.Empty<IPaymentProvider>());
        }

        public AppointmentBookingService Booking() =>
            new(this, this, Clock, new FakeHostEnvironment("Production"), null, Service());

        /// <summary>An API restart: a new simulator instance that knows none of the earlier references.</summary>
        public void RestartSimulator() => Provider = Provider.Restarted(NewSimulator());

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_name)
                .AddInterceptors(new RefusingInterceptor(this))
                .Options);

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        Task<UserDatabaseScope> ITrustedDatabase.BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        public Payment Row(string status, string? reason, string reference) => new()
        {
            PaymentID = Guid.NewGuid(),
            UserID = UserId,
            AppointmentID = AppointmentId,
            Amount = 27.50m,
            Currency = "USD",
            Method = "Card",
            Purpose = "AppointmentDeposit",
            Provider = "Simulated",
            ProviderReference = reference,
            Status = status,
            StatusReason = reason,
            AttemptExpiresAt = HoldDeadline,
            CreatedAt = HoldCreated,
        };

        public async Task<Payment> PaymentAsync(Guid paymentId)
        {
            await using var db = Context();
            return await db.Payments.AsNoTracking().SingleAsync(item => item.PaymentID == paymentId);
        }

        public async Task<List<Payment>> PaymentsAsync()
        {
            await using var db = Context();
            return await db.Payments.AsNoTracking().OrderBy(item => item.CreatedAt).ToListAsync();
        }

        public async Task<string> AppointmentStatusAsync()
        {
            await using var db = Context();
            return (await db.Appointments.AsNoTracking().SingleAsync()).Status;
        }

        /// <summary>Pays the attempt on the simulated checkout page; optionally lets the app return.</summary>
        public async Task<ProviderCallbackEnvelope> PayAsync(DepositAttemptView view, bool verify = false)
        {
            var reference = (await PaymentAsync(view.PaymentId)).ProviderReference!;
            var submission = Simulator.Submit(reference, Token(view.CheckoutPath!), SimulatedCheckoutAction.Pay);
            Assert.True(submission.Accepted, submission.RefusalCode);
            if (verify)
            {
                await Service().VerifyAttemptAsync(UserId, AppointmentId, view.PaymentId, default);
            }

            return submission.Callback!;
        }

        /// <summary>Starts at Start, pays two minutes after the hold ended (late window), lets the app return.</summary>
        public async Task<DepositAttemptView> LatePaymentAsync()
        {
            var view = (await Service().StartAttemptAsync(UserId, AppointmentId, "Card", default)).Value!;
            Clock.Set(new DateTimeOffset(HoldDeadline.AddMinutes(2), TimeSpan.Zero));
            await PayAsync(view, verify: true);
            return view;
        }

        public static string Token(string checkoutPath) =>
            checkoutPath[(checkoutPath.IndexOf("#token=", StringComparison.Ordinal) + 7)..];

        private SimulatedPaymentProvider NewSimulator() =>
            new(new StaticMonitor(Options), Clock, Configuration(IsolatedValues()), new FakeHostEnvironment(Isolated));
    }

    /// <summary>Wraps the simulator to count calls and to stand in for an outage or an odd provider answer.</summary>
    internal sealed class CountingProvider(SimulatedPaymentProvider inner) : ISimulatedCheckoutProvider
    {
        public SimulatedCheckoutView? Describe(string providerReference, string token) => Inner.Describe(providerReference, token);

        public SimulatedCheckoutSubmission Submit(string providerReference, string token, SimulatedCheckoutAction action) =>
            Inner.Submit(providerReference, token, action);

        public SimulatedPaymentProvider Inner { get; } = inner;
        public bool Unavailable { get; set; }
        /// <summary>Only the provider's status check is unreachable (checkout and submission still work).</summary>
        public bool StatusUnavailable { get; set; }
        public int CheckoutsCreated { get; private set; }
        public int CheckoutsCancelled { get; private set; }
        public int StatusChecks { get; private set; }
        public int ReversalCalls { get; private set; }
        public ProviderCallbackReadResult? CallbackOverride { get; set; }
        public ProviderReversalResult? ReversalOverride { get; set; }

        public string Name => Inner.Name;
        public bool IsTest => Inner.IsTest;
        public IReadOnlyList<string> SupportedMethods => Inner.SupportedMethods;

        public CountingProvider Restarted(SimulatedPaymentProvider next) => new(next)
        {
            CheckoutsCreated = CheckoutsCreated,
            CheckoutsCancelled = CheckoutsCancelled,
            StatusChecks = StatusChecks,
            ReversalCalls = ReversalCalls,
        };

        public Task<ProviderCheckout> CreateCheckoutAsync(ProviderCheckoutRequest request, CancellationToken cancellationToken)
        {
            Down();
            CheckoutsCreated++;
            return Inner.CreateCheckoutAsync(request, cancellationToken);
        }

        /// <summary>Runs before each status check (Phase 5 tests: ordering and overlapping runs).</summary>
        public Func<string, Task>? BeforeStatusAsync { get; set; }

        public async Task<ProviderPaymentStatus> GetStatusAsync(string providerReference, CancellationToken cancellationToken)
        {
            if (BeforeStatusAsync is { } before)
            {
                await before(providerReference);
            }

            Down();
            if (StatusUnavailable)
            {
                throw new PaymentProviderUnavailableException("Simulated status outage.");
            }

            StatusChecks++;
            return await Inner.GetStatusAsync(providerReference, cancellationToken);
        }

        public Task<string?> GetCheckoutPathAsync(string providerReference, CancellationToken cancellationToken)
        {
            Down();
            return Inner.GetCheckoutPathAsync(providerReference, cancellationToken);
        }

        public ProviderCallbackReadResult ReadCallback(ProviderCallbackEnvelope envelope) =>
            CallbackOverride ?? Inner.ReadCallback(envelope);

        public Task<bool> CancelCheckoutAsync(string providerReference, CancellationToken cancellationToken)
        {
            Down();
            CheckoutsCancelled++;
            return Inner.CancelCheckoutAsync(providerReference, cancellationToken);
        }

        public Task<ProviderReversalResult> ReverseAsync(ProviderReversalRequest request, CancellationToken cancellationToken)
        {
            Down();
            ReversalCalls++;
            return ReversalOverride is { } fixedResult
                ? Task.FromResult(fixedResult)
                : Inner.ReverseAsync(request, cancellationToken);
        }

        private void Down()
        {
            if (Unavailable)
            {
                throw new PaymentProviderUnavailableException("Simulated outage.");
            }
        }
    }

    /// <summary>Stands in for a PostgreSQL trigger or unique-index refusal.</summary>
    private sealed class RefusingInterceptor(Fx fx) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is { } context && fx.Refusal?.Invoke(context) is { } message)
            {
                throw new DbUpdateException(message);
            }

            if (eventData.Context is { } failing && fx.Failure?.Invoke(failing) is { } failure)
            {
                throw failure;
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private static Dictionary<string, string?> IsolatedValues() => new()
    {
        ["Authentication:SupabaseJwt:Issuer"] = "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1",
        ["Authentication:SupabaseJwt:Signing:JwksUri"] = "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/.well-known/jwks.json",
        ["ConnectionStrings:DefaultConnection"] =
            "Host=db.oyfkgluxjnflnppkijyb.supabase.co;Username=postgres.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require",
        ["ConnectionStrings:UserConnection"] =
            "Host=aws-0-example.pooler.supabase.com;Username=smartnutrition_api.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require",
        ["ConnectionStrings:TrustedConnection"] =
            "Host=aws-0-example.pooler.supabase.com;Username=smartnutrition_trusted.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require",
    };

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class FakeHostEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    internal sealed class AdjustableClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public void Set(DateTimeOffset value) => _now = value;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class StaticMonitor(PaymentOptions options) : IOptionsMonitor<PaymentOptions>
    {
        public PaymentOptions CurrentValue => options;

        public PaymentOptions Get(string? name) => options;

        public IDisposable? OnChange(Action<PaymentOptions, string?> listener) => null;
    }
}
