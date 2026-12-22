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
}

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

            await using (var setRole = new NpgsqlCommand($"SET LOCAL ROLE {SessionRole}", connection, transaction))
            {
                await setRole.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var subject = userId.ToString("D");
            await using (var setClaims = new NpgsqlCommand(
                "SELECT set_config('request.jwt.claims', @claims, true), "
                + "set_config('request.jwt.claim.sub', @sub, true), "
                + "set_config('request.jwt.claim.role', @role, true)",
                connection,
                transaction))
            {
                setClaims.Parameters.AddWithValue("claims", JsonSerializer.Serialize(new { sub = subject, role = SessionRole }));
                setClaims.Parameters.AddWithValue("sub", subject);
                setClaims.Parameters.AddWithValue("role", SessionRole);
                await setClaims.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var check = new NpgsqlCommand(
                "SELECT auth.uid(), current_user, "
                + "(SELECT r.rolsuper OR r.rolbypassrls FROM pg_catalog.pg_roles r WHERE r.rolname = session_user)",
                connection,
                transaction))
            await using (var reader = await check.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    throw new UserDatabaseUnavailableException("The user database session check returned no row.");
                }

                VerifySession(
                    userId,
                    reader.IsDBNull(0) ? null : reader.GetGuid(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) || reader.GetBoolean(2));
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

    public ValueTask DisposeAsync() => _dataSource?.DisposeAsync() ?? ValueTask.CompletedTask;
}
