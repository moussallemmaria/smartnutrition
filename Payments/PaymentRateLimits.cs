using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using SmartNutrition.Auth;

namespace SmartNutrition.Payments;

/// <summary>
/// FR-069 decision 6. Fixed one-minute windows, no queue; a rejection is 429 with Retry-After.
/// User limits use the user ID from the validated access token. IP limits use the connection's peer address
/// only: no forwarded-for header is trusted (no forwarded-headers middleware is configured).
/// Needs UseRateLimiter after UseAuthentication, so the user is known when the limit is applied.
/// </summary>
public static class PaymentRateLimits
{
    public const string User = "payments-user";
    public const string Checkout = "payments-checkout";
    public const string Callback = "payments-callback";

    public const int UserPermitsPerMinute = 20;
    public const int CheckoutPermitsPerMinute = 30;
    public const int CallbackPermitsPerMinute = 60;

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static IServiceCollection AddPaymentRateLimits(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(User, context => Fixed(
                ApplicationRoleResolver.TryGetUserId(context.User, out var userId)
                    ? "user:" + userId.ToString("N")
                    : "anonymous:" + PeerAddress(context),
                UserPermitsPerMinute));
            options.AddPolicy(Checkout, context => Fixed("ip:" + PeerAddress(context), CheckoutPermitsPerMinute));
            options.AddPolicy(Callback, context => Fixed("ip:" + PeerAddress(context), CallbackPermitsPerMinute));

            var earlier = options.OnRejected;
            options.OnRejected = async (rejected, cancellationToken) =>
            {
                var policy = rejected.HttpContext.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
                if (policy is User or Checkout or Callback)
                {
                    var seconds = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                        ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                        : (int)Window.TotalSeconds;
                    rejected.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                }

                if (earlier is not null)
                {
                    await earlier(rejected, cancellationToken);
                }
            };
        });
        return services;
    }

    private static RateLimitPartition<string> Fixed(string key, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = Window,
            QueueLimit = 0,
        });

    private static string PeerAddress(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
