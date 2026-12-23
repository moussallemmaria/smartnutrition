using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SmartNutrition.Data;

/// <summary>
/// Bypass-RLS login (<c>smartnutrition_trusted</c>). Used for FR-063 payment settlement /
/// Booked transitions, and for read-only cross-user appointment conflict intervals when
/// availability eligibility cannot see other clients' PendingDeposit/Booked rows under RLS.
/// Never use for ordinary profile or directory field reads. ConnectionStrings:TrustedConnection.
/// </summary>
public interface ITrustedDatabase
{
    bool IsConfigured { get; }

    Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken);
}

public sealed class NpgsqlTrustedDatabase : ITrustedDatabase, IAsyncDisposable
{
    public const string ConnectionStringName = "TrustedConnection";
    public const string RequiredLogin = "smartnutrition_trusted";
    private const string ForbiddenSharedProjectRef = "punnhqbwgvprdjrvtwpf";

    private readonly NpgsqlDataSource? _dataSource;

    public NpgsqlTrustedDatabase(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        if (connectionString.Contains(ForbiddenSharedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"ConnectionStrings:{ConnectionStringName} must not target the shared project.");
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        EnsureTrustedLogin(builder.Username);
        _dataSource = NpgsqlDataSourceGuard.Create(builder);
    }

    public bool IsConfigured => _dataSource is not null;

    public static void EnsureTrustedLogin(string? username)
    {
        var login = (username ?? string.Empty).Split('.')[0];
        if (!string.Equals(login, RequiredLogin, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"ConnectionStrings:{ConnectionStringName} must use login '{RequiredLogin}', not '{login}'.");
        }
    }

    public async Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken)
    {
        if (_dataSource is null)
        {
            throw new UserDatabaseUnavailableException(
                $"ConnectionStrings:{ConnectionStringName} is not configured.");
        }

        var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(connection)
                .Options;
            var db = new ApplicationDbContext(options);
            db.Database.UseTransaction(transaction);
            return UserDatabaseScope.ForNpgsql(connection, transaction, db);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_dataSource is not null)
        {
            return _dataSource.DisposeAsync();
        }

        return ValueTask.CompletedTask;
    }
}
