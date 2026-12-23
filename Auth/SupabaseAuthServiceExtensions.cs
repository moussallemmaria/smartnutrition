using System.Threading.RateLimiting;

namespace SmartNutrition.Auth;

public static class SupabaseAuthServiceExtensions
{
    public const string RateLimitPolicy = "auth";

    public static void AddSupabaseAuthClient(this WebApplicationBuilder builder)
    {
        // Settings are registered only when present. Without them the auth
        // endpoints return 503 and the rest of the site still starts.
        var settings = SupabaseAuthSettings.FromConfiguration(builder.Configuration);
        if (settings is not null)
        {
            builder.Services.AddSingleton(settings);
        }

        builder.Services.AddSingleton<SupabaseProviderStatusCache>();

        // Shared Supabase can cold-start near 15s; keep headroom so sign-in does not
        // surface a false "could not reach Supabase Auth" when Auth is only slow.
        builder.Services.AddHttpClient<ISupabaseAuthService, SupabaseAuthService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        // Supabase also rate-limits by IP, but it sees this server's address for every user.
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(RateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
        });
    }
}
