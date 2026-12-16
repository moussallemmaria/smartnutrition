using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Payments;

namespace SmartNutrition.Tests;

/// <summary>
/// Hosts the real FR-069 controllers, filters and rate limits on the in-memory payment fixture, in the same
/// middleware order as Program.cs (authentication, then the rate limiter, then authorization). The simulator
/// settings are in-memory test values: no appsettings file is read and nothing external is contacted.
/// </summary>
internal static class PaymentEndpointHost
{
    /// <summary>Test-only stand-in for a validated access token: the user ID it would carry.</summary>
    public const string UserHeader = "Test-User";

    /// <summary>Test-only: sets the connection's peer address (TestServer has none).</summary>
    public const string PeerHeader = "Test-Peer";

    public static async Task<IHost> StartAsync(DepositPaymentServiceTests.Fx fx)
    {
        var catalog = fx.Catalog();
        return await new HostBuilder()
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.ConfigureServices(services =>
                {
                    services.AddLogging();
                    services.AddSingleton(catalog);
                    services.AddScoped(_ => new DepositPaymentService(fx, fx, catalog, fx.Clock));
                    services.AddScoped(_ => new PaymentHistoryService(fx));
                    services.AddScoped(_ => new SmartNutrition.Clinics.ClinicManagementService(fx, fx.Clock));
                    services.AddScoped(_ => new SmartNutrition.Clinics.ClinicDietitianService(fx, fx.Clock));
                    services.AddScoped(_ => new SmartNutrition.Clinics.ClinicAppointmentService(fx, fx.Clock));
                    services.AddScoped(_ => new SmartNutrition.Clinics.ClinicAvailabilityService(fx, fx.Clock));
                    services.AddScoped(_ => new SmartNutrition.Clinics.ClinicStatisticsService(fx, fx.Clock));
                    services.AddScoped(_ => new SmartNutrition.PlatformFees.PlatformFeeService(fx, fx.Clock));
                    services.AddScoped(_ => new SmartNutrition.PlatformFees.ClinicFeePaymentService(fx, catalog, fx.Clock));
                    services.AddControllersWithViews().AddApplicationPart(typeof(PaymentAttemptsController).Assembly);
                    services.AddAuthentication(TestAuthHandler.Name)
                        .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.Name, null);
                    services.AddAuthorization();
                    services.AddPaymentRateLimits();
                });
                web.Configure(app =>
                {
                    app.Use((context, next) =>
                    {
                        if (context.Request.Headers.TryGetValue(PeerHeader, out var peer))
                        {
                            context.Connection.RemoteIpAddress = IPAddress.Parse(peer.ToString());
                        }

                        return next(context);
                    });
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseRateLimiter();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapControllers());
                });
            })
            .StartAsync();
    }

    public static HttpRequestMessage Request(HttpMethod method, string path, Guid? user = null, string? json = null, string? peer = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (user is Guid id)
        {
            request.Headers.Add(UserHeader, id.ToString());
        }

        if (peer is not null)
        {
            request.Headers.Add(PeerHeader, peer);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return request;
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Name = "Test";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserHeader, out var user))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            // Same identity shape the Supabase validator produces, so the controllers' user lookup is unchanged.
            var identity = new ClaimsIdentity(
                [new Claim("sub", user.ToString())],
                SupabaseAccessTokenValidator.AuthenticationType);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Name)));
        }
    }
}
