using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SmartNutrition.Data;

public sealed class UserDatabaseUnavailableException : Exception
{
    public UserDatabaseUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

public interface IUserDatabase
{
    bool IsConfigured { get; }

    // userId must come from a validated access token, never from the request body.
    Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// The user's own account status, read now and never cached, in a verified user session (row-level security
    /// applies). Null when the user has no row.
    /// </summary>
    async Task<UserAccountStatus?> ReadAccountStatusAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await BeginAsync(userId, cancellationToken).ConfigureAwait(false);
        var row = await scope.Db.Users
            .AsNoTracking()
            .Where(user => user.UserID == userId)
            .Select(user => new { user.AccountStatus, user.SuspendedAt })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
        return row is null ? null : new UserAccountStatus(row.AccountStatus, row.SuspendedAt);
    }
}

public sealed record UserAccountStatus(string Status, DateTime? SuspendedAt);

// One transaction on the restricted login. SET LOCAL and set_config(..., true)
// end with the transaction, so nothing leaks to the next pooled request.
public sealed class UserDatabaseScope : IAsyncDisposable
{
    private readonly NpgsqlConnection? _connection;
    private readonly NpgsqlTransaction? _transaction;
    private readonly Func<CancellationToken, Task> _commit;

    internal UserDatabaseScope(NpgsqlConnection connection, NpgsqlTransaction transaction, ApplicationDbContext db)
    {
        _connection = connection;
        _transaction = transaction;
        Db = db;
        _commit = cancellationToken => _transaction.CommitAsync(cancellationToken);
    }

    // In-memory service tests only. Production scopes always use the Npgsql constructor.
    public static UserDatabaseScope ForTests(
        ApplicationDbContext db,
        Func<CancellationToken, Task>? commit = null) =>
        new(db, commit);

    // Integration tests that need a real Npgsql transaction (concurrency / FOR UPDATE).
    public static UserDatabaseScope ForNpgsql(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ApplicationDbContext db) =>
        new(connection, transaction, db);

    private UserDatabaseScope(ApplicationDbContext db, Func<CancellationToken, Task>? commit)
    {
        Db = db;
        _commit = commit ?? (_ => Task.CompletedTask);
    }

    public ApplicationDbContext Db { get; }

    public Task CommitAsync(CancellationToken cancellationToken) => _commit(cancellationToken);

    // An uncommitted transaction is rolled back here.
    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync().ConfigureAwait(false);
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync().ConfigureAwait(false);
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}

// Mirrors how Supabase's own API runs requests: a NOINHERIT login switches to
// authenticated for one transaction, and auth.uid() reads the installed claims.
// Row-level security then applies to every statement in the scope.
public sealed class NpgsqlUserDatabase : IUserDatabase, IAsyncDisposable
{
    public const string ConnectionStringName = "UserConnection";
    public const string SessionRole = "authenticated";

    private static readonly string[] OwnerLogins = ["postgres", "supabase_admin", "smartnutrition_trusted"];

    private readonly NpgsqlDataSource? _dataSource;

    public NpgsqlUserDatabase(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        EnsureRestrictedLogin(builder.Username);
        _dataSource = NpgsqlDataSourceGuard.Create(builder);
    }

    public bool IsConfigured => _dataSource is not null;

    // Supabase's pooler expects "login.projectref", so only the part before the dot is the login.
    public static void EnsureRestrictedLogin(string? username)
    {
        var login = (username ?? string.Empty).Split('.')[0];
        if (login.Length == 0 || OwnerLogins.Contains(login, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"ConnectionStrings:{ConnectionStringName} must use a restricted login, not '{login}'.");
        }
    }

    // The checks run against what the database reports, so a wrong grant or a
    // different auth.uid() body fails closed instead of exposing other rows.
    public static void VerifySession(Guid expectedUserId, Guid? authUid, string currentUser, bool loginBypassesRls)
    {
        if (loginBypassesRls)
        {
            throw new UserDatabaseUnavailableException("The user database login bypasses row-level security.");
        }

        if (!string.Equals(currentUser, SessionRole, StringComparison.Ordinal))
        {
            throw new UserDatabaseUnavailableException("The user database session is not running as authenticated.");
        }

        if (authUid != expectedUserId)
        {
            throw new UserDatabaseUnavailableException("auth.uid() does not match the validated user.");
        }
    }

    public async Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (_dataSource is null)
        {
            throw new UserDatabaseUnavailableException(
                $"ConnectionStrings:{ConnectionStringName} is not configured.");
        }

