using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Controllers;
using SmartNutrition.Payments;
using Xunit;
using Fx = SmartNutrition.Tests.DepositPaymentServiceTests.Fx;

namespace SmartNutrition.Tests;

/// <summary>FR-069 Phase 4: the simulated checkout page and its describe/submit calls over HTTP.</summary>
public sealed class SimulatedCheckoutEndpointTests
{
    private static readonly HttpMethod Get = HttpMethod.Get;
    private static readonly HttpMethod Post = HttpMethod.Post;

    private sealed record Checkout(string Reference, string Token, Guid PaymentId)
    {
        public string Path => $"/api/payments/simulated/checkout/{Reference}";
    }

    private static async Task<Checkout> StartAsync(Fx fx)
    {
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        return new Checkout((await fx.PaymentAsync(view.PaymentId)).ProviderReference!, Fx.Token(view.CheckoutPath!), view.PaymentId);
    }

    [Fact]
    public async Task The_page_is_the_same_static_document_for_every_reference_with_strict_headers()
    {
        var fx = await Fx.CreateAsync();
        var checkout = await StartAsync(fx);
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();

        var real = await client.SendAsync(PaymentEndpointHost.Request(Get, checkout.Path));
        var unknown = await client.SendAsync(PaymentEndpointHost.Request(Get, "/api/payments/simulated/checkout/sim-does-not-exist"));
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (real.StatusCode, unknown.StatusCode));
        var html = await real.Content.ReadAsStringAsync();
        Assert.Equal(html, await unknown.Content.ReadAsStringAsync());
        Assert.StartsWith("text/html", real.Content.Headers.ContentType?.ToString());
        Assert.DoesNotContain(checkout.Reference, html, StringComparison.Ordinal);
        Assert.DoesNotContain(checkout.Token, html, StringComparison.Ordinal);
        Assert.DoesNotContain("27.50", html, StringComparison.Ordinal);
        Assert.Contains("/js/simulated-checkout.js", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.Contains("no money moved", html, StringComparison.OrdinalIgnoreCase);
        AssertSecurityHeaders(real);

        // Serving the page reads nothing and changes nothing.
        Assert.Equal("Pending", (await fx.PaymentAsync(checkout.PaymentId)).Status);
        Assert.Equal(0, fx.Provider.StatusChecks);
    }

