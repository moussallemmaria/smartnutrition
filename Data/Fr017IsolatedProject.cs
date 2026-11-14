using Npgsql;

namespace SmartNutrition.Data;

/// <summary>
/// FR-017 isolated database gate. Meal-swap schema/trigger work may run only against
/// the empty testing project. The shared SmartNutrition project is always refused.
/// </summary>
public static class Fr017IsolatedProject
{
    public const string AllowedProjectRef = "oyfkgluxjnflnppkjyb";
    public const string ForbiddenSharedProjectRef = "punnhqbwgvprdjrvtwpf";
    public const string EnvironmentName = "Fr017Isolated";
    public const string SetupArgument = "fr017-isolated-setup";
    public const string DefaultConnectionKey = "ConnectionStrings:DefaultConnection";
    public const string ApiRoleName = "smartnutrition_api";

    public sealed record Evaluation(
        bool Ready,
        string? ConnectionString,
        string ProjectRef,
        string Login,
        string FailureReason)
    {
        public static Evaluation Fail(string reason) =>
            new(false, null, string.Empty, string.Empty, reason);
    }

    public static bool IsSetupRequested(string[] args) =>
        args.Contains(SetupArgument, StringComparer.Ordinal);

    /// <summary>
    /// Parses host/username for the Supabase project ref without returning secrets.
    /// Pooler usernames look like postgres.&lt;project-ref&gt;.
    /// </summary>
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
            return null;
        }

        return null;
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

    public static Evaluation Evaluate(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return Evaluation.Fail(
                $"{DefaultConnectionKey} is missing. Copy appsettings.Fr017Isolated.example.json to "
                + "appsettings.Fr017Isolated.json and set the isolated project connection "
                + $"(project ref {AllowedProjectRef} only).");
        }

        string projectRef;
        string login;
        try
        {
            projectRef = TryReadProjectRef(connectionString) ?? string.Empty;
            login = TryReadLogin(connectionString) ?? string.Empty;
        }
        catch (Exception)
        {
            return Evaluation.Fail("The isolated DefaultConnection could not be parsed.");
        }

        if (string.Equals(projectRef, ForbiddenSharedProjectRef, StringComparison.OrdinalIgnoreCase)
            || connectionString.Contains(ForbiddenSharedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"Refusing shared SmartNutrition project {ForbiddenSharedProjectRef}. "
                + $"FR-017 database work must use {AllowedProjectRef} only.");
        }

        if (!string.Equals(projectRef, AllowedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return Evaluation.Fail(
                $"Connection project ref '{projectRef}' is not the FR-017 isolated project "
                + $"{AllowedProjectRef}.");
        }

        if (string.IsNullOrWhiteSpace(login))
        {
            return Evaluation.Fail("The isolated DefaultConnection has no username.");
        }

        return new Evaluation(true, connectionString, projectRef, login, string.Empty);
    }

    public static Evaluation Evaluate(IConfiguration configuration)
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("FR017_ISOLATED_DEFAULT_CONNECTION");
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return Evaluate(fromEnvironment);
        }

        return Evaluate(configuration.GetConnectionString("DefaultConnection"));
    }
}

