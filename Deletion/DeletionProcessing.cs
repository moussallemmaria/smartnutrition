using SmartNutrition.Data;

namespace SmartNutrition.Deletion;

public sealed class DeletionWorkItem
{
    public required Guid DeletionRequestId { get; init; }
    public Guid? UserId { get; init; }
    public required string Status { get; init; }
    public required bool ReviewedForProcessing { get; init; }
    public DateTime? ScheduledDeletionAt { get; init; }
    public DateTime? ReminderSentAt { get; init; }
    public string? ProgressCheckpoint { get; init; }
}

public interface IDeletionWorkQueue
{
    Task<IReadOnlyList<DeletionWorkItem>> ClaimDueAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<DeletionWorkItem>> ReminderCandidatesAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task RecordReminderAsync(Guid deletionRequestId, DateTimeOffset sentAt, CancellationToken cancellationToken);

    Task SaveCheckpointAsync(Guid deletionRequestId, string checkpoint, CancellationToken cancellationToken);

    Task MarkCompletedAsync(Guid deletionRequestId, DateTimeOffset processedAt, CancellationToken cancellationToken);

    Task MarkFailedAsync(Guid deletionRequestId, string failureCode, DateTimeOffset failedAt, CancellationToken cancellationToken);
}

public interface IDeletionStepExecutor
{
    Task ExecuteAsync(string step, DeletionWorkItem item, CancellationToken cancellationToken);
}

public interface IDeletionProcessingGate
{
    bool PermanentProcessingEnabled { get; }
}

public sealed class DeletionRunResult
{
    public bool Ran { get; init; }
    public int Completed { get; init; }
    public int Failed { get; init; }
    public int Reminders { get; init; }
}

// Selects due requests and resumes from the last checkpoint. It does nothing while the flag is off.
public sealed class DeletionProcessor
{
    private readonly IDeletionProcessingGate _gate;
    private readonly IDeletionWorkQueue _queue;
    private readonly IDeletionStepExecutor _steps;
    private readonly IDeletionCompletionMailer? _mailer;
    private readonly IDeletionRecipientLookup? _recipients;

    public DeletionProcessor(
        IDeletionProcessingGate gate,
        IDeletionWorkQueue queue,
        IDeletionStepExecutor steps,
        IDeletionCompletionMailer? mailer = null,
        IDeletionRecipientLookup? recipients = null)
    {
        _gate = gate;
        _queue = queue;
        _steps = steps;
        _mailer = mailer;
        _recipients = recipients;
    }

    public async Task<DeletionRunResult> RunOnceAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!_gate.PermanentProcessingEnabled)
        {
            return new DeletionRunResult();
        }

        var reminders = 0;
        foreach (var candidate in await _queue.ReminderCandidatesAsync(now, cancellationToken))
        {
            if (!DeletionPolicy.IsReminderDue(
                    candidate.Status,
                    candidate.ReviewedForProcessing,
                    candidate.ScheduledDeletionAt,
                    candidate.ReminderSentAt,
                    now))
            {
                continue;
            }

            await _queue.RecordReminderAsync(candidate.DeletionRequestId, now, cancellationToken);
            reminders++;
        }

        var completed = 0;
        var failed = 0;
        foreach (var item in await _queue.ClaimDueAsync(now, cancellationToken))
        {
            if (!item.ReviewedForProcessing
                || item.ScheduledDeletionAt is null
                || item.ScheduledDeletionAt.Value > now.UtcDateTime)
            {
                // Claim should not return these; mark Failed so the row is not stuck in Processing.
                await _queue.MarkFailedAsync(item.DeletionRequestId, "claim_ineligible", now, cancellationToken);
                failed++;
                continue;
            }

            try
            {
                // Capture email before personal-data wipe removes Users.
                var recipientEmail = _recipients is null
                    ? null
                    : await _recipients.FindEmailAsync(item.UserId, cancellationToken);

                var step = DeletionPolicy.NextStep(item.ProgressCheckpoint);
                while (step is not null)
                {
                    await _steps.ExecuteAsync(step, item, cancellationToken);
                    await _queue.SaveCheckpointAsync(item.DeletionRequestId, step, cancellationToken);
                    step = DeletionPolicy.NextStep(step);
                }

                if (_mailer is not null)
                {
                    // Email failure is logged by the mailer and must not block completion.
                    await _mailer.TrySendAsync(item.DeletionRequestId, recipientEmail, cancellationToken);
                }

                await _queue.MarkCompletedAsync(item.DeletionRequestId, now, cancellationToken);
                completed++;
            }
            catch (DeletionStepException exception)
            {
                await _queue.MarkFailedAsync(item.DeletionRequestId, exception.FailureCode, now, cancellationToken);
                failed++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Unexpected errors must not leave the row permanently in Processing.
                await _queue.MarkFailedAsync(item.DeletionRequestId, "processing_interrupted", now, cancellationToken);
                failed++;
            }
        }

        return new DeletionRunResult { Ran = true, Completed = completed, Failed = failed, Reminders = reminders };
    }
}

public sealed class DeletionStepException : Exception
{
    public DeletionStepException(string failureCode) : base(failureCode)
    {
        FailureCode = failureCode;
    }

    public string FailureCode { get; }
}
