using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SmartNutrition.Data;

namespace SmartNutrition.Deletion;

/// <summary>
/// One database session for the FR-004 RetainedRecords step: the unresolved-payment check, the
/// anonymise or delete statements for medical, billing and care rows, and the blocking-reference check.
/// The checks and writes share one transaction, so nothing is anonymised unless every statement succeeds.
/// </summary>
public interface IDeletionSqlSession : IAsyncDisposable
{
    /// <summary>True when the session runs as the trusted backend login (<c>smartnutrition_trusted</c>).</summary>
    bool IsTrusted { get; }

    Task<long> CountAsync(string statement, Guid userId, CancellationToken cancellationToken);

    Task ExecuteAsync(string statement, Guid userId, CancellationToken cancellationToken);

    /// <summary>Commits the writes. Statements after this run outside a transaction (read-only counts).</summary>
    Task CommitAsync(CancellationToken cancellationToken);
}

public interface IRetainedRecordsDatabase
{
    Task<IDeletionSqlSession> BeginAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Payment writes require the trusted backend (<c>payment_writes_require_trusted_backend</c>), and clearing
/// an appointment's client requires it too (<c>protect_appointment_status</c>), so the RetainedRecords step
/// runs on ConnectionStrings:TrustedConnection when it is configured. The database triggers still check every
/// change; nothing is disabled or bypassed beyond what that login is already granted.
/// Without a trusted connection (local development without one), the step keeps its earlier behaviour on the
/// default connection; on a database with the payment trigger that path fails and the request is retried.
/// </summary>
public sealed class TrustedRetainedRecordsDatabase : IRetainedRecordsDatabase
{
    private readonly ITrustedDatabase _trusted;
    private readonly ApplicationDbContext _fallback;
    private readonly ILogger<TrustedRetainedRecordsDatabase> _logger;

    public TrustedRetainedRecordsDatabase(
        ITrustedDatabase trusted,
        ApplicationDbContext fallback,
        ILogger<TrustedRetainedRecordsDatabase> logger)
    {
        _trusted = trusted;
        _fallback = fallback;
        _logger = logger;
    }

    public async Task<IDeletionSqlSession> BeginAsync(CancellationToken cancellationToken)
    {
        if (_trusted.IsConfigured)
        {
            var scope = await _trusted.BeginAsync(cancellationToken);
            try
            {
                var transaction = scope.Db.Database.CurrentTransaction?.GetDbTransaction()
                    ?? throw new InvalidOperationException("The trusted database scope has no transaction.");
                return new AdoDeletionSqlSession(
                    scope.Db.Database.GetDbConnection(),
                    transaction,
                    isTrusted: true,
                    commit: scope.CommitAsync,
                    dispose: scope.DisposeAsync);
            }
            catch
            {
                await scope.DisposeAsync();
                throw;
            }
        }

        _logger.LogWarning(
            "ConnectionStrings:TrustedConnection is not configured; deletion retained records use the default connection.");
        var connection = _fallback.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var fallbackTransaction = await connection.BeginTransactionAsync(cancellationToken);
        return new AdoDeletionSqlSession(
            connection,
            fallbackTransaction,
            isTrusted: false,
            commit: fallbackTransaction.CommitAsync,
            dispose: fallbackTransaction.DisposeAsync);
    }
}

internal sealed class AdoDeletionSqlSession : IDeletionSqlSession
{
    private readonly DbConnection _connection;
    private readonly DbTransaction _transaction;
    private readonly Func<CancellationToken, Task> _commit;
    private readonly Func<ValueTask> _dispose;
    private bool _committed;

    public AdoDeletionSqlSession(
        DbConnection connection,
        DbTransaction transaction,
        bool isTrusted,
        Func<CancellationToken, Task> commit,
        Func<ValueTask> dispose)
    {
        _connection = connection;
        _transaction = transaction;
        IsTrusted = isTrusted;
        _commit = commit;
        _dispose = dispose;
    }

    public bool IsTrusted { get; }

    public async Task<long> CountAsync(string statement, Guid userId, CancellationToken cancellationToken)
    {
        await using var command = Create(statement, userId);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull ? 0 : Convert.ToInt64(value);
    }

    public async Task ExecuteAsync(string statement, Guid userId, CancellationToken cancellationToken)
    {
        if (_committed)
        {
            throw new InvalidOperationException("Writes are not allowed after the deletion session committed.");
        }

        await using var command = Create(statement, userId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        await _commit(cancellationToken);
        _committed = true;
    }

    // An uncommitted transaction is rolled back here.
    public ValueTask DisposeAsync() => _dispose();

    private DbCommand Create(string statement, Guid userId)
    {
        var command = _connection.CreateCommand();
        command.Transaction = _committed ? null : _transaction;
        command.CommandText = statement;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "userId";
        parameter.Value = userId;
        command.Parameters.Add(parameter);
        return command;
    }
}
