using System.Data;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Deletion;

// Runs one checkpoint. Database, storage, and Auth are separate. Production policy throws before any write.
public sealed class PostgresDeletionStepExecutor : IDeletionStepExecutor
{
    private readonly ApplicationDbContext _database;
    private readonly RetentionPolicy _policy;
    private readonly IUserStorageCleanup _storage;
    private readonly IUserAuthCleanup _auth;
    private readonly ILogger<PostgresDeletionStepExecutor> _logger;

    public PostgresDeletionStepExecutor(
        ApplicationDbContext database,
        RetentionPolicy policy,
        IUserStorageCleanup storage,
        IUserAuthCleanup auth,
        ILogger<PostgresDeletionStepExecutor> logger)
    {
        _database = database;
        _policy = policy;
        _storage = storage;
        _auth = auth;
        _logger = logger;
    }

    public async Task ExecuteAsync(string step, DeletionWorkItem item, CancellationToken cancellationToken)
    {
        if (item.UserId is null)
        {
            throw new DeletionStepException("request_mismatch");
        }

        if (_policy.BlocksActivation)
        {
            throw new DeletionStepException("retention_approval_required");
        }

        try
        {
            switch (step)
            {
                case "PersonalData":
                    await ExecuteAllAsync(DeletionSql.PersonalStatements, item.UserId.Value, cancellationToken);
                    break;
                case "Storage":
                    await _storage.DeleteUserFolderAsync(item.UserId.Value, cancellationToken);
                    await ExecuteAllAsync(DeletionSql.StorageRowStatements, item.UserId.Value, cancellationToken);
                    break;
                case "RetainedRecords":
                    await ApplyRetentionAsync(item.UserId.Value, cancellationToken);
                    break;
                case "AuthAccount":
                    await RequireNoBlockingReferenceAsync(item.UserId.Value, cancellationToken);
                    await _auth.DeleteAsync(item.UserId.Value, cancellationToken);
                    break;
                case "Finalize":
                    await RequireNoBlockingReferenceAsync(item.UserId.Value, cancellationToken);
                    await ExecuteAsync(DeletionSql.DeleteUser, item.UserId.Value, cancellationToken);
                    break;
                default:
                    throw new DeletionStepException("unknown_deletion_step");
            }
        }
        catch (DeletionStepException exception)
        {
            _logger.LogWarning(
                "Deletion step {Step} failed for request {DeletionRequestId} with code {FailureCode}.",
                step,
                item.DeletionRequestId,
                exception.FailureCode);
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Deletion step {Step} failed for request {DeletionRequestId}.",
                step,
                item.DeletionRequestId);
            throw new DeletionStepException("deletion_step_failed");
        }
    }

    private async Task ApplyRetentionAsync(Guid userId, CancellationToken cancellationToken)
    {
        var medical = _policy.For("Medical conditions");
        var billing = _policy.For("Billing");
        var clinic = _policy.For("Care relationships");
        if (medical == RetentionDisposition.RequiresApproval
            || billing == RetentionDisposition.RequiresApproval
            || clinic == RetentionDisposition.RequiresApproval)
        {
            throw new DeletionStepException("retention_approval_required");
        }

        if (medical == RetentionDisposition.Delete
            && billing == RetentionDisposition.Delete
            && clinic == RetentionDisposition.Delete)
        {
            await ExecuteAllAsync(DeletionSql.DeleteHeldStatements, userId, cancellationToken);
        }
        else if (medical == RetentionDisposition.Anonymize
            && billing == RetentionDisposition.Anonymize
            && clinic == RetentionDisposition.Anonymize)
        {
            if (!_policy.AllowAnonymization)
            {
                throw new DeletionStepException("retention_schema_unapproved");
            }

            await ExecuteAllAsync(DeletionSql.AnonymizeStatements, userId, cancellationToken);
        }
        else
        {
            // Mixed Delete / Anonymize / RetainRestricted: apply per category.
            if ((medical == RetentionDisposition.Anonymize
                    || billing == RetentionDisposition.Anonymize
                    || clinic == RetentionDisposition.Anonymize)
                && !_policy.AllowAnonymization)
            {
                throw new DeletionStepException("retention_schema_unapproved");
            }

            await ApplyOneAsync("Medical conditions", userId, medical, cancellationToken);
            await ApplyOneAsync("Billing", userId, billing, cancellationToken);
            await ApplyOneAsync("Care relationships", userId, clinic, cancellationToken);
        }

        await RequireNoBlockingReferenceAsync(userId, cancellationToken);
    }

    private async Task ApplyOneAsync(
        string category,
        Guid userId,
        RetentionDisposition disposition,
        CancellationToken cancellationToken)
    {
        if (disposition == RetentionDisposition.RetainRestricted)
        {
            return;
        }

        if (disposition == RetentionDisposition.Delete)
        {
            await ExecuteAllAsync(StatementsFor(category, delete: true), userId, cancellationToken);
            return;
        }

        if (disposition == RetentionDisposition.Anonymize)
        {
            await ExecuteAllAsync(StatementsFor(category, delete: false), userId, cancellationToken);
        }
    }

    private static IReadOnlyList<string> StatementsFor(string category, bool delete)
    {
        var source = delete ? DeletionSql.DeleteHeldStatements : DeletionSql.AnonymizeStatements;
        return category switch
        {
            "Medical conditions" => source.Where(statement => statement.Contains("MedicalConditions", StringComparison.Ordinal)).ToArray(),
            "Billing" => source.Where(statement =>
                statement.Contains("Payments", StringComparison.Ordinal)
                || statement.Contains("Subscriptions", StringComparison.Ordinal)
                || statement.Contains("FeatureUsageEvents", StringComparison.Ordinal)).ToArray(),
            _ => source.Where(statement =>
                statement.Contains("Appointments", StringComparison.Ordinal)
                || statement.Contains("ClientAssignments", StringComparison.Ordinal)).ToArray()
        };
    }

    private async Task RequireNoBlockingReferenceAsync(Guid userId, CancellationToken cancellationToken)
    {
        foreach (var statement in DeletionSql.BlockingReferenceCounts)
        {
            if (await CountAsync(statement, userId, cancellationToken) > 0)
            {
                throw new DeletionStepException("blocking_retention_reference");
            }
        }
    }

    private async Task ExecuteAllAsync(
        IReadOnlyList<string> statements,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var statement in statements)
        {
            await ExecuteOnAsync(connection, transaction, statement, userId, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task ExecuteAsync(string statement, Guid userId, CancellationToken cancellationToken)
    {
        var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteOnAsync(connection, transaction, statement, userId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task ExecuteOnAsync(
        System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction,
        string statement,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = statement;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "userId";
        parameter.Value = userId;
        command.Parameters.Add(parameter);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<long> CountAsync(string statement, Guid userId, CancellationToken cancellationToken)
    {
        var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "userId";
        parameter.Value = userId;
        command.Parameters.Add(parameter);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull ? 0 : Convert.ToInt64(value);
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
}
