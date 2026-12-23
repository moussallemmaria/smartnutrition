using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Controllers;
using SmartNutrition.Payments;
using Xunit;
using Fx = SmartNutrition.Tests.DepositPaymentServiceTests.Fx;

namespace SmartNutrition.Tests;

/// <summary>FR-069 Phase 4: the signed-in user's payment attempt endpoints over HTTP.</summary>
public sealed class PaymentEndpointsTests
{
    private static readonly HttpMethod Get = HttpMethod.Get;
    private static readonly HttpMethod Post = HttpMethod.Post;

    private static string Attempts(Fx fx) => $"/api/account/appointments/{fx.AppointmentId}/payment-attempts";

    [Fact]
    public async Task Every_account_payment_endpoint_requires_sign_in_and_records_nothing()
    {
        var fx = await Fx.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();
        var paymentId = Guid.NewGuid();

        foreach (var (method, path, json) in new (HttpMethod, string, string?)[]
        {
            (Get, "/api/account/payments/methods", null),
            (Post, Attempts(fx), """{"method":"Card"}"""),
            (Get, Attempts(fx) + "/current", null),
            (Post, $"{Attempts(fx)}/{paymentId}/verify", null),
            (Post, $"{Attempts(fx)}/{paymentId}/cancel", null),
        })
        {
            var response = await client.SendAsync(PaymentEndpointHost.Request(method, path, json: json));
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        Assert.Empty(await fx.PaymentsAsync());
        Assert.Equal(0, fx.Provider.CheckoutsCreated);
    }

    [Fact]
    public async Task Methods_lists_only_enabled_methods_and_says_when_online_payment_is_unavailable()
    {
        var fx = await Fx.CreateAsync(methods: ("Simulated", "Disabled", "Simulated"));
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var body = await Json(await host.GetTestClient().SendAsync(PaymentEndpointHost.Request(Get, "/api/account/payments/methods", fx.UserId)));
        Assert.True(body.GetProperty("available").GetBoolean());
        Assert.Equal(["Card", "OMT"], body.GetProperty("methods").EnumerateArray().Select(item => item.GetProperty("method").GetString()));
        Assert.All(body.GetProperty("methods").EnumerateArray(), item => Assert.True(item.GetProperty("isTest").GetBoolean()));

        var off = await Fx.CreateAsync(methods: ("Disabled", "Disabled", "Disabled"));
        using var offHost = await PaymentEndpointHost.StartAsync(off);
        var none = await Json(await offHost.GetTestClient().SendAsync(PaymentEndpointHost.Request(Get, "/api/account/payments/methods", off.UserId)));
        Assert.False(none.GetProperty("available").GetBoolean());
        Assert.Equal(DepositPaymentMessages.PaymentsUnavailable, none.GetProperty("message").GetString());
        Assert.Empty(none.GetProperty("methods").EnumerateArray());
    }

    [Fact]
    public async Task Start_charges_the_frozen_deposit_and_returns_a_fragment_link_without_provider_internals()
    {
        var fx = await Fx.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var response = await host.GetTestClient().SendAsync(PaymentEndpointHost.Request(Post, Attempts(fx), fx.UserId, """{"method":"Whish"}"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        var text = await response.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(text).RootElement;

        Assert.Equal((27.50m, "USD", "Whish", "Pending"), (
            body.GetProperty("amount").GetDecimal(),
            body.GetProperty("currency").GetString(),
            body.GetProperty("method").GetString(),
            body.GetProperty("status").GetString()));
        var checkoutPath = body.GetProperty("checkoutPath").GetString()!;
        var row = (await fx.PaymentsAsync()).Single();
        Assert.Equal($"/api/payments/simulated/checkout/{row.ProviderReference}#token={Fx.Token(checkoutPath)}", checkoutPath);
        Assert.DoesNotContain("?token=", text, StringComparison.Ordinal);

        // The reference appears only inside the checkout link; no provider field is exposed separately.
        Assert.Equal(1, CountOf(text, row.ProviderReference!));
        Assert.False(body.TryGetProperty("providerReference", out _));
        Assert.False(body.TryGetProperty("provider", out _));
        Assert.Equal(row.PaymentID, body.GetProperty("paymentId").GetGuid());
    }

    [Theory]
    [InlineData("""{"method":"Card","amount":1}""")]
    [InlineData("""{"method":"Card","currency":"LBP"}""")]
    [InlineData("""{"method":"Card","userId":"00000000-0000-0000-0000-000000000001"}""")]
    [InlineData("""{"method":"Card","cardNumber":"4111111111111111","cvv":"123"}""")]
    [InlineData("""{"method":"Whish","walletPin":"0000"}""")]
    public async Task Start_rejects_any_extra_field_including_amounts_and_credentials(string json)
    {
        var fx = await Fx.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var response = await host.GetTestClient().SendAsync(PaymentEndpointHost.Request(Post, Attempts(fx), fx.UserId, json));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("4111", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(await fx.PaymentsAsync());
        Assert.Equal(0, fx.Provider.CheckoutsCreated);
    }

    [Fact]
    public async Task Start_refuses_an_oversized_body_and_an_unknown_method()
    {
        var fx = await Fx.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();
        var large = await client.SendAsync(PaymentEndpointHost.Request(Post, Attempts(fx), fx.UserId, $$"""{"method":"{{new string('C', 1100)}}"}"""));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);
        var unknown = await client.SendAsync(PaymentEndpointHost.Request(Post, Attempts(fx), fx.UserId, """{"method":"Bitcoin"}"""));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Empty(await fx.PaymentsAsync());
    }

    [Fact]
    public async Task Another_users_appointment_is_not_found_and_a_dietitian_is_forbidden()
    {
        var fx = await Fx.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();

        var other = await client.SendAsync(PaymentEndpointHost.Request(Post, Attempts(fx), fx.OtherUserId, """{"method":"Card"}"""));
        var missing = await client.SendAsync(PaymentEndpointHost.Request(
            Post, $"/api/account/appointments/{Guid.NewGuid()}/payment-attempts", fx.UserId, """{"method":"Card"}"""));
        var dietitian = await client.SendAsync(PaymentEndpointHost.Request(Post, Attempts(fx), fx.DietitianId, """{"method":"Card"}"""));
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.Forbidden), (other.StatusCode, missing.StatusCode, dietitian.StatusCode));
        Assert.Equal(await Title(other), await Title(missing));

        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        foreach (var path in new[] { $"{Attempts(fx)}/{view.PaymentId}/verify", $"{Attempts(fx)}/{view.PaymentId}/cancel" })
        {
            var response = await client.SendAsync(PaymentEndpointHost.Request(Post, path, fx.OtherUserId));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        var current = await client.SendAsync(PaymentEndpointHost.Request(Get, Attempts(fx) + "/current", fx.OtherUserId));
        Assert.Equal(HttpStatusCode.NotFound, current.StatusCode);
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);
    }

    [Fact]
    public async Task Current_reads_without_contacting_the_provider_and_never_returns_the_checkout_link()
    {
        var fx = await Fx.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();
        var none = await client.SendAsync(PaymentEndpointHost.Request(Get, Attempts(fx) + "/current", fx.UserId));
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);

        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var checks = fx.Provider.StatusChecks;
        var response = await client.SendAsync(PaymentEndpointHost.Request(Get, Attempts(fx) + "/current", fx.UserId));
        var body = await Json(response);
        Assert.Equal((view.PaymentId, "Pending"), (body.GetProperty("paymentId").GetGuid(), body.GetProperty("status").GetString()));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("checkoutPath").ValueKind);
        Assert.Equal(checks, fx.Provider.StatusChecks);
    }

    [Fact]
    public async Task Verify_confirms_only_after_the_provider_says_paid()
    {
        var fx = await Fx.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var verify = $"{Attempts(fx)}/{view.PaymentId}/verify";

        var unpaid = await Json(await client.SendAsync(PaymentEndpointHost.Request(Post, verify, fx.UserId)));
        Assert.Equal(("Pending", "PendingDeposit"), (unpaid.GetProperty("status").GetString(), unpaid.GetProperty("appointmentStatus").GetString()));

        await fx.PayAsync(view);
        var paid = await Json(await client.SendAsync(PaymentEndpointHost.Request(Post, verify, fx.UserId)));
        Assert.Equal(("Succeeded", "Booked"), (paid.GetProperty("status").GetString(), paid.GetProperty("appointmentStatus").GetString()));
        Assert.Equal(JsonValueKind.Null, paid.GetProperty("checkoutPath").ValueKind);
        Assert.Equal("Booked", await fx.AppointmentStatusAsync());
    }

    [Fact]
    public async Task Cancel_abandons_the_open_attempt()
    {
        var fx = await Fx.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var body = await Json(await host.GetTestClient().SendAsync(
            PaymentEndpointHost.Request(Post, $"{Attempts(fx)}/{view.PaymentId}/cancel", fx.UserId)));
        Assert.Equal(("Failed", "Abandoned"), (body.GetProperty("status").GetString(), body.GetProperty("statusReason").GetString()));
        Assert.Equal("PendingDeposit", await fx.AppointmentStatusAsync());
    }

    [Fact]
    public async Task A_closed_hold_is_a_conflict_and_an_unreachable_backend_is_503_with_retry_after()
    {
        var fx = await Fx.CreateAsync(status: "Cancelled");
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();
        var conflict = await client.SendAsync(PaymentEndpointHost.Request(Post, Attempts(fx), fx.UserId, """{"method":"Card"}"""));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(DepositPaymentMessages.NotAwaitingDeposit, await Title(conflict));

        fx.TrustedConfigured = false;
        var unavailable = await client.SendAsync(PaymentEndpointHost.Request(Post, Attempts(fx), fx.UserId, """{"method":"Card"}"""));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(PaymentAttemptsController.RetryAfterSeconds), unavailable.Headers.RetryAfter?.Delta);
        Assert.Empty(await fx.PaymentsAsync());
    }

    [Fact]
    public async Task Each_user_gets_twenty_payment_actions_a_minute_then_429_with_retry_after()
    {
        var fx = await Fx.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(fx);
        var client = host.GetTestClient();
        var verify = $"{Attempts(fx)}/{Guid.NewGuid()}/verify";

        for (var i = 0; i < PaymentRateLimits.UserPermitsPerMinute; i++)
        {
            // Spoofed forwarding headers and changing peers do not move a signed-in user to another bucket.
            var request = PaymentEndpointHost.Request(Post, verify, fx.UserId, peer: $"10.0.0.{i + 1}");
            request.Headers.Add("X-Forwarded-For", $"203.0.113.{i + 1}");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.SendAsync(request)).StatusCode);
        }

        var limited = await client.SendAsync(PaymentEndpointHost.Request(Post, verify, fx.UserId, peer: "10.0.1.1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);

        // Another user is unaffected, and reads (methods, current) are not counted against the limit.
        var other = await client.SendAsync(PaymentEndpointHost.Request(Post, verify, fx.OtherUserId));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, other.StatusCode);
        var methods = await client.SendAsync(PaymentEndpointHost.Request(Get, "/api/account/payments/methods", fx.UserId));
        Assert.Equal(HttpStatusCode.OK, methods.StatusCode);
    }

    [Fact]
    public void Program_applies_the_rate_limiter_after_authentication_and_trusts_no_forwarded_headers()
    {
        var program = File.ReadAllText(Path.Combine(RepoRoot(), "Program.cs"));
        var authentication = program.IndexOf("app.UseAuthentication();", StringComparison.Ordinal);
        var limiter = program.IndexOf("app.UseRateLimiter();", StringComparison.Ordinal);
        var authorization = program.IndexOf("app.UseAuthorization();", StringComparison.Ordinal);
        Assert.True(authentication > 0 && authentication < limiter && limiter < authorization, "Expected UseAuthentication, UseRateLimiter, UseAuthorization in that order.");
        Assert.Equal(1, CountOf(program, "app.UseRateLimiter();"));
        Assert.Contains("PaymentRateLimits.AddPaymentRateLimits(builder.Services);", program, StringComparison.Ordinal);
        Assert.DoesNotContain("UseForwardedHeaders", program, StringComparison.Ordinal);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    private static async Task<string?> Title(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("title").GetString();

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SmartNutrition.csproj")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Could not locate SmartNutrition.csproj from test output.");
    }
}
