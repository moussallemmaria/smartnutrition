using Microsoft.Extensions.Hosting;
using Npgsql;
using SmartNutrition.Data;

namespace SmartNutrition.Auth;

/// <summary>
/// FR-075 disposable billing test mode (test-only, approved 2026-12-16). Off by default.
/// <para>
/// It lets the real API run its simulated payment provider against a throwaway local PostgreSQL 17 database
/// (<see cref="DatabaseName"/> on 127.0.0.1 or ::1) so the FR-075 fee lifecycle can be tested before January 2027
/// without touching the isolated project's approved billing configuration. It changes nothing else: sign-in,
/// JWT validation, authorization, clinic ownership, provider verification, the database triggers and the
/// <c>smartnutrition_trusted</c> identity check all run exactly as in every other environment.
/// </para>
/// <para>
/// Opt-in only through the process environment variable <see cref="FlagVariable"/> set to <see cref="FlagValue"/>;
/// configuration files cannot enable it. Once the variable is present the mode fails closed: startup stops unless
/// every condition holds (Development environment; all three connection strings on loopback, database
/// <see cref="DatabaseName"/>, real role names without a tenant suffix; no configuration value naming the shared
/// project; Auth on the isolated project; and the database marker row written when the disposable database was
/// created).
/// </para>
/// </summary>
public static class Fr075DisposableTestMode
{
    public const string FlagVariable = "SMARTNUTRITION_FR075_DISPOSABLE_TEST";
    public const string FlagValue = "enable-fr075-disposable-billing-tests";
    public const string DatabaseName = "smartnutrition_fr075_disposable";
    public const string MarkerQuery = "SELECT \"Marker\" FROM fr075_disposable_test.marker WHERE \"Id\" = 1";
    public const string MarkerValue = "SmartNutrition FR-075 disposable billing test database - synthetic data only";
    public const string OwnerLogin = "postgres";
    public const string TrustedLogin = "smartnutrition_trusted";
    public const string UserLogin = Fr060IsolatedEnvironment.RestrictedApiLogin;

    private static readonly string[] LoopbackHosts = ["127.0.0.1", "::1"];

    private static readonly (string Key, string Login)[] Connections =
    [
        ("DefaultConnection", OwnerLogin),
        (NpgsqlTrustedDatabase.ConnectionStringName, TrustedLogin),
        (NpgsqlUserDatabase.ConnectionStringName, UserLogin),
    ];

    public sealed record Evaluation(bool Requested, bool Ready, string FailureReason)
    {
        public static readonly Evaluation NotRequested = new(false, false, "Disposable test mode is not requested.");

        public static Evaluation Fail(string reason) => new(true, false, reason);
    }

    /// <summary>The flag as the process environment holds it (never configuration files).</summary>
    public static string? ReadFlag() => Environment.GetEnvironmentVariable(FlagVariable);

    /// <summary>True only when the flag is set and every configuration condition holds.</summary>
    public static bool IsActive(IConfiguration configuration, IHostEnvironment environment) =>
        Evaluate(configuration, environment, ReadFlag()).Ready;

