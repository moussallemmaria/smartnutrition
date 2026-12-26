using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using SmartNutrition.Dietitians;
using SmartNutrition.Models.Dietitians;
using SmartNutrition.Planning;
using SmartNutrition.Professional;

namespace SmartNutrition.Data;

/// <summary>
/// NFR-002: does the slow first-time work (sign-in keys, database connections, query preparation) when the API starts,
/// so that the first visitor does not wait for it. Reads only, as a user id that does not exist, through the normal
/// services and row-level security. Requests are served meanwhile, and a failure is only logged.
/// </summary>
public sealed class StartupWarmUp(
    IServiceScopeFactory scopes,
    IUserDatabase database,
    IOptionsMonitor<JwtBearerOptions> signIn,
    ILogger<StartupWarmUp> logger) : BackgroundService
{
    /// <summary>Connections opened together: a screen sends a few requests at once.</summary>
    public const int Connections = 4;

    private static readonly Guid Nobody = Guid.Empty;
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the server start listening first.
        await Task.Yield();
        await RunOnceAsync(stoppingToken);
    }

    /// <summary>Runs every step once. Returns the number of steps that failed.</summary>
    public async Task<int> RunOnceAsync(CancellationToken stoppingToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        limit.CancelAfter(Limit);
        var token = limit.Token;
        var failed = 0;
        var keys = StepAsync("sign-in keys", () => Task.Run(
            () => signIn.Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters
                .IssuerSigningKeyResolver?.Invoke(string.Empty, null, null, null),
            token));
        if (database.IsConfigured)
        {
            await StepAsync("database connections", () => Task.WhenAll(
                Enumerable.Range(0, Connections).Select(_ => database.ReadAccountStatusAsync(Nobody, token))));
            await Task.WhenAll(
                ServiceAsync<DietitianDirectoryService>(service => service.SearchAsync(Nobody, new DietitianSearchRequest(), token)),
                ServiceAsync<DietitianBrowseService>(service => service.ListAsync(Nobody, null, token)),
                ServiceAsync<ProgressAnalyticsService>(service => service.GetAnalyticsAsync(Nobody, null, token)));
        }

        await keys;
        logger.LogInformation("Start-up warm-up finished; {Failed} step(s) failed.", failed);
        return failed;

        Task ServiceAsync<T>(Func<T, Task> call)
            where T : notnull =>
            StepAsync(typeof(T).Name, async () =>
            {
                await using var scope = scopes.CreateAsyncScope();
                await call(scope.ServiceProvider.GetRequiredService<T>());
            });

        async Task StepAsync(string name, Func<Task> step)
        {
            try
            {
                await step();
            }
            catch (Exception exception)
            {
                Interlocked.Increment(ref failed);
                // The type only: a message could hold connection details.
                logger.LogWarning("Start-up warm-up step {Step} failed ({Error}).", name, exception.GetType().Name);
            }
        }
    }
}