        NpgsqlConnection? connection = null;
        NpgsqlTransaction? transaction = null;
        ApplicationDbContext? db = null;
        try
        {
            connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await using (var batch = CreateSessionBatch(connection, transaction, userId))
            await using (var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                await VerifySessionAsync(reader, userId, cancellationToken).ConfigureAwait(false);
            }

            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(connection)
                .Options;
            db = new ApplicationDbContext(options);
            await db.Database.UseTransactionAsync(transaction, cancellationToken).ConfigureAwait(false);

            var scope = new UserDatabaseScope(connection, transaction, db);
            connection = null;
            transaction = null;
            db = null;
            return scope;
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not UserDatabaseUnavailableException)
        {
            throw new UserDatabaseUnavailableException("The user database session could not be established.", exception);
        }
        finally
        {
            if (db is not null)
            {
                await db.DisposeAsync().ConfigureAwait(false);
            }

            if (transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }

            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    // NFR-002: every protected request makes this read, so the session commands and the status query travel together.
    // The status is used only after the session check, which comes first in the same answer, has passed.
    public async Task<UserAccountStatus?> ReadAccountStatusAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (_dataSource is null)
        {
            throw new UserDatabaseUnavailableException(
                $"ConnectionStrings:{ConnectionStringName} is not configured.");
        }

        try
        {
            await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            UserAccountStatus? status = null;
            await using (var batch = CreateSessionBatch(connection, transaction, userId))
            {
                batch.BatchCommands.Add(CreateAccountStatusCommand(userId));
                await using var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await VerifySessionAsync(reader, userId, cancellationToken).ConfigureAwait(false);
                if (!await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
                {
                    throw new UserDatabaseUnavailableException("The account status query returned no result.");
                }

                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    status = new UserAccountStatus(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetDateTime(1));
                }
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return status;
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not UserDatabaseUnavailableException)
        {
            throw new UserDatabaseUnavailableException("The account status could not be read.", exception);
        }
    }

    // The three session commands, sent in one message (one network round trip). PostgreSQL runs them in this order
    // and skips the rest if one fails.
    internal static NpgsqlBatch CreateSessionBatch(NpgsqlConnection? connection, NpgsqlTransaction? transaction, Guid userId)
    {
        var subject = userId.ToString("D");
        var setClaims = new NpgsqlBatchCommand(
            "SELECT set_config('request.jwt.claims', @claims, true), "
            + "set_config('request.jwt.claim.sub', @sub, true), "
            + "set_config('request.jwt.claim.role', @role, true)");
        setClaims.Parameters.AddWithValue("claims", JsonSerializer.Serialize(new { sub = subject, role = SessionRole }));
        setClaims.Parameters.AddWithValue("sub", subject);
        setClaims.Parameters.AddWithValue("role", SessionRole);
        return new NpgsqlBatch(connection, transaction)
        {
            BatchCommands =
            {
                new NpgsqlBatchCommand($"SET LOCAL ROLE {SessionRole}"),
                setClaims,
                new NpgsqlBatchCommand(
                    "SELECT auth.uid(), current_user, "
                    + "(SELECT r.rolsuper OR r.rolbypassrls FROM pg_catalog.pg_roles r WHERE r.rolname = session_user)"),
            },
        };
    }

    internal static NpgsqlBatchCommand CreateAccountStatusCommand(Guid userId)
    {
        var command = new NpgsqlBatchCommand(
            "SELECT \"AccountStatus\", \"SuspendedAt\" FROM public.\"Users\" WHERE \"UserID\" = @user");
        command.Parameters.AddWithValue("user", userId);
        return command;
    }

    // SET LOCAL ROLE returns no rows, so the reader starts on the set_config row and the check is the next result.
    private static async Task VerifySessionAsync(NpgsqlDataReader reader, Guid userId, CancellationToken cancellationToken)
    {
        if (!await reader.NextResultAsync(cancellationToken).ConfigureAwait(false)
            || !await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new UserDatabaseUnavailableException("The user database session check returned no row.");
        }

        VerifySession(
            userId,
            reader.IsDBNull(0) ? null : reader.GetGuid(0),
            reader.GetString(1),
            reader.IsDBNull(2) || reader.GetBoolean(2));
    }

    public ValueTask DisposeAsync() => _dataSource?.DisposeAsync() ?? ValueTask.CompletedTask;
}
