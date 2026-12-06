using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;

namespace SmartNutrition.Auth;

/// <summary>
/// Isolated OAuth lab gate. Auth targets project oyfkgluxjnflnppkijyb only.
/// The shared SmartNutrition Auth/DB project is always refused.
/// Default AuthOnly mode skips real database work and refuses migrate-database.
/// </summary>
public static class OAuthLabEnvironment
{
    public const string EnvironmentName = "OAuthLab";
    public const string AllowedAuthProjectRef = "oyfkgluxjnflnppkijyb";
    public const string ForbiddenSharedProjectRef = "punnhqbwgvprdjrvtwpf";
    public const string AuthOnlyConfigurationKey = "OAuthLab:AuthOnly";
    public const string DefaultConnectionKey = "ConnectionStrings:DefaultConnection";

    /// <summary>
    /// Non-routable placeholder so EF can register under AuthOnly without targeting
    /// any real Supabase project. Hosted workers that touch the DB are disabled.
    /// </summary>
    public const string AuthOnlyPlaceholderConnection =
        "Host=127.0.0.1;Port=1;Database=oauthlab_auth_only_unused;Username=oauthlab_unused;Password=unused";

    public sealed record Evaluation(
        bool Ready,
        string ConnectionString,
        bool AuthOnly,
        string AuthProjectRef,
        string FailureReason)
    {
        public static Evaluation Fail(string reason) =>
            new(false, string.Empty, false, string.Empty, reason);
    }

    public static bool IsActive(IHostEnvironment environment) =>
        environment.IsEnvironment(EnvironmentName);

    public static bool IsAuthOnly(IConfiguration configuration) =>
        configuration.GetValue(AuthOnlyConfigurationKey, defaultValue: true);

    public static bool ContainsForbiddenSharedProject(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Contains(ForbiddenSharedProjectRef, StringComparison.OrdinalIgnoreCase);

    public static string? TryReadProjectRefFromHttpsUrl(string? absoluteUrl)
    {
        if (string.IsNullOrWhiteSpace(absoluteUrl)
            || !Uri.TryCreate(absoluteUrl.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        var host = uri.Host.Trim().TrimEnd('.').ToLowerInvariant();
        if (host.EndsWith(".supabase.co", StringComparison.Ordinal))
        {
            var end = host.IndexOf('.', StringComparison.Ordinal);
            if (end > 0)
            {
                return host[..end];
            }
        }

        return null;
    }

    public static string? TryReadProjectRefFromConnectionString(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        if (string.Equals(
                connectionString.Trim(),
                AuthOnlyPlaceholderConnection,
                StringComparison.Ordinal))
        {
            return null;
        }

        var userMatch = Regex.Match(
            connectionString,
            @"(?i)(?:Username|User\s*Id)\s*=\s*([^;]+)");
        if (userMatch.Success)
        {
            var username = userMatch.Groups[1].Value.Trim();
            var dot = username.IndexOf('.', StringComparison.Ordinal);
            if (dot > 0 && dot < username.Length - 1)
            {
                return username[(dot + 1)..];
            }
        }

        var hostMatch = Regex.Match(
            connectionString,
            @"(?i)(?:Host|Server)\s*=\s*([^;]+)");
        if (!hostMatch.Success)
        {
            return null;
        }

        var host = hostMatch.Groups[1].Value.Trim().TrimEnd('.').ToLowerInvariant();
        if (host.StartsWith("db.", StringComparison.Ordinal))
        {
            var rest = host[3..];
            var end = rest.IndexOf('.', StringComparison.Ordinal);
            if (end > 0)
            {
                return rest[..end];
            }
        }

        if (host.EndsWith(".supabase.co", StringComparison.Ordinal))
        {
            var end = host.IndexOf('.', StringComparison.Ordinal);
            if (end > 0)
            {
                return host[..end];
            }
        }

        return null;
    }

    public static Evaluation Evaluate(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!IsActive(environment))
        {
            return Evaluation.Fail($"ASPNETCORE_ENVIRONMENT must be {EnvironmentName}.");
        }

        var authOnly = IsAuthOnly(configuration);
        var issuer = configuration[$"{SupabaseJwtSettings.SectionName}:Issuer"];
        var jwksUri = configuration[$"{SupabaseJwtSettings.SectionName}:Signing:JwksUri"];
        var connection = configuration.GetConnectionString("DefaultConnection");

        if (ContainsForbiddenSharedProject(issuer)
            || ContainsForbiddenSharedProject(jwksUri)
            || ContainsForbiddenSharedProject(connection))
        {
            return Evaluation.Fail(
                $"Refusing shared SmartNutrition project {ForbiddenSharedProjectRef}. "
                + $"OAuthLab Auth must use {AllowedAuthProjectRef} only.");
        }

        var issuerRef = TryReadProjectRefFromHttpsUrl(issuer);
        if (!string.Equals(issuerRef, AllowedAuthProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"{SupabaseJwtSettings.SectionName}:Issuer must target Auth project "
                + $"{AllowedAuthProjectRef} (got '{issuerRef ?? "(missing)"}'). "
                + "Copy appsettings.OAuthLab.example.json to appsettings.OAuthLab.json.");
        }

        var jwksRef = TryReadProjectRefFromHttpsUrl(jwksUri);
        if (!string.Equals(jwksRef, AllowedAuthProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"{SupabaseJwtSettings.SectionName}:Signing:JwksUri must target Auth project "
                + $"{AllowedAuthProjectRef}.");
        }

        if (string.IsNullOrWhiteSpace(connection))
        {
            if (!authOnly)
            {
                return Evaluation.Fail(
                    $"{DefaultConnectionKey} is required when OAuthLab:AuthOnly is false. "
                    + "For authentication-only testing keep AuthOnly true (default). "
                    + "Do not point OAuthLab at the shared project database.");
            }

            return new Evaluation(
                true,
                AuthOnlyPlaceholderConnection,
                AuthOnly: true,
                AllowedAuthProjectRef,
                string.Empty);
        }

        if (string.Equals(
                connection.Trim(),
                AuthOnlyPlaceholderConnection,
                StringComparison.Ordinal))
        {
            return new Evaluation(
                true,
                AuthOnlyPlaceholderConnection,
                AuthOnly: true,
                AllowedAuthProjectRef,
                string.Empty);
        }

        var dbRef = TryReadProjectRefFromConnectionString(connection);
        if (string.Equals(dbRef, ForbiddenSharedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"Refusing shared SmartNutrition database {ForbiddenSharedProjectRef}.");
        }

        if (!authOnly
            && !string.Equals(dbRef, AllowedAuthProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"When AuthOnly is false, {DefaultConnectionKey} must target lab project "
                + $"{AllowedAuthProjectRef} only (got '{dbRef ?? "(unparsed)"}'). "
                + "Application tables are not migrated by OAuthLab scaffolding.");
        }

        if (authOnly
            && dbRef is not null
            && !string.Equals(dbRef, AllowedAuthProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"OAuthLab AuthOnly connection must be empty, the AuthOnly placeholder, "
                + $"or lab project {AllowedAuthProjectRef} only.");
        }

        return new Evaluation(
            true,
            connection,
            authOnly,
            AllowedAuthProjectRef,
            string.Empty);
    }

    public static string ResolveConnectionString(
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var evaluation = Evaluate(configuration, environment);
        if (!evaluation.Ready)
        {
            throw new InvalidOperationException(evaluation.FailureReason);
        }

        return evaluation.ConnectionString;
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

    public static bool RefusesDatabaseMigrations(IHostEnvironment environment) =>
        IsActive(environment);
}
