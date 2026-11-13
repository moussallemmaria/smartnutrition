namespace SmartNutrition.Deletion;

// In-memory claim used by isolated tests. One lock covers the status change.
public sealed class AtomicDeletionQueue : IDeletionWorkQueue
{
    private readonly object _gate = new();
    private readonly List<QueuedDeletion> _rows;

    public AtomicDeletionQueue(IEnumerable<QueuedDeletion> rows)
    {
        _rows = rows.ToList();
    }

    public Task<IReadOnlyList<DeletionWorkItem>> ClaimDueAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var row = _rows.FirstOrDefault(candidate => IsClaimable(candidate, now));
            if (row is null)
            {
                return Task.FromResult<IReadOnlyList<DeletionWorkItem>>([]);
            }

            row.Status = Data.DeletionRequestStatuses.Processing;
            row.ProcessingStartedAt = now.UtcDateTime;
            return Task.FromResult<IReadOnlyList<DeletionWorkItem>>([ToItem(row)]);
        }
    }

    public Task<IReadOnlyList<DeletionWorkItem>> ReminderCandidatesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IReadOnlyList<DeletionWorkItem> items = _rows
                .Where(row => row.ReminderSentAt is null)
                .Select(ToItem)
                .ToArray();
            return Task.FromResult(items);
        }
    }

    public Task RecordReminderAsync(Guid deletionRequestId, DateTimeOffset sentAt, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var row = Find(deletionRequestId);
            if (row.ReminderSentAt is null)
            {
                row.ReminderSentAt = sentAt.UtcDateTime;
            }

            return Task.CompletedTask;
        }
    }

    public Task SaveCheckpointAsync(Guid deletionRequestId, string checkpoint, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Find(deletionRequestId).ProgressCheckpoint = checkpoint;
            return Task.CompletedTask;
        }
    }

    public Task MarkCompletedAsync(Guid deletionRequestId, DateTimeOffset processedAt, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var row = Find(deletionRequestId);
            row.Status = Data.DeletionRequestStatuses.Completed;
            row.ProcessedAt = processedAt.UtcDateTime;
            return Task.CompletedTask;
        }
    }

    public Task MarkFailedAsync(Guid deletionRequestId, string failureCode, DateTimeOffset failedAt, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var row = Find(deletionRequestId);
            row.Status = Data.DeletionRequestStatuses.Failed;
            row.FailureCode = failureCode;
            row.FailureCount++;
            row.LastFailureAt = failedAt.UtcDateTime;
            return Task.CompletedTask;
        }
    }

    public string StatusOf(Guid deletionRequestId)
    {
        lock (_gate)
        {
            return Find(deletionRequestId).Status;
        }
    }

    public string? FailureCodeOf(Guid deletionRequestId)
    {
        lock (_gate)
        {
            return Find(deletionRequestId).FailureCode;
        }
    }

    public string? CheckpointOf(Guid deletionRequestId)
    {
        lock (_gate)
        {
            return Find(deletionRequestId).ProgressCheckpoint;
        }
    }

    private static bool IsClaimable(QueuedDeletion row, DateTimeOffset now)
    {
        if (DeletionPolicy.IsDueForProcessing(
                row.Status, row.ReviewedForProcessing, row.ScheduledDeletionAt, now, true))
        {
            return true;
        }

        if (string.Equals(row.Status, Data.DeletionRequestStatuses.Failed, StringComparison.Ordinal))
        {
            return row.ReviewedForProcessing
                && row.ScheduledDeletionAt is not null
                && row.ScheduledDeletionAt.Value <= now.UtcDateTime;
        }

        // Only reclaim Processing after a stale processing start (matches DeletionSql.Claim).
        return string.Equals(row.Status, Data.DeletionRequestStatuses.Processing, StringComparison.Ordinal)
            && row.ReviewedForProcessing
            && row.ScheduledDeletionAt is not null
            && row.ScheduledDeletionAt.Value <= now.UtcDateTime
            && row.ProcessingStartedAt is not null
            && row.ProcessingStartedAt.Value <= now.UtcDateTime.AddHours(-1);
    }

    private QueuedDeletion Find(Guid deletionRequestId) =>
        _rows.Single(row => row.DeletionRequestId == deletionRequestId);

    private static DeletionWorkItem ToItem(QueuedDeletion row) => new()
    {
        DeletionRequestId = row.DeletionRequestId,
        UserId = row.UserId,
        Status = row.Status,
        ReviewedForProcessing = row.ReviewedForProcessing,
        ScheduledDeletionAt = row.ScheduledDeletionAt,
        ReminderSentAt = row.ReminderSentAt,
        ProgressCheckpoint = row.ProgressCheckpoint
    };
}

public sealed class QueuedDeletion
{
    public required Guid DeletionRequestId { get; init; }
    public required Guid UserId { get; init; }
    public required string Status { get; set; }
    public required bool ReviewedForProcessing { get; init; }
    public DateTime? ScheduledDeletionAt { get; init; }
    public DateTime? ReminderSentAt { get; set; }
    public string? ProgressCheckpoint { get; set; }
    public DateTime? ProcessingStartedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public int FailureCount { get; set; }
    public DateTime? LastFailureAt { get; set; }
    public string? FailureCode { get; set; }
}
