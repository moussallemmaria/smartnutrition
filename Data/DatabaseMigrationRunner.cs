using Microsoft.EntityFrameworkCore;

namespace SmartNutrition.Data;

// Explicit runtime command. It is not used by the EF design-time factory.
// Program.cs returns before the web application starts when this argument
// is present. MigrateAsync applies only migrations that are not already recorded.
public static class DatabaseMigrationRunner
{
    public const string Argument = "migrate-database";
    // FR-010 adds MealDietaryPreferences, MealCuisines, and the starter meal catalog.
    // Apply Scripts/ApplyMealCatalogLinksRls.sql afterwards. Do not apply to shared
    // Supabase until approved.
    public const string TargetMigration = "20261114105432_AddMealCatalogSeed";

    public static bool IsRequested(string[] args) =>
        args.Contains(Argument, StringComparer.Ordinal);

    public static async Task ApplyPendingAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "The database connection string 'DefaultConnection' is missing.");
        }

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var context = new ApplicationDbContext(options);
        await context.Database.MigrateAsync(TargetMigration, cancellationToken);
    }

    public static string DescribeFailure(Exception exception)
    {
        var sqlState = exception.GetType().GetProperty("SqlState")?.GetValue(exception) as string;
        var messageText = exception.GetType().GetProperty("MessageText")?.GetValue(exception) as string;
        if (!string.IsNullOrWhiteSpace(sqlState) && !string.IsNullOrWhiteSpace(messageText))
        {
            return sqlState + ": " + messageText;
        }

        if (ContainsConnectionMaterial(exception.Message))
        {
            return exception.GetType().Name;
        }

        return exception.GetType().Name + ": " + exception.Message;
    }

    private static bool ContainsConnectionMaterial(string message) =>
        message.Contains("Password=", StringComparison.OrdinalIgnoreCase)
        || message.Contains("Pwd=", StringComparison.OrdinalIgnoreCase)
        || message.Contains("Username=", StringComparison.OrdinalIgnoreCase)
        || message.Contains("User ID=", StringComparison.OrdinalIgnoreCase)
        || message.Contains("Host=", StringComparison.OrdinalIgnoreCase);
}
