using System.Net;
using System.Text;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Controllers;
using SmartNutrition.Payments;
using Xunit;
using Fx = SmartNutrition.Tests.DepositPaymentServiceTests.Fx;

namespace SmartNutrition.Tests;

/// <summary>FR-069 Phase 4: POST /api/payments/callbacks/{provider} over HTTP.</summary>
public sealed class PaymentCallbackEndpointTests
{
    private const string Path = "/api/payments/callbacks/Simulated";

    private static HttpRequestMessage Send(ProviderCallbackEnvelope callback, string path = Path, string? peer = null)
    {
        var request = PaymentEndpointHost.Request(HttpMethod.Post, path, peer: peer);
        foreach (var (name, value) in callback.Headers)
        {
            request.Headers.Add(name, value);
        }

        request.Content = new StringContent(callback.Body, Encoding.UTF8, "application/json");
        return request;
    }

    private static async Task<(Fx Fx, DepositAttemptView View, ProviderCallbackEnvelope Callback)> PaidAsync()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        return (fx, view, await fx.PayAsync(view));
    }

    [Fact]
    public async Task A_valid_callback_is_verified_with_the_provider_then_applied_once_and_replays_are_ignored()
    {
        var (fx, view, callback) = await PaidAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();

        var first = await client.SendAsync(Send(callback));
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Contains("no-store", first.Headers.CacheControl?.ToString());
        Assert.Equal(1, fx.Provider.StatusChecks);
        Assert.Equal(("Succeeded", "Booked"), ((await fx.PaymentAsync(view.PaymentId)).Status, await fx.AppointmentStatusAsync()));

        var replay = await client.SendAsync(Send(callback));
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.Equal(1, fx.Provider.StatusChecks);
        await using var db = fx.Context();
        Assert.Equal("Applied", (await db.PaymentCallbackEvents.SingleAsync()).Outcome);
        Assert.Single(await fx.PaymentsAsync());
    }

    [Fact]
    public async Task A_forged_or_stale_callback_is_rejected_before_anything_is_recorded()
    {
        var (fx, view, callback) = await PaidAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();

        var forgedHeaders = callback.Headers.ToDictionary(pair => pair.Key, pair => pair.Value);
        forgedHeaders[SimulatedPaymentProvider.SignatureHeader] = "v1=" + new string('0', 64);
        var forged = await client.SendAsync(Send(callback with { Headers = forgedHeaders }));
        var tampered = await client.SendAsync(Send(callback with { Body = callback.Body.Replace("Paid", "Paid ", StringComparison.Ordinal) }));
        var unsigned = await client.SendAsync(Send(new ProviderCallbackEnvelope(new Dictionary<string, string>(), callback.Body)));
        fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(6));
        var stale = await client.SendAsync(Send(callback));

        Assert.All(new[] { forged, tampered, unsigned, stale }, response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        Assert.Equal(0, fx.Provider.StatusChecks);
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
        await using var db = fx.Context();
        Assert.Empty(await db.PaymentCallbackEvents.ToListAsync());
    }

    [Fact]
    public async Task An_unknown_or_disabled_provider_is_not_found()
    {
        var (fx, _, callback) = await PaidAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        Assert.Equal(HttpStatusCode.NotFound, (await host.GetTestClient().SendAsync(Send(callback, "/api/payments/callbacks/Stripe"))).StatusCode);

        var off = await Fx.CreateAsync(methods: ("Disabled", "Disabled", "Disabled"));
        using var offHost = await PaymentEndpointHost.StartAsync(off);
        Assert.Equal(HttpStatusCode.NotFound, (await offHost.GetTestClient().SendAsync(Send(callback))).StatusCode);
        Assert.Equal("Pending", (await fx.PaymentAsync((await fx.PaymentsAsync()).Single().PaymentID)).Status);
    }

    [Fact]
    public async Task A_provider_outage_answers_503_with_retry_after_and_the_same_event_is_accepted_later()
    {
        var (fx, view, callback) = await PaidAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();
        fx.Provider.StatusUnavailable = true;

        var outage = await client.SendAsync(Send(callback));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, outage.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(PaymentCallbacksController.RetryAfterSeconds), outage.Headers.RetryAfter?.Delta);
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
        await using (var db = fx.Context())
        {
            Assert.Empty(await db.PaymentCallbackEvents.ToListAsync());
        }

        fx.Provider.StatusUnavailable = false;
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(Send(callback))).StatusCode);
        Assert.Equal("Succeeded", (await fx.PaymentAsync(view.PaymentId)).Status);

        fx.TrustedConfigured = false;
        var noDatabase = await client.SendAsync(Send(callback));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, noDatabase.StatusCode);
    }

    [Fact]
    public async Task A_claim_the_provider_does_not_confirm_gets_the_same_empty_answer_and_changes_nothing()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var reference = (await fx.PaymentAsync(view.PaymentId)).ProviderReference!;

        // A callback the provider reads as valid and claiming "Paid", while its own status is still Pending.
        fx.Provider.CallbackOverride = new ProviderCallbackReadResult(
            ProviderCallbackReadStatus.Valid,
            new ProviderCallbackHint("evt-claim", reference, "Paid", DepositPaymentServiceTests.Start));
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var response = await host.GetTestClient().SendAsync(Send(new ProviderCallbackEnvelope(new Dictionary<string, string>(), "{}")));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(("Pending", "PendingDeposit"), ((await fx.PaymentAsync(view.PaymentId)).Status, await fx.AppointmentStatusAsync()));
        await using var db = fx.Context();
        Assert.Equal("Unverified", (await db.PaymentCallbackEvents.SingleAsync()).Outcome);
    }

    [Fact]
    public async Task Bodies_over_four_kilobytes_are_refused_with_or_without_a_content_length()
    {
        var (fx, view, callback) = await PaidAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();
        var large = new string('a', PaymentCallbacksController.MaxBodyBytes + 1);

        var declared = await client.SendAsync(Send(callback with { Body = large }));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, declared.StatusCode);

        var chunked = Send(callback);
        chunked.Content = new StreamContent(new UnseekableStream(Encoding.UTF8.GetBytes(large)));
        Assert.Null(chunked.Content.Headers.ContentLength);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.SendAsync(chunked)).StatusCode);

        Assert.Equal(0, fx.Provider.StatusChecks);
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
    }

    [Fact]
    public async Task Each_peer_address_gets_sixty_callbacks_a_minute()
    {
        var (fx, _, callback) = await PaidAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();

        for (var i = 0; i < PaymentRateLimits.CallbackPermitsPerMinute; i++)
        {
            var request = Send(callback, peer: "192.0.2.20");
            request.Headers.Add("X-Forwarded-For", $"198.51.100.{i + 1}");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.SendAsync(request)).StatusCode);
        }

        var limited = await client.SendAsync(Send(callback, peer: "192.0.2.20"));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.SendAsync(Send(callback, peer: "192.0.2.21"))).StatusCode);
    }

    /// <summary>A body without a length, as a chunked upload would arrive.</summary>
    private sealed class UnseekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }
}
