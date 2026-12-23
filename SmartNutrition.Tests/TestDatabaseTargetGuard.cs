using System.Collections;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace SmartNutrition.Tests;

/// <summary>
/// Raised before any PostgreSQL connection is opened when a test would target a database it must never touch.
/// </summary>
public sealed class UnsafeTestDatabaseTargetException(string message) : InvalidOperationException(message);

/// <summary>
/// Central safety guard for every PostgreSQL connection made by this test assembly.
///
/// Installed by a module initializer, so it applies whenever the assembly is loaded, whatever the test filter or test
/// class, including connections made by the application code under test (EF Core, NpgsqlDataSource, NpgsqlConnection).
/// Npgsql logs "opening physical connection" (host, port, database, user) before it opens a socket; the guard's
/// global logger validates that target there and throws, so a refused target receives no network traffic, no SQL and
/// no Auth account.
///
/// Rules: the shared/production project <see cref="ForbiddenProjectRef"/> is refused everywhere (any host, any part
/// of the connection string). Loopback hosts (the disposable local servers) are allowed. The only permitted Supabase
/// target is the isolated project <see cref="IsolatedProjectRef"/>. Any other remote host is refused.
///
/// In addition, connection strings read from User Secrets or environment variables are validated where they are read
/// (<see cref="Validate"/>), and process environment variables that name the shared project are removed from this
/// test process at load time (the machine's environment is not changed).
/// </summary>
public static class TestDatabaseTargetGuard
{
    public const string ForbiddenProjectRef = "punnhqbwgvprdjrvtwpf";
    public const string IsolatedProjectRef = "oyfkgluxjnflnppkijyb";

    private static readonly List<string> ScrubbedVariables = [];

    /// <summary>True once the global Npgsql logger is installed for this process.</summary>
    public static bool Installed { get; private set; }

    /// <summary>Names (never values) of process environment variables removed because they named the shared project.</summary>
    public static IReadOnlyList<string> ScrubbedEnvironmentVariables
    {
        get
        {
            lock (ScrubbedVariables)
            {
                return [.. ScrubbedVariables];
            }
        }
    }

#pragma warning disable CA2255 // A module initializer is the point: the guard must exist before any test runs.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Install()
    {
        ScrubEnvironment();
        // NpgsqlConnection (and EF Core with a connection string) report each physical open to the global logger.
        NpgsqlLoggingConfiguration.InitializeLogging(new GuardLoggerFactory(), parameterLoggingEnabled: false);
        // Npgsql 9 data sources do not use the global logger and emit no open event: the application builds every
        // data source through NpgsqlDataSourceGuard, validated here when it is built. Tests never build raw data
        // sources (enforced by TestDatabaseTargetGuardTests).
        SmartNutrition.Data.NpgsqlDataSourceGuard.Validate = builder =>
        {
            if ((builder.ConnectionString ?? string.Empty).Contains(ForbiddenProjectRef, StringComparison.OrdinalIgnoreCase))
            {
                throw Refused("an application data source", "it targets the shared/production Supabase project");
            }

            ValidateTarget(builder.Host, builder.Username, "an application data source");
        };
        Installed = true;
    }

    /// <summary>
    /// Returns <paramref name="connectionString"/> unchanged when it is a permitted test target; otherwise throws
    /// <see cref="UnsafeTestDatabaseTargetException"/>. Never includes secrets in the message.
    /// </summary>
    public static string Validate(string? connectionString, string source)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new UnsafeTestDatabaseTargetException($"Test database guard: {source} has no connection string.");
        }

        if (connectionString.Contains(ForbiddenProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            throw Refused(source, "it targets the shared/production Supabase project");
        }

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            throw Refused(source, "it is not a valid PostgreSQL connection string");
        }

        ValidateTarget(builder.Host, builder.Username, source);
        return connectionString;
    }

    internal static void ValidateTarget(string? hosts, string? username, string source)
    {
        if ((hosts ?? string.Empty).Contains(ForbiddenProjectRef, StringComparison.OrdinalIgnoreCase)
            || (username ?? string.Empty).Contains(ForbiddenProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            throw Refused(source, "it targets the shared/production Supabase project");
        }

        var hostList = (hosts ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(host => host.Split(':')[0])
            .ToList();
        if (hostList.Count == 0)
        {
            throw Refused(source, "it names no host");
        }

        foreach (var host in hostList)
        {
            if (IsLoopback(host))
            {
                continue;
            }

            if (IsSupabase(host))
            {
                // Pooler logins carry the project as "<role>.<project>"; direct hosts carry it in the host name.
                var tenant = (username ?? string.Empty).Split('.') is [_, var project, ..] ? project : null;
                if (string.Equals(tenant, IsolatedProjectRef, StringComparison.OrdinalIgnoreCase)
                    || host.Contains(IsolatedProjectRef, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                throw Refused(source, "the only permitted Supabase test target is the isolated project");
            }

            throw Refused(source, "it is neither a loopback server nor the isolated Supabase project");
        }
    }

    /// <summary>Removes, from this test process only, environment variables whose value names the shared project.</summary>
    internal static void ScrubEnvironment()
    {
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string name
                && entry.Value is string value
                && value.Contains(ForbiddenProjectRef, StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable(name, null);
                lock (ScrubbedVariables)
                {
                    ScrubbedVariables.Add(name);
                }
            }
        }
    }

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host == "::1"
        || host == "[::1]"
        || (System.Net.IPAddress.TryParse(host, out var address) && System.Net.IPAddress.IsLoopback(address));

    private static bool IsSupabase(string host) =>
        host.EndsWith(".supabase.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".supabase.co", StringComparison.OrdinalIgnoreCase);

    private static UnsafeTestDatabaseTargetException Refused(string source, string reason) =>
        new($"Test database guard refused {source}: {reason}. No connection was opened, no SQL ran and no Auth account was "
            + $"created. Permitted targets: loopback disposable servers and the isolated project {IsolatedProjectRef}.");

    /// <summary>Validates the target of every physical connection Npgsql opens in this process.</summary>
    private sealed class GuardLoggerFactory : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName) => new GuardLogger(categoryName);

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class GuardLogger(string category) : ILogger
    {
        private readonly bool _connectionCategory = category.StartsWith("Npgsql.Connection", StringComparison.Ordinal);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => _connectionCategory;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!_connectionCategory || state is not IEnumerable<KeyValuePair<string, object?>> values)
            {
                return;
            }

            string? host = null;
            string? connectionString = null;
            foreach (var (key, value) in values)
            {
                if (key == "Host")
                {
                    host = value?.ToString();
                }
                else if (key == "ConnectionString")
                {
                    connectionString = value?.ToString();
                }
            }

            if (host is null)
            {
                return;
            }

            // Npgsql's user-facing connection string never contains the password.
            var username = connectionString is null ? null : new NpgsqlConnectionStringBuilder(connectionString).Username;
            if ((connectionString ?? string.Empty).Contains(ForbiddenProjectRef, StringComparison.OrdinalIgnoreCase))
            {
                throw Refused("an Npgsql connection", "it targets the shared/production Supabase project");
            }

            ValidateTarget(host, username, "an Npgsql connection");
        }
    }
}
