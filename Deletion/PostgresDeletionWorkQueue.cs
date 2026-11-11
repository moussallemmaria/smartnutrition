using System.Data;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Deletion;

// Owner connection. It does not open that connection while permanent processing is blocked.
public sealed class PostgresDeletionWorkQueue : IDeletionWorkQueue
{
    private readonly ApplicationDbContext _database;
    private readonly IDeletionProcessingGate _gate;

    public PostgresDeletionWorkQueue(ApplicationDbContext database, IDeletionProcessingGate gate)
    {
        _database = database;
        _gate = gate;
    }

    public async Task<IReadOnlyList<DeletionWorkItem>> ClaimDueAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!_gate.PermanentProcessingEnabled)
        {
            return [];
        }

        var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = DeletionSql.Claim;
        AddTimestamp(command, "now", now);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            await reader.DisposeAsync();
            await transaction.CommitAsync(cancellationToken);
            return [];
        }

        var item = new DeletionWorkItem
        {
            DeletionRequestId = reader.GetGuid(0),
            UserId = reader.GetGuid(1),
            Status = reader.GetString(2),
            ReviewedForProcessing = reader.GetBoolean(3),
            ScheduledDeletionAt = reader.IsDBNull(4) ? null : reader.GetDateTime(4),
            ReminderSentAt = reader.IsDBNull(5) ? null : reader.GetDateTime(5),
            ProgressCheckpoint = reader.IsDBNull(6) ? null : reader.GetString(6)
        };
        await reader.DisposeAsync();
        await transaction.CommitAsync(cancellationToken);
        return [item];
    }

    public async Task<IReadOnlyList<DeletionWorkItem>> ReminderCandidatesAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!_gate.PermanentProcessingEnabled)
        {
            return [];
        }

        var instant = Utc(now);
        var remindFrom = instant.AddDays(DeletionPolicy.ReminderLeadDays);
        return await _database.AccountDeletionRequests
            .AsNoTracking()
            .Where(request =>
                request.ReviewedForProcessing
                && request.ReminderSentAt == null
                && request.UserID != null
                && request.Status == DeletionRequestStatuses.Pending
                && request.ScheduledDeletionAt != null
                && request.ScheduledDeletionAt > instant
                && request.ScheduledDeletionAt <= remindFrom)
            .Select(request => new DeletionWorkItem
            {
                DeletionRequestId = request.DeletionRequestID,
                UserId = request.UserID,
                Status = request.Status,
                ReviewedForProcessing = request.ReviewedForProcessing,
                ScheduledDeletionAt = request.ScheduledDeletionAt,
                ReminderSentAt = request.ReminderSentAt,
                ProgressCheckpoint = request.ProgressCheckpoint
            })
            .ToListAsync(cancellationToken);
    }

    public async Task RecordReminderAsync(Guid deletionRequestId, DateTimeOffset sentAt, CancellationToken cancellationToken)
    {
        if (!_gate.PermanentProcessingEnabled)
        {
            return;
        }

        var request = await _database.AccountDeletionRequests
            .SingleAsync(item => item.DeletionRequestID == deletionRequestId, cancellationToken);
        if (request.ReminderSentAt is not null || request.UserID is null)
        {
            return;
        }

        _database.Notifications.Add(new Notification
        {
            NotificationID = Guid.NewGuid(),
            UserID = request.UserID.Value,
            Message = DeletionPolicy.ReminderMessage,
            NotificationType = "AccountDeletion",
            ScheduledAt = Utc(sentAt),
            SentAt = Utc(sentAt)
        });
        request.ReminderSentAt = Utc(sentAt);
        await _database.SaveChangesAsync(cancellationToken);
    }

    public async Task SaveCheckpointAsync(Guid deletionRequestId, string checkpoint, CancellationToken cancellationToken)
    {
        if (!_gate.PermanentProcessingEnabled)
        {
            return;
        }

        var request = await _database.AccountDeletionRequests
            .SingleAsync(item => item.DeletionRequestID == deletionRequestId, cancellationToken);
        request.ProgressCheckpoint = checkpoint;
        request.Status = DeletionRequestStatuses.Processing;
        await _database.SaveChangesAsync(cancellationToken);
    }

    public async Task MarkCompletedAsync(Guid deletionRequestId, DateTimeOffset processedAt, CancellationToken cancellationToken)
    {
        if (!_gate.PermanentProcessingEnabled)
        {
            return;
        }

        await _database.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE public."AccountDeletionRequests"
            SET "Status" = {DeletionRequestStatuses.Completed},
                "ProcessedAt" = {Utc(processedAt)},
                "FailureCode" = NULL
            WHERE "DeletionRequestID" = {deletionRequestId}
            """, cancellationToken);
    }

    public async Task MarkFailedAsync(
        Guid deletionRequestId,
        string failureCode,
        DateTimeOffset failedAt,
        CancellationToken cancellationToken)
    {
        if (!_gate.PermanentProcessingEnabled)
        {
            return;
        }

        var request = await _database.AccountDeletionRequests
            .SingleAsync(item => item.DeletionRequestID == deletionRequestId, cancellationToken);
        request.Status = DeletionRequestStatuses.Failed;
        request.FailureCode = failureCode;
        request.FailureCount++;
        request.LastFailureAt = Utc(failedAt);
        await _database.SaveChangesAsync(cancellationToken);
    }

    private async Task<System.Data.Common.DbConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = _database.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        return connection;
    }

    private static void AddTimestamp(System.Data.Common.DbCommand command, string name, DateTimeOffset value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = Utc(value);
        command.Parameters.Add(parameter);
    }

    private static DateTime Utc(DateTimeOffset value) =>
        DateTime.SpecifyKind(value.UtcDateTime, DateTimeKind.Utc);
}
