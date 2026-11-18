using SmartNutrition.Data;

namespace SmartNutrition.Restaurants;

/// <summary>
/// Database safety gate for restaurant catalog imports. The shared production
/// Supabase project is always refused.
/// </summary>
public static class RestaurantCatalogImportGuard
{
    public const string ForbiddenSharedProjectRef = Fr017IsolatedProject.ForbiddenSharedProjectRef;

    public sealed record Decision(bool Allowed, string ProjectRef, string Reason);

    public static Decision Evaluate(string? connectionString, bool allowDatabaseImport)
    {
        if (!allowDatabaseImport)
        {
            return new Decision(
                false,
                string.Empty,
                "Database import is disabled. Enable RestaurantCatalog:AllowDatabaseImport only on a local or genuinely isolated development database.");
        }

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return new Decision(false, string.Empty, "DefaultConnection is missing.");
        }

        var projectRef = Fr017IsolatedProject.TryReadProjectRef(connectionString) ?? string.Empty;
        if (string.Equals(projectRef, ForbiddenSharedProjectRef, StringComparison.OrdinalIgnoreCase))
        {
            return new Decision(
                false,
                projectRef,
                $"Refusing restaurant catalog import: connection targets shared production project '{ForbiddenSharedProjectRef}'.");
        }

        var host = TryReadHost(connectionString);
        if (host is null)
        {
            return new Decision(false, projectRef, "Could not parse database host from DefaultConnection.");
        }

        var local = host is "localhost" or "127.0.0.1" || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
        if (!local && string.IsNullOrWhiteSpace(projectRef))
        {
            return new Decision(
                false,
                projectRef,
                $"Refusing restaurant catalog import: host '{host}' is not local and project ref could not be confirmed as isolated.");
        }

        if (!local && !string.IsNullOrWhiteSpace(projectRef))
        {
            return new Decision(
                false,
                projectRef,
                $"Refusing restaurant catalog import: remote Supabase project '{projectRef}' is not an approved isolated development target. Use a local Postgres database or keep UseFileSnapshot=true.");
        }

        return new Decision(true, projectRef, "Import allowed for local development database.");
    }

    private static string? TryReadHost(string connectionString)
    {
        try
        {
            return new Npgsql.NpgsqlConnectionStringBuilder(connectionString).Host;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
