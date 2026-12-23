using Microsoft.Extensions.Hosting;
using Npgsql;
using SmartNutrition.Data;

namespace SmartNutrition.Auth;

/// <summary>
/// FR-060 isolated demo gate. Auth and database must target oyfkgluxjnflnppkijyb only.
/// Shared project punnhqbwgvprdjrvtwpf is always refused. Not AuthOnly — UserConnection required.
/// All three database connections (DefaultConnection, UserConnection, TrustedConnection) must name the isolated
/// project; a missing or different project identity refuses startup. Failure messages name only the project ref and
/// login, never a password or a whole connection string.
/// Validates configuration strings without opening a database connection.
/// </summary>
public static class Fr060IsolatedEnvironment
{
    public const string EnvironmentName = "Fr060Isolated";
    public const string AllowedProjectRef = "oyfkgluxjnflnppkijyb";
    public const string ForbiddenSharedProjectRef = "punnhqbwgvprdjrvtwpf";
    public const string RestrictedApiLogin = "smartnutrition_api";
    public const string DefaultConnectionKey = "ConnectionStrings:DefaultConnection";
    public const string UserConnectionKey = "ConnectionStrings:UserConnection";
    public const string TrustedConnectionKey = "ConnectionStrings:TrustedConnection";

    private static readonly string[] PrivilegedLogins =
        ["postgres", "supabase_admin", "smartnutrition_trusted"];

    public sealed record Evaluation(
        bool Ready,
        string DefaultConnection,
        string UserConnection,
        string ProjectRef,
        string FailureReason)
    {
        public static Evaluation Fail(string reason) =>
            new(false, string.Empty, string.Empty, string.Empty, reason);
    }

    public static bool IsActive(IHostEnvironment environment) =>
        environment.IsEnvironment(EnvironmentName);

    public static bool ContainsForbiddenSharedProject(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Contains(ForbiddenSharedProjectRef, StringComparison.OrdinalIgnoreCase);

    public static Evaluation Evaluate(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!IsActive(environment))
        {
            return Evaluation.Fail($"ASPNETCORE_ENVIRONMENT must be {EnvironmentName}.");
        }

        var issuer = configuration[$"{SupabaseJwtSettings.SectionName}:Issuer"];
        var jwksUri = configuration[$"{SupabaseJwtSettings.SectionName}:Signing:JwksUri"];
        var publishableKey = configuration["Authentication:SupabaseAuth:PublishableKey"];
        var defaultConnection = configuration.GetConnectionString("DefaultConnection");
        var userConnection = configuration.GetConnectionString(NpgsqlUserDatabase.ConnectionStringName);
        var trustedConnection = configuration.GetConnectionString(NpgsqlTrustedDatabase.ConnectionStringName);

        foreach (var value in new[] { issuer, jwksUri, publishableKey, defaultConnection, userConnection, trustedConnection })
        {
            if (ContainsForbiddenSharedProject(value))
            {
                return Evaluation.Fail(
                    $"Refusing shared SmartNutrition project {ForbiddenSharedProjectRef}. "
                    + $"Fr060Isolated must use {AllowedProjectRef} only.");
            }
        }

        var issuerRef = OAuthLabEnvironment.TryReadProjectRefFromHttpsUrl(issuer);
        if (!string.Equals(issuerRef, AllowedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"{SupabaseJwtSettings.SectionName}:Issuer must target isolated project "
                + $"{AllowedProjectRef} (got '{issuerRef ?? "(missing)"}'). "
                + "Copy appsettings.Fr060Isolated.example.json to appsettings.Fr060Isolated.json.");
        }

        var jwksRef = OAuthLabEnvironment.TryReadProjectRefFromHttpsUrl(jwksUri);
        if (!string.Equals(jwksRef, AllowedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"{SupabaseJwtSettings.SectionName}:Signing:JwksUri must target isolated project "
                + $"{AllowedProjectRef} (got '{jwksRef ?? "(missing)"}').");
        }

        if (string.IsNullOrWhiteSpace(defaultConnection))
        {
            return Evaluation.Fail(
                $"{DefaultConnectionKey} is required for Fr060Isolated (EF registration). "
                + $"It must target {AllowedProjectRef} only. "
                + "Fill appsettings.Fr060Isolated.json locally; never use shared-project credentials.");
        }

        var defaultRef = TryReadProjectRef(defaultConnection);
        if (!string.Equals(defaultRef, AllowedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"{DefaultConnectionKey} must target isolated project {AllowedProjectRef} "
                + $"(got '{defaultRef ?? "(unparsed)"}').");
        }

        if (string.IsNullOrWhiteSpace(userConnection))
        {
            return Evaluation.Fail(
                $"{UserConnectionKey} is required for Fr060Isolated. "
                + $"Use login {RestrictedApiLogin}.{AllowedProjectRef} (restricted, no BYPASSRLS). "
                + "Fr060Isolated is not AuthOnly.");
        }

        var userRef = TryReadProjectRef(userConnection);
        if (!string.Equals(userRef, AllowedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"{UserConnectionKey} must target isolated project {AllowedProjectRef} "
                + $"(got '{userRef ?? "(unparsed)"}').");
        }

        var userLogin = TryReadLogin(userConnection);
        if (string.IsNullOrWhiteSpace(userLogin))
        {
            return Evaluation.Fail($"{UserConnectionKey} has no username.");
        }

        if (PrivilegedLogins.Contains(userLogin, StringComparer.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"{UserConnectionKey} must use restricted login {RestrictedApiLogin}, "
                + $"not privileged login '{userLogin}'.");
        }

        if (!string.Equals(userLogin, RestrictedApiLogin, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"{UserConnectionKey} must use login {RestrictedApiLogin} "
                + $"(got '{userLogin}').");
        }

        // Defense in depth: same rule NpgsqlUserDatabase applies (still no DB open).
        try
        {
            NpgsqlUserDatabase.EnsureRestrictedLogin(userLogin);
        }
        catch (InvalidOperationException exception)
        {
            return Evaluation.Fail(exception.Message);
        }

        // FR-077 live verification: the trusted backend connection (audited admin writes, background workers) is
        // checked the same way, so no connection can reach another project.
        if (string.IsNullOrWhiteSpace(trustedConnection))
        {
            return Evaluation.Fail(
                $"{TrustedConnectionKey} is required for Fr060Isolated. "
                + $"Use login {NpgsqlTrustedDatabase.RequiredLogin}.{AllowedProjectRef}.");
        }

        var trustedRef = TryReadProjectRef(trustedConnection);
        if (!string.Equals(trustedRef, AllowedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"{TrustedConnectionKey} must target isolated project {AllowedProjectRef} "
                + $"(got '{trustedRef ?? "(unparsed)"}').");
        }

        var trustedLogin = TryReadLogin(trustedConnection);
        if (!string.Equals(trustedLogin, NpgsqlTrustedDatabase.RequiredLogin, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"{TrustedConnectionKey} must use login {NpgsqlTrustedDatabase.RequiredLogin} "
                + $"(got '{(string.IsNullOrWhiteSpace(trustedLogin) ? "(missing)" : trustedLogin)}').");
        }

        return new Evaluation(
            true,
            defaultConnection,
            userConnection,
            AllowedProjectRef,
            string.Empty);
    }