    /// <summary>Checks the configuration without opening a connection. <paramref name="flag"/> is the raw variable.</summary>
    public static Evaluation Evaluate(IConfiguration configuration, IHostEnvironment environment, string? flag)
    {
        if (flag is null)
        {
            return Evaluation.NotRequested;
        }

        if (!string.Equals(flag, FlagValue, StringComparison.Ordinal))
        {
            return Evaluation.Fail($"{FlagVariable} is set but not to the expected value; refusing to start.");
        }

        if (!string.Equals(environment.EnvironmentName, Environments.Development, StringComparison.Ordinal))
        {
            return Evaluation.Fail(
                $"FR-075 disposable test mode runs only in the Development environment (current: {environment.EnvironmentName}).");
        }

        foreach (var (key, value) in configuration.AsEnumerable())
        {
            if (Fr060IsolatedEnvironment.ContainsForbiddenSharedProject(value))
            {
                return Evaluation.Fail(
                    $"Configuration value '{key}' names the shared project {Fr060IsolatedEnvironment.ForbiddenSharedProjectRef}; "
                    + "override it for the disposable run.");
            }
        }

        foreach (var (key, login) in Connections)
        {
            var failure = CheckConnection(key, configuration.GetConnectionString(key), login);
            if (failure is not null)
            {
                return Evaluation.Fail(failure);
            }
        }

        // Sign-in and JWT validation stay on the isolated project's Supabase Auth (synthetic demo accounts).
        var issuerRef = OAuthLabEnvironment.TryReadProjectRefFromHttpsUrl(configuration[$"{SupabaseJwtSettings.SectionName}:Issuer"]);
        var jwksRef = OAuthLabEnvironment.TryReadProjectRefFromHttpsUrl(configuration[$"{SupabaseJwtSettings.SectionName}:Signing:JwksUri"]);
        if (!string.Equals(issuerRef, Fr060IsolatedEnvironment.AllowedProjectRef, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(jwksRef, Fr060IsolatedEnvironment.AllowedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"FR-075 disposable test mode needs Auth on the isolated project {Fr060IsolatedEnvironment.AllowedProjectRef}.");
        }

        return new Evaluation(true, true, string.Empty);
    }

    /// <summary>
    /// Startup gate. Does nothing when the flag is absent; otherwise the configuration must pass and the owner
    /// connection must reach the marked disposable database on loopback, or startup stops.
    /// </summary>
    public static void EnsureSafe(IConfiguration configuration, IHostEnvironment environment) =>
        EnsureSafe(configuration, environment, ReadFlag(), VerifyMarker);

    internal static void EnsureSafe(
        IConfiguration configuration,
        IHostEnvironment environment,
        string? flag,
        Action<string> verifyMarker)
    {
        var evaluation = Evaluate(configuration, environment, flag);
        if (!evaluation.Requested)
        {
            return;
        }

        if (!evaluation.Ready)
        {
            throw new InvalidOperationException(evaluation.FailureReason);
        }

        verifyMarker(configuration.GetConnectionString("DefaultConnection")!);
    }

    /// <summary>Opens the owner connection and requires the marker row, the database name and a loopback server.</summary>
    public static void VerifyMarker(string connectionString)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using (var identity = new NpgsqlCommand("SELECT current_database(), inet_server_addr()::text", connection))
        using (var reader = identity.ExecuteReader())
        {
            reader.Read();
            var database = reader.GetString(0);
            var address = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            if (!string.Equals(database, DatabaseName, StringComparison.Ordinal)
                || !(address.StartsWith("127.0.0.1", StringComparison.Ordinal) || address.StartsWith("::1", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("FR-075 disposable test mode reached a database that is not the local disposable one.");
            }
        }

        string? marker;
        try
        {
            using var command = new NpgsqlCommand(MarkerQuery, connection);
            marker = command.ExecuteScalar() as string;
        }
        catch (PostgresException)
        {
            marker = null;
        }

        if (!string.Equals(marker, MarkerValue, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("FR-075 disposable test mode: the database has no disposable-test marker; refusing to start.");
        }
    }

    internal static string? CheckConnection(string key, string? connectionString, string expectedLogin)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return $"ConnectionStrings:{key} is required in FR-075 disposable test mode.";
        }

        if (connectionString.Contains("supabase", StringComparison.OrdinalIgnoreCase)
            || connectionString.Contains(Fr060IsolatedEnvironment.AllowedProjectRef, StringComparison.OrdinalIgnoreCase)
            || Fr060IsolatedEnvironment.ContainsForbiddenSharedProject(connectionString))
        {
            return $"ConnectionStrings:{key} targets a Supabase project; FR-075 disposable test mode is local only.";
        }

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            return $"ConnectionStrings:{key} cannot be parsed.";
        }

        if (!LoopbackHosts.Contains(builder.Host ?? string.Empty, StringComparer.Ordinal))
        {
            return $"ConnectionStrings:{key} must use host 127.0.0.1 or ::1 in FR-075 disposable test mode.";
        }

        if (!string.Equals(builder.Database, DatabaseName, StringComparison.Ordinal))
        {
            return $"ConnectionStrings:{key} must use database {DatabaseName} in FR-075 disposable test mode.";
        }

        if (!string.Equals(builder.Username, expectedLogin, StringComparison.Ordinal))
        {
            return $"ConnectionStrings:{key} must use login {expectedLogin} in FR-075 disposable test mode.";
        }

        return null;
    }
}
