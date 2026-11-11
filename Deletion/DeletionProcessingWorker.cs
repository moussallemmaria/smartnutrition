namespace SmartNutrition.Deletion;

// Daily tick. While the flag is false it does not read deletion rows or call Supabase.
public sealed class DeletionProcessingWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DeletionProcessingWorker> _logger;

    public DeletionProcessingWorker(IServiceScopeFactory scopes, ILogger<DeletionProcessingWorker> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<DeletionProcessor>();
                var result = await processor.RunOnceAsync(TimeProvider.System.GetUtcNow(), stoppingToken);
                if (result.Ran)
                {
                    _logger.LogInformation(
                        "Deletion processing finished. Completed {Completed}, failed {Failed}, reminders {Reminders}.",
                        result.Completed,
                        result.Failed,
                        result.Reminders);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Deletion processing tick failed.");
            }

            await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
        }
    }
}

public sealed class NotConfiguredDeletionWorkQueue : IDeletionWorkQueue
{
    public Task<IReadOnlyList<DeletionWorkItem>> ClaimDueAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DeletionWorkItem>>([]);

    public Task<IReadOnlyList<DeletionWorkItem>> ReminderCandidatesAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DeletionWorkItem>>([]);

    public Task RecordReminderAsync(Guid deletionRequestId, DateTimeOffset sentAt, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task SaveCheckpointAsync(Guid deletionRequestId, string checkpoint, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task MarkCompletedAsync(Guid deletionRequestId, DateTimeOffset processedAt, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task MarkFailedAsync(Guid deletionRequestId, string failureCode, DateTimeOffset failedAt, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
