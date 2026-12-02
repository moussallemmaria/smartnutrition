using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

public class DatabaseMigrationRunnerTests
{
    [Fact]
    public void Current_model_matches_the_migration_snapshot()
    {
        Assert.Empty(ModelDifference.Describe());
    }

    [Fact]
    public void Free_monthly_usage_limit_migration_is_discoverable_and_ordered()
    {
        // Offline discovery only — does not open a database connection.
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(
                "Host=127.0.0.1;Port=1;Database=ef_design_time_offline;Username=ef;Password=offline",
                npgsql => npgsql.SetPostgresVersion(14, 0))
            .Options;

        using var context = new ApplicationDbContext(options);
        var migrations = context.Database.GetMigrations().ToList();

        const string mealCatalog = "20261114105432_AddMealCatalogSeed";
        const string freeMonthlyLimits = "20261201170000_SetFreeMonthlyAiAndFoodPhotoLimits";

        Assert.Contains(mealCatalog, migrations);
        Assert.Contains(freeMonthlyLimits, migrations);
        Assert.True(
            migrations.IndexOf(freeMonthlyLimits) > migrations.IndexOf(mealCatalog),
            "SetFreeMonthlyAiAndFoodPhotoLimits must follow AddMealCatalogSeed.");
        Assert.Equal(mealCatalog, DatabaseMigrationRunner.TargetMigration);
    }

    [Fact]
    public void Migrate_command_is_explicit()
    {
        Assert.True(DatabaseMigrationRunner.IsRequested(["migrate-database"]));
        Assert.False(DatabaseMigrationRunner.IsRequested([]));
        Assert.False(DatabaseMigrationRunner.IsRequested(["--migrate"]));
    }

    [Fact]
    public async Task Missing_connection_string_fails_before_a_database_call()
    {
        var configuration = new ConfigurationBuilder().Build();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DatabaseMigrationRunner.ApplyPendingAsync(configuration));

        Assert.Equal(
            "The database connection string 'DefaultConnection' is missing.",
            exception.Message);
    }

    [Fact]
    public void Failure_text_omits_connection_material()
    {
        var described = DatabaseMigrationRunner.DescribeFailure(
            new InvalidOperationException("Host=db.example;Password=not-a-real-secret;Username=ef"));

        Assert.Equal(nameof(InvalidOperationException), described);
        Assert.DoesNotContain("not-a-real-secret", described, StringComparison.Ordinal);
        Assert.DoesNotContain("Host=", described, StringComparison.Ordinal);
    }

    [Fact]
    public void Server_error_text_is_kept_without_a_connection_string()
    {
        var described = DatabaseMigrationRunner.DescribeFailure(
            new PostgresFailure("23514", "new row violates check constraint \"CK_Users_Role\""));

        Assert.Equal(
            "23514: new row violates check constraint \"CK_Users_Role\"",
            described);
    }

    private sealed class PostgresFailure : Exception
    {
        public PostgresFailure(string sqlState, string messageText)
        {
            SqlState = sqlState;
            MessageText = messageText;
        }

        public string SqlState { get; }
        public string MessageText { get; }
    }
}
