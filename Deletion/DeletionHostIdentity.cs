using System.Text.RegularExpressions;
using SmartNutrition.Assessments;

namespace SmartNutrition.Deletion;

// Ensures permanent processing cannot run against a mismatched or shared host.
// When PermanentProcessingEnabled is false, identity checks are skipped.
public static class DeletionHostIdentity
{
    public const string IsolatedEnvironmentName = "DeletionIsolated";

    public static string? TryConnectionHost(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        var match = Regex.Match(
            connectionString,
            @"(?i)(?:Host|Server)\s*=\s*([^;]+)");
        return match.Success ? NormalizeHost(match.Groups[1].Value) : null;
    }

    public static string? TryHttpsHost(string? absoluteUrl)
    {
        return SupabaseProjectUrl.TryHttpsProjectRoot(absoluteUrl, out var url)
            ? NormalizeHost(url.Host)
            : null;
    }

    public static string? NormalizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        return host.Trim().TrimEnd('.').ToLowerInvariant();
    }

    public static DeletionHostIdentityResult Evaluate(
        bool permanentProcessingEnabled,
        string? environmentName,
        string? isolatedProjectHost,
        string? connectionString,
        string? jwtIssuer,
        string? privilegedProjectUrl)
    {
        if (!permanentProcessingEnabled)
        {
            return DeletionHostIdentityResult.Ok(skippedBecauseDisabled: true);
        }

        if (!string.Equals(environmentName, IsolatedEnvironmentName, StringComparison.Ordinal))
        {
            return DeletionHostIdentityResult.Fail(
                "Permanent processing requires ASPNETCORE_ENVIRONMENT=DeletionIsolated.");
        }

        var expected = NormalizeHost(isolatedProjectHost);
        if (expected is null)
        {
            return DeletionHostIdentityResult.Fail(
                "Deletion:IsolatedProjectHost must be set to the isolated Supabase project host.");
        }

        if (expected.Contains("<", StringComparison.Ordinal)
            || expected.Contains("isolated-project-ref", StringComparison.OrdinalIgnoreCase)
            || expected is "localhost" or "127.0.0.1")
        {
            return DeletionHostIdentityResult.Fail(
                "Deletion:IsolatedProjectHost is not a concrete isolated project host.");
        }

        var dbHost = TryConnectionHost(connectionString);
        var issuerHost = TryHttpsHost(jwtIssuer);
        var projectHost = TryHttpsHost(privilegedProjectUrl) ?? issuerHost;

        if (dbHost is null)
        {
            return DeletionHostIdentityResult.Fail(
                "ConnectionStrings:DefaultConnection host could not be resolved for isolation checks.");
        }

        if (issuerHost is null)
        {
            return DeletionHostIdentityResult.Fail(
                "Authentication:SupabaseJwt:Issuer host could not be resolved for isolation checks.");
        }

        if (projectHost is null)
        {
            return DeletionHostIdentityResult.Fail(
                "Deletion:Privileged:ProjectUrl (or JWT issuer) host could not be resolved for isolation checks.");
        }

        if (!HostsEqual(expected, dbHost)
            || !HostsEqual(expected, issuerHost)
            || !HostsEqual(expected, projectHost))
        {
            return DeletionHostIdentityResult.Fail(
                "Permanent processing is blocked because database, JWT issuer, and project hosts do not all match Deletion:IsolatedProjectHost.");
        }

        return DeletionHostIdentityResult.Ok(skippedBecauseDisabled: false);
    }

    public static void EnsureSafeToEnable(IConfiguration configuration, IHostEnvironment environment)
    {
        var enabled = configuration.GetValue("Deletion:PermanentProcessingEnabled", false);
        var result = Evaluate(
            enabled,
            environment.EnvironmentName,
            configuration["Deletion:IsolatedProjectHost"],
            configuration.GetConnectionString("DefaultConnection"),
            configuration["Authentication:SupabaseJwt:Issuer"],
            configuration["Deletion:Privileged:ProjectUrl"]);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(result.FailureReason);
        }
    }

    private static bool HostsEqual(string left, string right) =>
        string.Equals(left, right, StringComparison.Ordinal);
}

public sealed class DeletionHostIdentityResult
{
    private DeletionHostIdentityResult(bool succeeded, bool skippedBecauseDisabled, string? failureReason)
    {
        Succeeded = succeeded;
        SkippedBecauseDisabled = skippedBecauseDisabled;
        FailureReason = failureReason;
    }

    public bool Succeeded { get; }
    public bool SkippedBecauseDisabled { get; }
    public string? FailureReason { get; }

    public static DeletionHostIdentityResult Ok(bool skippedBecauseDisabled) =>
        new(true, skippedBecauseDisabled, null);

    public static DeletionHostIdentityResult Fail(string reason) =>
        new(false, false, reason);
}
