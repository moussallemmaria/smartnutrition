namespace SmartNutrition.Billing;

/// <summary>
/// FR-083 (proposed): once a minute, checks subscription checkouts that are past their 15 minutes with their
/// provider and closes the unpaid ones (a payment the provider reports as Paid is still activated). Uses the
/// trusted connection through <see cref="SubscriptionOperations"/>; does nothing without it.
/// </summary>
public sealed class SubscriptionCheckoutSweeper : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _clock;
    private readonly ILogger<SubscriptionCheckoutSweeper> _logger;

    public SubscriptionCheckoutSweeper(
        IServiceScopeFactory scopes,
        TimeProvider clock,
        ILogger<SubscriptionCheckoutSweeper> logger)
    {
        _scopes = scopes;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>One sweep. Returns how many checkouts were checked, or null when the sweep failed.</summary>
    public static async Task<int?> RunOnceAsync(
        IServiceScopeFactory scopes, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var operations = scope.ServiceProvider.GetRequiredService<SubscriptionOperations>();
            return await operations.ExpireStaleCheckoutsAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning("Subscription checkout sweep failed: {Type}", exception.GetType().Name);
            return null;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(_scopes, _logger, stoppingToken);
                await Task.Delay(Interval, _clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