    public static string ResolveDefaultConnection(
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var evaluation = Evaluate(configuration, environment);
        if (!evaluation.Ready)
        {
            throw new InvalidOperationException(evaluation.FailureReason);
        }

        return evaluation.DefaultConnection;
    }

    public static void EnsureSafe(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!IsActive(environment))
        {
            return;
        }

        var evaluation = Evaluate(configuration, environment);
        if (!evaluation.Ready)
        {
            throw new InvalidOperationException(evaluation.FailureReason);
        }
    }

    public static string? TryReadProjectRef(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            var username = builder.Username ?? string.Empty;
            var dot = username.IndexOf('.', StringComparison.Ordinal);
            if (dot > 0 && dot < username.Length - 1)
            {
                return username[(dot + 1)..];
            }

            var host = builder.Host ?? string.Empty;
            if (host.StartsWith("db.", StringComparison.OrdinalIgnoreCase))
            {
                var rest = host[3..];
                var end = rest.IndexOf('.', StringComparison.Ordinal);
                if (end > 0)
                {
                    return rest[..end];
                }
            }

            if (host.EndsWith(".supabase.co", StringComparison.OrdinalIgnoreCase))
            {
                var end = host.IndexOf('.', StringComparison.Ordinal);
                if (end > 0)
                {
                    return host[..end];
                }
            }
        }
        catch (ArgumentException)
        {
            return OAuthLabEnvironment.TryReadProjectRefFromConnectionString(connectionString);
        }

        return OAuthLabEnvironment.TryReadProjectRefFromConnectionString(connectionString);
    }

    public static string? TryReadLogin(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        try
        {
            var username = new NpgsqlConnectionStringBuilder(connectionString).Username ?? string.Empty;
            var dot = username.IndexOf('.', StringComparison.Ordinal);
            return dot > 0 ? username[..dot] : username;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
