using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-069 Phase 2: provider configuration, environment safeguards and the simulated provider.</summary>
public class SimulatedPaymentProviderTests
{
    private const string Isolated = "Fr060Isolated";
    private const decimal Deposit = 27.50m;
    private static readonly DateTimeOffset Start = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    // ---------- Configuration and environment safeguards ----------

    [Theory]
    [InlineData(Isolated)]
    [InlineData("Production")]
    [InlineData("Development")]
    public void Without_a_payments_section_every_method_is_off_and_no_provider_is_registered(string environment)
    {
        var services = new ServiceCollection();
        var plan = services.AddSmartNutritionPayments(Configuration(IsolatedValues()), Host(environment));
        using var provider = Build(services);

        Assert.Same(PaymentMethodPlan.AllDisabled, plan);
        Assert.Empty(provider.GetServices<IPaymentProvider>());
        Assert.Empty(provider.GetRequiredService<PaymentMethodCatalog>().EnabledMethods);
        Assert.Null(provider.GetRequiredService<PaymentMethodCatalog>().ProviderFor("Card"));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [InlineData("Staging")]
    [InlineData("OAuthLab")]
    [InlineData("DeletionIsolated")]
    [InlineData("fr060isolated-copy")]
    public void Simulator_is_refused_outside_the_isolated_environment(string environment)
    {
        var values = IsolatedValues(WithMethods("Simulated", "Simulated", "Simulated"));

        var error = Assert.Throws<InvalidOperationException>(
            () => PaymentMethodPlan.Resolve(Configuration(values), Host(environment)));
        Assert.Contains("allowed only in the Fr060Isolated environment", error.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddSmartNutritionPayments(Configuration(values), Host(environment)));
    }

    [Fact]
    public void Simulator_is_refused_in_an_isolated_environment_that_fails_its_connection_checks()
    {
        var missing = WithMethods("Simulated", "Disabled", "Disabled");
        var error = Assert.Throws<InvalidOperationException>(
            () => PaymentMethodPlan.Resolve(Configuration(missing), Host(Isolated)));
        Assert.Contains("verified isolated environment", error.Message, StringComparison.Ordinal);

        var shared = IsolatedValues(WithMethods("Simulated", "Disabled", "Disabled"));
        shared["ConnectionStrings:DefaultConnection"] =
            "Host=db.punnhqbwgvprdjrvtwpf.supabase.co;Username=postgres.punnhqbwgvprdjrvtwpf;Password=x;Database=postgres";
        error = Assert.Throws<InvalidOperationException>(
            () => PaymentMethodPlan.Resolve(Configuration(shared), Host(Isolated)));
        Assert.Contains("punnhqbwgvprdjrvtwpf", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("LatePaymentWindowEnabled")]
    [InlineData("ForceReversalFailure")]
    public void Simulator_test_switches_are_refused_outside_the_isolated_environment(string key)
    {
        var values = new Dictionary<string, string?> { [$"Payments:Simulated:{key}"] = "true" };

        Assert.Throws<InvalidOperationException>(
            () => PaymentMethodPlan.Resolve(Configuration(values), Host("Production")));
        Assert.Same(PaymentMethodPlan.AllDisabled, PaymentMethodPlan.Resolve(Configuration(IsolatedValues(values)), Host(Isolated)));
    }

    [Theory]
    [InlineData("Card", "Areeba")]
    [InlineData("Card", "Stripe")]
    [InlineData("Whish", "Whish")]
    [InlineData("Whish", "Live")]
    [InlineData("OMT", "OMT")]
    [InlineData("OMT", "Real")]
    [InlineData("Card", "")]
    [InlineData("Card", "Simulated2")]
    public void No_real_or_unknown_provider_can_be_activated_in_any_environment(string method, string providerName)
    {
        foreach (var environment in new[] { Isolated, "Production" })
        {
            var values = IsolatedValues(new Dictionary<string, string?> { [$"Payments:Methods:{method}"] = providerName });
            var error = Assert.Throws<InvalidOperationException>(
                () => PaymentMethodPlan.Resolve(Configuration(values), Host(environment)));
            Assert.Contains(
                method == "OMT" ? "Real OMT integration is disabled" : "No real payment provider is available",
                error.Message,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Unknown_payment_method_is_refused()
    {
        var values = IsolatedValues(new Dictionary<string, string?> { ["Payments:Methods:Paypal"] = "Simulated" });
        var error = Assert.Throws<InvalidOperationException>(
            () => PaymentMethodPlan.Resolve(Configuration(values), Host(Isolated)));
        Assert.Contains("is not a payment method", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Isolated_environment_offers_card_whish_and_omt_through_the_simulator_as_test_payments()
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new AdjustableClock(Start));
        var configuration = Configuration(IsolatedValues(WithMethods("Simulated", "simulated", "SIMULATED")));
        services.AddSingleton(configuration);
        services.AddSingleton<IHostEnvironment>(Host(Isolated));
        services.AddSmartNutritionPayments(configuration, Host(Isolated));
        using var provider = Build(services);

        var catalog = provider.GetRequiredService<PaymentMethodCatalog>();
        Assert.Equal(["Card", "Whish", "OMT"], catalog.EnabledMethods.Select(item => item.Method));
        Assert.All(catalog.EnabledMethods, item =>
        {
            Assert.Equal("Simulated", item.ProviderName);
            Assert.True(item.IsTest);
            Assert.Equal("Test payment – no money moved", item.TestLabel);
        });

        // One provider instance per API start, shared by every method.
        var simulator = Assert.Single(provider.GetServices<IPaymentProvider>());
        Assert.Same(simulator, provider.GetRequiredService<SimulatedPaymentProvider>());
        Assert.Same(simulator, catalog.ProviderFor("OMT"));
        Assert.Same(simulator, catalog.ProviderNamed("Simulated"));
        Assert.Null(catalog.ProviderNamed("IsolatedTest"));
        Assert.Null(catalog.ProviderNamed(null));
    }

    [Fact]
    public void A_disabled_method_is_not_offered()
    {
        var plan = PaymentMethodPlan.Resolve(
            Configuration(IsolatedValues(WithMethods("Simulated", "Simulated", "Disabled"))), Host(Isolated));
        var catalog = new PaymentMethodCatalog(plan, [NewProvider(new AdjustableClock(Start))]);

        Assert.Equal(["Card", "Whish"], catalog.EnabledMethods.Select(item => item.Method));
        Assert.False(catalog.IsEnabled("OMT"));
        Assert.Null(catalog.ProviderFor("OMT"));
    }

    [Fact]
    public void Catalog_refuses_an_enabled_method_without_its_provider()
    {
        var plan = PaymentMethodPlan.Resolve(
            Configuration(IsolatedValues(WithMethods("Simulated", "Disabled", "Disabled"))), Host(Isolated));

        Assert.Throws<InvalidOperationException>(() => new PaymentMethodCatalog(plan, []));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [InlineData("OAuthLab")]
    public void Simulated_provider_refuses_to_start_outside_the_isolated_environment(string environment)
    {
        Assert.Throws<InvalidOperationException>(() => new SimulatedPaymentProvider(
            new Monitor(new PaymentOptions()), new AdjustableClock(Start), Configuration(IsolatedValues()), Host(environment)));
        Assert.Throws<InvalidOperationException>(() => new SimulatedPaymentProvider(
            new Monitor(new PaymentOptions()), new AdjustableClock(Start), Configuration([]), Host(Isolated)));
    }

    [Fact]
    public void The_simulator_is_the_only_payment_provider_in_the_api_and_it_moves_no_money()
    {
        var implementations = typeof(IPaymentProvider).Assembly.GetTypes()
            .Where(type => typeof(IPaymentProvider).IsAssignableFrom(type) && type is { IsInterface: false, IsAbstract: false })
            .ToList();

        // FR-083's SubscriptionOperations.NoProvider is a private stand-in for methods that never contact a provider:
        // it supports no method and refuses every call, so the simulator is still the only provider that can pay.
        var noProvider = typeof(SmartNutrition.Billing.SubscriptionOperations)
            .GetNestedType("NoProvider", BindingFlags.NonPublic)!;
        Assert.Equal(
            new[] { typeof(SimulatedPaymentProvider), noProvider }.OrderBy(type => type.FullName, StringComparer.Ordinal),
            implementations.OrderBy(type => type.FullName, StringComparer.Ordinal));
        Assert.True(noProvider.IsNestedPrivate);
        var stub = (IPaymentProvider)noProvider.GetField("Instance", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        Assert.True(stub.IsTest);
        Assert.Empty(stub.SupportedMethods);
        // The stub throws before returning a task, so the call itself fails.
        Assert.Throws<InvalidOperationException>(() =>
            { _ = stub.CreateCheckoutAsync(new ProviderCheckoutRequest(Guid.NewGuid(), 1m, "USD", "Card", Start), CancellationToken.None); });
        Assert.Throws<InvalidOperationException>(() =>
            { _ = stub.ReverseAsync(new ProviderReversalRequest("ref", 1m, "USD"), CancellationToken.None); });
        Assert.True(NewProvider(new AdjustableClock(Start)).IsTest);
    }

    [Fact]
    public void Requests_carry_no_card_or_wallet_details_and_the_signing_key_is_never_exposed()
    {
        Assert.Equal(
            ["PaymentId", "Amount", "Currency", "Method", "ExpiresAt"],
            typeof(ProviderCheckoutRequest).GetProperties().Select(property => property.Name));
        Assert.Equal(
            ["ProviderReference", "Amount", "Currency"],
            typeof(ProviderReversalRequest).GetProperties().Select(property => property.Name));

        var publicMembers = typeof(SimulatedPaymentProvider).GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
        Assert.DoesNotContain(publicMembers, member => member switch
        {
            PropertyInfo property => property.PropertyType == typeof(byte[]),
            FieldInfo field => field.FieldType == typeof(byte[]),
            MethodInfo method => method.ReturnType == typeof(byte[]),
            _ => false,
        });
    }

    [Fact]
    public void Labels_use_the_approved_wording()
    {
        Assert.Equal("Test payment – no money moved", PaymentLabels.TestPayment);
        Assert.Equal("Simulated reversal – no real refund", PaymentLabels.SimulatedReversal);
    }

    // ---------- Checkout ----------

    [Fact]
    public async Task Checkout_gets_a_unique_reference_from_this_instance_and_keeps_the_given_expiry()
    {
        var clock = new AdjustableClock(Start);
        var provider = NewProvider(clock);
        var deadline = Start.AddMinutes(30);

        var first = await provider.CreateCheckoutAsync(Request(deadline), default);
        var second = await provider.CreateCheckoutAsync(Request(deadline, "Whish"), default);

        Assert.NotEqual(first.ProviderReference, second.ProviderReference);
        Assert.StartsWith($"sim-{provider.InstanceId:N}-", first.ProviderReference, StringComparison.Ordinal);
        Assert.True(first.ProviderReference.Length <= 160);
        Assert.Equal(deadline, first.ExpiresAt);
        Assert.StartsWith($"/api/payments/simulated/checkout/{first.ProviderReference}#token=", first.CheckoutPath, StringComparison.Ordinal);
        Assert.NotEqual(Token(first), Token(second));

        var status = await provider.GetStatusAsync(first.ProviderReference, default);
        Assert.Equal(ProviderPaymentState.Pending, status.State);
        Assert.Null(status.Amount);
        Assert.Null(status.TransactionId);
    }

    [Theory]
    [InlineData("Paypal", 27.50, "USD", 30)]
    [InlineData("Card", 0, "USD", 30)]
    [InlineData("Card", 27.505, "USD", 30)]
    [InlineData("Card", 27.50, "usd", 30)]
    [InlineData("Card", 27.50, "US", 30)]
    [InlineData("Card", 27.50, "USD", 0)]
    [InlineData("Card", 27.50, "USD", -1)]
    public async Task Checkout_refuses_invalid_requests_and_an_already_ended_hold(string method, double amount, string currency, int minutes)
    {
        var provider = NewProvider(new AdjustableClock(Start));
        var request = new ProviderCheckoutRequest(Guid.NewGuid(), (decimal)amount, currency, method, Start.AddMinutes(minutes));

        await Assert.ThrowsAsync<ArgumentException>(() => provider.CreateCheckoutAsync(request, default));
    }

    [Fact]
    public async Task Paying_records_the_charge_and_sends_a_signed_callback_that_is_only_a_hint()
    {
        var provider = NewProvider(new AdjustableClock(Start));
        var checkout = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);

        var view = provider.Describe(checkout.ProviderReference, Token(checkout));
        Assert.NotNull(view);
        Assert.True(view.AcceptsPayment);
        Assert.Equal("Test payment – no money moved", view.Label);
        Assert.Equal(Deposit, view.Amount);

        var paid = provider.Submit(checkout.ProviderReference, Token(checkout), SimulatedCheckoutAction.Pay);
        Assert.True(paid.Accepted);
        Assert.Equal(ProviderPaymentState.Paid, paid.State);

        var status = await provider.GetStatusAsync(checkout.ProviderReference, default);
        Assert.Equal(ProviderPaymentState.Paid, status.State);
        Assert.Equal(Deposit, status.Amount);
        Assert.Equal("USD", status.Currency);
        Assert.StartsWith("simtxn-", status.TransactionId, StringComparison.Ordinal);
        Assert.Equal(Start, status.PaidAt);

        var callback = provider.ReadCallback(paid.Callback!);
        Assert.Equal(ProviderCallbackReadStatus.Valid, callback.Status);
        Assert.Equal(checkout.ProviderReference, callback.Hint!.ProviderReference);
        Assert.Equal("Paid", callback.Hint.ClaimedState);
        Assert.Equal(paid.Callback!.Headers[SimulatedPaymentProvider.EventIdHeader], callback.Hint.EventId);

        // The checkout is closed: a second press changes nothing.
        Assert.Equal("checkout_closed", provider.Submit(checkout.ProviderReference, Token(checkout), SimulatedCheckoutAction.Decline).RefusalCode);
    }

    [Theory]
    [InlineData(SimulatedCheckoutAction.Decline, ProviderPaymentState.Declined)]
    [InlineData(SimulatedCheckoutAction.Cancel, ProviderPaymentState.Cancelled)]
    public async Task Declining_or_cancelling_on_the_page_closes_the_checkout_unpaid(SimulatedCheckoutAction action, ProviderPaymentState expected)
    {
        var provider = NewProvider(new AdjustableClock(Start));
        var checkout = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);

        var result = provider.Submit(checkout.ProviderReference, Token(checkout), action);
        Assert.True(result.Accepted);
        Assert.Equal(expected.ToString(), provider.ReadCallback(result.Callback!).Hint!.ClaimedState);

        var status = await provider.GetStatusAsync(checkout.ProviderReference, default);
        Assert.Equal(expected, status.State);
        Assert.Null(status.Amount);
        Assert.Equal("checkout_closed", provider.Submit(checkout.ProviderReference, Token(checkout), SimulatedCheckoutAction.Pay).RefusalCode);
    }

    [Fact]
    public async Task The_page_needs_the_attempt_token()
    {
        var provider = NewProvider(new AdjustableClock(Start));
        var checkout = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        var other = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);

        foreach (var token in new[] { "", "not-base64!", Token(other), new string('A', 101) })
        {
            Assert.Equal("checkout_not_found", provider.Submit(checkout.ProviderReference, token, SimulatedCheckoutAction.Pay).RefusalCode);
            Assert.Null(provider.Describe(checkout.ProviderReference, token));
        }

        Assert.Equal(ProviderPaymentState.Pending, (await provider.GetStatusAsync(checkout.ProviderReference, default)).State);
    }

    [Fact]
    public async Task Merchant_cancel_closes_an_open_checkout_but_never_a_paid_one()
    {
        var provider = NewProvider(new AdjustableClock(Start));
        var open = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        var paid = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        provider.Submit(paid.ProviderReference, Token(paid), SimulatedCheckoutAction.Pay);

        Assert.True(await provider.CancelCheckoutAsync(open.ProviderReference, default));
        Assert.False(await provider.CancelCheckoutAsync(open.ProviderReference, default));
        Assert.Equal("checkout_closed", provider.Submit(open.ProviderReference, Token(open), SimulatedCheckoutAction.Pay).RefusalCode);
        Assert.False(await provider.CancelCheckoutAsync(paid.ProviderReference, default));
        Assert.Equal(ProviderPaymentState.Paid, (await provider.GetStatusAsync(paid.ProviderReference, default)).State);
    }

    // ---------- Hold deadline and late-payment window ----------

    [Fact]
    public async Task Without_the_late_window_payment_stops_at_the_hold_deadline()
    {
        var clock = new AdjustableClock(Start);
        var provider = NewProvider(clock);
        var checkout = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);

        clock.Set(Start.AddMinutes(30));
        Assert.False(provider.Describe(checkout.ProviderReference, Token(checkout))!.AcceptsPayment);
        Assert.Equal("checkout_closed", provider.Submit(checkout.ProviderReference, Token(checkout), SimulatedCheckoutAction.Pay).RefusalCode);
        Assert.Equal(ProviderPaymentState.Expired, (await provider.GetStatusAsync(checkout.ProviderReference, default)).State);
    }

    [Fact]
    public async Task With_the_late_window_payment_is_accepted_for_five_minutes_after_the_deadline_only()
    {
        var clock = new AdjustableClock(Start);
        var options = new PaymentOptions { Simulated = { LatePaymentWindowEnabled = true } };
        var provider = NewProvider(clock, options);
        var deadline = Start.AddMinutes(30);
        var late = await provider.CreateCheckoutAsync(Request(deadline), default);
        var tooLate = await provider.CreateCheckoutAsync(Request(deadline), default);

        clock.Set(deadline.AddMinutes(4));
        Assert.Equal(ProviderPaymentState.Pending, (await provider.GetStatusAsync(late.ProviderReference, default)).State);
        var paid = provider.Submit(late.ProviderReference, Token(late), SimulatedCheckoutAction.Pay);
        Assert.True(paid.Accepted);
        var status = await provider.GetStatusAsync(late.ProviderReference, default);
        Assert.Equal(ProviderPaymentState.Paid, status.State);
        Assert.True(status.PaidAt > deadline, "a late payment carries its real time, after the hold deadline");

        clock.Set(deadline + SimulatedPaymentProvider.LatePaymentWindow);
        Assert.Equal("checkout_closed", provider.Submit(tooLate.ProviderReference, Token(tooLate), SimulatedCheckoutAction.Pay).RefusalCode);
        Assert.Equal(ProviderPaymentState.Expired, (await provider.GetStatusAsync(tooLate.ProviderReference, default)).State);
    }

    // ---------- API restart ----------

    [Fact]
    public async Task After_a_restart_old_references_are_lost_never_pending_or_paid()
    {
        var clock = new AdjustableClock(Start);
        var before = NewProvider(clock);
        var pending = await before.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        var paid = await before.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        var paidSubmission = before.Submit(paid.ProviderReference, Token(paid), SimulatedCheckoutAction.Pay);

        var after = NewProvider(clock); // a new API start
        Assert.NotEqual(before.InstanceId, after.InstanceId);

        foreach (var checkout in new[] { pending, paid })
        {
            var status = await after.GetStatusAsync(checkout.ProviderReference, default);
            Assert.Equal(ProviderPaymentState.RecordLost, status.State);
            Assert.Null(status.Amount);
            Assert.Null(after.Describe(checkout.ProviderReference, Token(checkout)));
            Assert.Equal("checkout_not_found", after.Submit(checkout.ProviderReference, Token(checkout), SimulatedCheckoutAction.Pay).RefusalCode);
            Assert.False(await after.CancelCheckoutAsync(checkout.ProviderReference, default));
        }

        var reversal = await after.ReverseAsync(new ProviderReversalRequest(paid.ProviderReference, Deposit, "USD"), default);
        Assert.Equal(ProviderReversalOutcome.RecordLost, reversal.Outcome);
        Assert.Null(reversal.Label);

        // The old start's signing key is gone: its callbacks no longer verify.
        Assert.Equal(ProviderCallbackReadStatus.Valid, before.ReadCallback(paidSubmission.Callback!).Status);
        Assert.Equal(ProviderCallbackReadStatus.InvalidSignature, after.ReadCallback(paidSubmission.Callback!).Status);

        // A made-up reference with the new instance's prefix is lost too.
        Assert.Equal(
            ProviderPaymentState.RecordLost,
            (await after.GetStatusAsync($"sim-{after.InstanceId:N}-0000", default)).State);
        Assert.Equal(ProviderPaymentState.RecordLost, (await after.GetStatusAsync("", default)).State);
    }

    [Fact]
    public async Task A_lost_attempt_can_be_retried_within_the_original_hold_which_is_never_extended()
    {
        var clock = new AdjustableClock(Start);
        var holdDeadline = Start.AddMinutes(30);
        var before = NewProvider(clock);
        await before.CreateCheckoutAsync(Request(holdDeadline), default);

        clock.Set(Start.AddMinutes(10));
        var after = NewProvider(clock);
        var retry = await after.CreateCheckoutAsync(Request(holdDeadline), default);
        Assert.Equal(holdDeadline, retry.ExpiresAt);

        var paid = after.Submit(retry.ProviderReference, Token(retry), SimulatedCheckoutAction.Pay);
        Assert.True(paid.Accepted);
        Assert.Equal(ProviderPaymentState.Paid, (await after.GetStatusAsync(retry.ProviderReference, default)).State);

        // A second retry made late in the hold still ends at the original deadline.
        clock.Set(Start.AddMinutes(25));
        var lastRetry = await after.CreateCheckoutAsync(Request(holdDeadline), default);
        clock.Set(holdDeadline);
        Assert.Equal("checkout_closed", after.Submit(lastRetry.ProviderReference, Token(lastRetry), SimulatedCheckoutAction.Pay).RefusalCode);
        Assert.Equal(ProviderPaymentState.Expired, (await after.GetStatusAsync(lastRetry.ProviderReference, default)).State);

        // Once the hold has ended, no new checkout can be opened at all.
        await Assert.ThrowsAsync<ArgumentException>(() => after.CreateCheckoutAsync(Request(holdDeadline), default));
    }

    // ---------- Callback verification ----------

    [Fact]
    public async Task Callbacks_with_a_changed_body_or_signature_are_rejected()
    {
        var provider = NewProvider(new AdjustableClock(Start));
        var callback = await PaidCallbackAsync(provider);

        var changedBody = callback with { Body = callback.Body.Replace("Paid", "Paid ", StringComparison.Ordinal) };
        Assert.Equal(ProviderCallbackReadStatus.InvalidSignature, provider.ReadCallback(changedBody).Status);

        var signature = callback.Headers[SimulatedPaymentProvider.SignatureHeader];
        var flipped = signature[..^1] + (signature[^1] == '0' ? '1' : '0');
        Assert.Equal(ProviderCallbackReadStatus.InvalidSignature, provider.ReadCallback(WithHeader(callback, SimulatedPaymentProvider.SignatureHeader, flipped)).Status);

        Assert.Equal(
            ProviderCallbackReadStatus.InvalidSignature,
            provider.ReadCallback(WithHeader(callback, SimulatedPaymentProvider.EventIdHeader, "simevt-other")).Status);
        Assert.Equal(
            ProviderCallbackReadStatus.InvalidSignature,
            provider.ReadCallback(WithHeader(callback, SimulatedPaymentProvider.TimestampHeader, (Start.ToUnixTimeSeconds() + 1).ToString())).Status);
    }

    [Fact]
    public async Task Malformed_or_oversized_callbacks_are_rejected()
    {
        var provider = NewProvider(new AdjustableClock(Start));
        var callback = await PaidCallbackAsync(provider);

        foreach (var header in new[] { SimulatedPaymentProvider.EventIdHeader, SimulatedPaymentProvider.TimestampHeader, SimulatedPaymentProvider.SignatureHeader })
        {
            var headers = callback.Headers.Where(pair => pair.Key != header).ToDictionary(pair => pair.Key, pair => pair.Value);
            Assert.Equal(ProviderCallbackReadStatus.Malformed, provider.ReadCallback(callback with { Headers = headers }).Status);
        }

        Assert.Equal(ProviderCallbackReadStatus.Malformed, provider.ReadCallback(WithHeader(callback, SimulatedPaymentProvider.SignatureHeader, "v1=zz")).Status);
        Assert.Equal(ProviderCallbackReadStatus.Malformed, provider.ReadCallback(WithHeader(callback, SimulatedPaymentProvider.TimestampHeader, "-5")).Status);
        Assert.Equal(ProviderCallbackReadStatus.Malformed, provider.ReadCallback(callback with { Body = new string(' ', 4_097) }).Status);

        // Header names are matched without regard to case, as HTTP does.
        var lower = callback.Headers.ToDictionary(pair => pair.Key.ToLowerInvariant(), pair => pair.Value);
        Assert.Equal(ProviderCallbackReadStatus.Valid, provider.ReadCallback(callback with { Headers = lower }).Status);
    }

    [Fact]
    public async Task Callbacks_outside_the_five_minute_window_are_stale()
    {
        var clock = new AdjustableClock(Start);
        var provider = NewProvider(clock);
        var callback = await PaidCallbackAsync(provider);

        clock.Set(Start.AddMinutes(5));
        Assert.Equal(ProviderCallbackReadStatus.Valid, provider.ReadCallback(callback).Status);
        clock.Set(Start.AddMinutes(5).AddSeconds(1));
        Assert.Equal(ProviderCallbackReadStatus.Stale, provider.ReadCallback(callback).Status);
        clock.Set(Start.AddMinutes(-5).AddSeconds(-1));
        Assert.Equal(ProviderCallbackReadStatus.Stale, provider.ReadCallback(callback).Status);
    }

    [Fact]
    public async Task A_valid_callback_is_not_the_payment_status()
    {
        var provider = NewProvider(new AdjustableClock(Start));
        var checkout = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        var paid = provider.Submit(checkout.ProviderReference, Token(checkout), SimulatedCheckoutAction.Pay);
        await provider.ReverseAsync(new ProviderReversalRequest(checkout.ProviderReference, Deposit, "USD"), default);

        // The earlier callback still verifies and still claims Paid, but the provider says Reversed.
        var hint = provider.ReadCallback(paid.Callback!);
        Assert.Equal(ProviderCallbackReadStatus.Valid, hint.Status);
        Assert.Equal("Paid", hint.Hint!.ClaimedState);
        Assert.Equal(ProviderPaymentState.Reversed, (await provider.GetStatusAsync(checkout.ProviderReference, default)).State);
    }

    [Fact]
    public async Task Two_instances_never_accept_each_others_callbacks()
    {
        var clock = new AdjustableClock(Start);
        var first = NewProvider(clock);
        var second = NewProvider(clock);

        Assert.Equal(ProviderCallbackReadStatus.InvalidSignature, second.ReadCallback(await PaidCallbackAsync(first)).Status);
        Assert.Equal(ProviderCallbackReadStatus.InvalidSignature, first.ReadCallback(await PaidCallbackAsync(second)).Status);
    }

    // ---------- Reversal ----------

    [Fact]
    public async Task Reversal_of_a_paid_checkout_is_labelled_simulated_and_repeats_safely()
    {
        var provider = NewProvider(new AdjustableClock(Start));
        var checkout = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        provider.Submit(checkout.ProviderReference, Token(checkout), SimulatedCheckoutAction.Pay);

        var request = new ProviderReversalRequest(checkout.ProviderReference, Deposit, "USD");
        var first = await provider.ReverseAsync(request, default);
        Assert.Equal(ProviderReversalOutcome.Reversed, first.Outcome);
        Assert.Equal("Simulated reversal – no real refund", first.Label);
        Assert.StartsWith($"simrev-{provider.InstanceId:N}-", first.ReversalReference, StringComparison.Ordinal);
        Assert.True(first.ReversalReference!.Length <= 160);

        var again = await provider.ReverseAsync(request, default);
        Assert.Equal(first, again);

        var status = await provider.GetStatusAsync(checkout.ProviderReference, default);
        Assert.Equal(ProviderPaymentState.Reversed, status.State);
        Assert.Equal(Deposit, status.Amount);
    }

    [Fact]
    public async Task Reversal_is_refused_for_an_unpaid_checkout_or_a_different_amount()
    {
        var provider = NewProvider(new AdjustableClock(Start));
        var open = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        var paid = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        provider.Submit(paid.ProviderReference, Token(paid), SimulatedCheckoutAction.Pay);

        var notPaid = await provider.ReverseAsync(new ProviderReversalRequest(open.ProviderReference, Deposit, "USD"), default);
        Assert.Equal((ProviderReversalOutcome.Failed, "not_paid"), (notPaid.Outcome, notPaid.FailureCode));

        foreach (var (amount, currency) in new[] { (20.00m, "USD"), (Deposit, "LBP") })
        {
            var mismatch = await provider.ReverseAsync(new ProviderReversalRequest(paid.ProviderReference, amount, currency), default);
            Assert.Equal((ProviderReversalOutcome.Failed, "amount_mismatch"), (mismatch.Outcome, mismatch.FailureCode));
        }

        Assert.Equal(ProviderPaymentState.Paid, (await provider.GetStatusAsync(paid.ProviderReference, default)).State);
    }

    [Fact]
    public async Task Forced_reversal_failure_keeps_the_payment_paid_until_the_switch_is_turned_off()
    {
        var options = new PaymentOptions { Simulated = { ForceReversalFailure = true } };
        var monitor = new Monitor(options);
        var provider = new SimulatedPaymentProvider(monitor, new AdjustableClock(Start), Configuration(IsolatedValues()), Host(Isolated));
        var checkout = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        provider.Submit(checkout.ProviderReference, Token(checkout), SimulatedCheckoutAction.Pay);
        var request = new ProviderReversalRequest(checkout.ProviderReference, Deposit, "USD");

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var failed = await provider.ReverseAsync(request, default);
            Assert.Equal(ProviderReversalOutcome.Failed, failed.Outcome);
            Assert.Equal("forced_failure", failed.FailureCode);
            Assert.Null(failed.ReversalReference);
            Assert.Equal(ProviderPaymentState.Paid, (await provider.GetStatusAsync(checkout.ProviderReference, default)).State);
        }

        monitor.Current = new PaymentOptions();
        var retried = await provider.ReverseAsync(request, default);
        Assert.Equal(ProviderReversalOutcome.Reversed, retried.Outcome);
        Assert.Equal(PaymentLabels.SimulatedReversal, retried.Label);
    }

    // ---------- Helpers ----------

    private static async Task<ProviderCallbackEnvelope> PaidCallbackAsync(SimulatedPaymentProvider provider)
    {
        var checkout = await provider.CreateCheckoutAsync(Request(Start.AddMinutes(30)), default);
        return provider.Submit(checkout.ProviderReference, Token(checkout), SimulatedCheckoutAction.Pay).Callback!;
    }

    private static ProviderCallbackEnvelope WithHeader(ProviderCallbackEnvelope envelope, string name, string value)
    {
        var headers = envelope.Headers.ToDictionary(pair => pair.Key, pair => pair.Value);
        headers[name] = value;
        return envelope with { Headers = headers };
    }

    private static string Token(ProviderCheckout checkout) =>
        checkout.CheckoutPath[(checkout.CheckoutPath.IndexOf("#token=", StringComparison.Ordinal) + 7)..];

    private static ProviderCheckoutRequest Request(DateTimeOffset expiresAt, string method = "Card") =>
        new(Guid.NewGuid(), Deposit, "USD", method, expiresAt);

    private static SimulatedPaymentProvider NewProvider(TimeProvider clock, PaymentOptions? options = null) =>
        new(new Monitor(options ?? new PaymentOptions()), clock, Configuration(IsolatedValues()), Host(Isolated));

    private static ServiceProvider Build(ServiceCollection services)
    {
        services.AddOptions();
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(TimeProvider)))
        {
            services.AddSingleton(TimeProvider.System);
        }

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static Dictionary<string, string?> WithMethods(string card, string whish, string omt) => new()
    {
        ["Payments:Methods:Card"] = card,
        ["Payments:Methods:Whish"] = whish,
        ["Payments:Methods:OMT"] = omt,
    };

    private static Dictionary<string, string?> IsolatedValues(Dictionary<string, string?>? extra = null)
    {
        var values = new Dictionary<string, string?>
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
        foreach (var (key, value) in extra ?? [])
        {
            values[key] = value;
        }

        return values;
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static IHostEnvironment Host(string name) => new FakeHostEnvironment(name);

    private sealed class FakeHostEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class AdjustableClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public void Set(DateTimeOffset value) => _now = value;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class Monitor(PaymentOptions options) : IOptionsMonitor<PaymentOptions>
    {
        public PaymentOptions Current { get; set; } = options;

        public PaymentOptions CurrentValue => Current;

        public PaymentOptions Get(string? name) => Current;

        public IDisposable? OnChange(Action<PaymentOptions, string?> listener) => null;
    }
}