    [Fact]
    public async Task With_the_simulator_disabled_every_checkout_route_is_not_found()
    {
        var fx = await Fx.CreateAsync(methods: ("Disabled", "Disabled", "Disabled"));
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();
        const string path = "/api/payments/simulated/checkout/sim-anything";
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(PaymentEndpointHost.Request(Get, path))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(PaymentEndpointHost.Request(Post, path + "/describe", json: """{"token":"abc"}"""))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(PaymentEndpointHost.Request(Post, path + "/submit", json: """{"token":"abc","action":"Pay"}"""))).StatusCode);
    }

    [Fact]
    public async Task Describe_shows_the_server_amount_only_with_the_right_token()
    {
        var fx = await Fx.CreateAsync();
        var checkout = await StartAsync(fx);
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();

        var ok = await client.SendAsync(PaymentEndpointHost.Request(Post, checkout.Path + "/describe", json: $$"""{"token":"{{checkout.Token}}"}"""));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        AssertSecurityHeaders(ok);
        var text = await ok.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(text).RootElement;
        Assert.Equal((27.50m, "USD", "Card", true), (
            body.GetProperty("amount").GetDecimal(),
            body.GetProperty("currency").GetString(),
            body.GetProperty("method").GetString(),
            body.GetProperty("acceptsPayment").GetBoolean()));
        Assert.Contains("no money moved", body.GetProperty("label").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(checkout.Token, text, StringComparison.Ordinal);
        Assert.DoesNotContain(checkout.Reference, text, StringComparison.Ordinal);

        var wrong = await client.SendAsync(PaymentEndpointHost.Request(Post, checkout.Path + "/describe", json: """{"token":"wrong-token"}"""));
        var unknown = await client.SendAsync(PaymentEndpointHost.Request(
            Post, "/api/payments/simulated/checkout/sim-unknown/describe", json: $$"""{"token":"{{checkout.Token}}"}"""));
        var missing = await client.SendAsync(PaymentEndpointHost.Request(Post, checkout.Path + "/describe", json: "{}"));
        var tooLong = await client.SendAsync(PaymentEndpointHost.Request(
            Post, checkout.Path + "/describe", json: $$"""{"token":"{{new string('a', SimulatedCheckoutController.MaxTokenLength + 1)}}"}"""));
        await AssertSameNotFound(wrong, unknown, missing, tooLong);

        var extra = await client.SendAsync(PaymentEndpointHost.Request(
            Post, checkout.Path + "/describe", json: $$"""{"token":"{{checkout.Token}}","amount":1}"""));
        Assert.Equal(HttpStatusCode.BadRequest, extra.StatusCode);
    }

    [Fact]
    public async Task Paying_on_the_page_is_confirmed_only_by_backend_verification_and_the_page_never_claims_success()
    {
        var fx = await Fx.CreateAsync();
        var checkout = await StartAsync(fx);
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();

        var response = await client.SendAsync(PaymentEndpointHost.Request(
            Post, checkout.Path + "/submit", json: $$"""{"token":"{{checkout.Token}}","action":"Pay"}"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertSecurityHeaders(response);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Equal(DepositPaymentMessages.CheckoutSubmitted, JsonDocument.Parse(text).RootElement.GetProperty("message").GetString());
        Assert.DoesNotContain("succeeded", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("successful", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Booked", text, StringComparison.Ordinal);

        Assert.Equal(1, fx.Provider.StatusChecks);
        Assert.Equal(("Succeeded", "Booked"), ((await fx.PaymentAsync(checkout.PaymentId)).Status, await fx.AppointmentStatusAsync()));
        await using (var db = fx.Context())
        {
            Assert.Equal("Applied", (await db.PaymentCallbackEvents.SingleAsync()).Outcome);
        }

        var again = await client.SendAsync(PaymentEndpointHost.Request(
            Post, checkout.Path + "/submit", json: $$"""{"token":"{{checkout.Token}}","action":"Pay"}"""));
        Assert.Equal(DepositPaymentMessages.CheckoutClosed, JsonDocument.Parse(await again.Content.ReadAsStringAsync()).RootElement.GetProperty("message").GetString());
        Assert.Single(await fx.PaymentsAsync());
    }

    [Theory]
    [InlineData("Decline", "Declined")]
    [InlineData("Cancel", "Abandoned")]
    public async Task Declining_or_cancelling_on_the_page_fails_the_attempt(string action, string reason)
    {
        var fx = await Fx.CreateAsync();
        var checkout = await StartAsync(fx);
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var response = await host.GetTestClient().SendAsync(PaymentEndpointHost.Request(
            Post, checkout.Path + "/submit", json: $$"""{"token":"{{checkout.Token}}","action":"{{action}}"}"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var row = await fx.PaymentAsync(checkout.PaymentId);
        Assert.Equal(("Failed", reason, "PendingDeposit"), (row.Status, row.StatusReason, await fx.AppointmentStatusAsync()));
    }

    [Theory]
    [InlineData("cardNumber", "\"4242424242424242\"")]
    [InlineData("cvv", "\"123\"")]
    [InlineData("expiry", "\"12/30\"")]
    [InlineData("cardholderName", "\"Test User\"")]
    [InlineData("walletPin", "\"1234\"")]
    public async Task A_submit_carrying_any_card_or_wallet_field_is_refused_and_changes_nothing(string field, string value)
    {
        // BR-061: even test card values never reach the backend. A body with any extra field is rejected.
        var fx = await Fx.CreateAsync();
        var checkout = await StartAsync(fx);
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var response = await host.GetTestClient().SendAsync(PaymentEndpointHost.Request(
            Post, checkout.Path + "/submit", json: $$"""{"token":"{{checkout.Token}}","action":"Pay","{{field}}":{{value}}}"""));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Pending", (await fx.PaymentAsync(checkout.PaymentId)).Status);
        Assert.Equal(ProviderPaymentState.Pending, (await fx.Simulator.GetStatusAsync(checkout.Reference, default)).State);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("pay")]
    [InlineData("Refund")]
    [InlineData("")]
    public async Task Only_the_exact_action_names_are_accepted(string action)
    {
        var fx = await Fx.CreateAsync();
        var checkout = await StartAsync(fx);
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var response = await host.GetTestClient().SendAsync(PaymentEndpointHost.Request(
            Post, checkout.Path + "/submit", json: $$"""{"token":"{{checkout.Token}}","action":"{{action}}"}"""));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Pending", (await fx.PaymentAsync(checkout.PaymentId)).Status);
        Assert.Equal(ProviderPaymentState.Pending, (await fx.Simulator.GetStatusAsync(checkout.Reference, default)).State);
    }

    [Fact]
    public async Task Wrong_tokens_and_unknown_references_get_the_same_not_found_and_change_nothing()
    {
        var fx = await Fx.CreateAsync();
        var checkout = await StartAsync(fx);
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();

        var wrong = await client.SendAsync(PaymentEndpointHost.Request(Post, checkout.Path + "/submit", json: """{"token":"wrong","action":"Pay"}"""));
        var unknown = await client.SendAsync(PaymentEndpointHost.Request(
            Post, "/api/payments/simulated/checkout/sim-unknown/submit", json: $$"""{"token":"{{checkout.Token}}","action":"Pay"}"""));
        var missing = await client.SendAsync(PaymentEndpointHost.Request(Post, checkout.Path + "/submit", json: """{"action":"Pay"}"""));
        await AssertSameNotFound(wrong, unknown, missing);

        var extra = await client.SendAsync(PaymentEndpointHost.Request(
            Post, checkout.Path + "/submit", json: $$"""{"token":"{{checkout.Token}}","action":"Pay","cardNumber":"4111111111111111"}"""));
        Assert.Equal(HttpStatusCode.BadRequest, extra.StatusCode);
        Assert.Equal("Pending", (await fx.PaymentAsync(checkout.PaymentId)).Status);
        Assert.Equal(ProviderPaymentState.Pending, (await fx.Simulator.GetStatusAsync(checkout.Reference, default)).State);
        await using var db = fx.Context();
        Assert.Empty(await db.PaymentCallbackEvents.ToListAsync());
    }

    [Fact]
    public async Task A_payment_during_a_verification_outage_is_left_pending_without_using_up_the_event()
    {
        var fx = await Fx.CreateAsync();
        var checkout = await StartAsync(fx);
        using var host = await PaymentEndpointHost.StartAsync(fx);
        fx.Provider.StatusUnavailable = true;

        var response = await host.GetTestClient().SendAsync(PaymentEndpointHost.Request(
            Post, checkout.Path + "/submit", json: $$"""{"token":"{{checkout.Token}}","action":"Pay"}"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Pending", (await fx.PaymentAsync(checkout.PaymentId)).Status);
        await using var db = fx.Context();
        Assert.Empty(await db.PaymentCallbackEvents.ToListAsync());
    }

    [Fact]
    public async Task An_oversized_body_is_refused()
    {
        var fx = await Fx.CreateAsync();
        var checkout = await StartAsync(fx);
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var response = await host.GetTestClient().SendAsync(PaymentEndpointHost.Request(
            Post, checkout.Path + "/submit", json: $$"""{"token":"{{new string('a', 1100)}}","action":"Pay"}"""));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("Pending", (await fx.PaymentAsync(checkout.PaymentId)).Status);
    }

    [Fact]
    public async Task Each_peer_address_gets_thirty_checkout_requests_a_minute_and_forwarded_headers_are_ignored()
    {
        var fx = await Fx.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();
        const string path = "/api/payments/simulated/checkout/sim-unknown";

        for (var i = 0; i < PaymentRateLimits.CheckoutPermitsPerMinute; i++)
        {
            var request = PaymentEndpointHost.Request(Get, path, peer: "192.0.2.10");
            request.Headers.Add("X-Forwarded-For", $"198.51.100.{i + 1}");
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
        }

        var spoofed = PaymentEndpointHost.Request(Post, path + "/describe", json: """{"token":"abc"}""", peer: "192.0.2.10");
        spoofed.Headers.Add("X-Forwarded-For", "198.51.100.250");
        var limited = await client.SendAsync(spoofed);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);

        var otherPeer = await client.SendAsync(PaymentEndpointHost.Request(Get, path, peer: "192.0.2.11"));
        Assert.Equal(HttpStatusCode.OK, otherPeer.StatusCode);
    }

    [Fact]
    public void The_page_script_reads_the_token_from_the_fragment_removes_it_and_returns_only_to_the_fixed_address()
    {
        var root = PaymentEndpointsTests.RepoRoot();
        var script = File.ReadAllText(Path.Combine(root, "wwwroot", "js", "simulated-checkout.js")).ReplaceLineEndings("\n");
        var page = File.ReadAllText(Path.Combine(root, "Views", "SimulatedCheckout", "Index.cshtml"));

        Assert.Contains("window.location.hash", script, StringComparison.Ordinal);
        Assert.Contains("history.replaceState(null, '', window.location.pathname)", script, StringComparison.Ordinal);
        Assert.Contains("var RETURN_URL = 'smartnutrition://payments/return';", script, StringComparison.Ordinal);
        Assert.Contains("credentials: 'omit'", script, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "location.search", "URLSearchParams", "localStorage", "sessionStorage", "document.cookie", "innerHTML", "eval(" })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.Ordinal);
        }

        // The return destination is never read from input: it is the only address the script navigates to.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(script, @"window\.location\.href\s*="));
        Assert.Contains("window.location.href = RETURN_URL;", script, StringComparison.Ordinal);

        Assert.Contains("Layout = null;", page, StringComparison.Ordinal);
        Assert.DoesNotContain("@Model", page, StringComparison.Ordinal);
        Assert.DoesNotContain("<form", page, StringComparison.OrdinalIgnoreCase);
        // The test card fields (BR-061 academic simulator clarification): no name (nothing is submitted by the
        // browser; the CSP also sets form-action 'none'), no autofill, and the CVV is masked.
        var inputs = System.Text.RegularExpressions.Regex.Matches(page, "<input[^>]*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Select(match => match.Value).ToList();
        Assert.Equal(4, inputs.Count);
        Assert.All(inputs, input =>
        {
            Assert.DoesNotContain(" name=", input, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("autocomplete=\"off\"", input, StringComparison.Ordinal);
        });
        Assert.Contains("id=\"card-cvv\" type=\"password\"", page, StringComparison.Ordinal);
        Assert.Contains("form-action 'none'", CheckoutSecurityHeadersAttribute.ContentSecurityPolicy, StringComparison.Ordinal);
        // The only request bodies are the describe and submit bodies: never a card field.
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(script, @"\bpost\(").Count);
        Assert.Contains("post('/describe', { token: token })", script, StringComparison.Ordinal);
        Assert.Contains("post('/submit', { token: token, action: action })", script, StringComparison.Ordinal);
        Assert.Contains("clearCardFields();\n    submit(checked.outcome);", script, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "console.", "XMLHttpRequest", "sendBeacon", ".name =" })
        {
            Assert.DoesNotContain(forbidden, script, StringComparison.Ordinal);
        }
        // What the user can see: the page markup and the script without its explanatory comments.
        var scriptCode = string.Join('\n', script.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        foreach (var claim in new[] { "successful", "succeeded", "payment complete", "booked" })
        {
            Assert.DoesNotContain(claim, page, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(claim, scriptCode, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(CheckoutSecurityHeadersAttribute.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
    }

    private static async Task AssertSameNotFound(params HttpResponseMessage[] responses)
    {
        var bodies = new List<string>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            AssertSecurityHeaders(response);
            bodies.Add(System.Text.RegularExpressions.Regex.Replace(await response.Content.ReadAsStringAsync(), "\"traceId\":\"[^\"]*\"", ""));
        }

        Assert.Single(bodies.Distinct());
        Assert.Contains(SimulatedCheckoutController.NotFoundTitle, bodies[0], StringComparison.Ordinal);
    }
}
