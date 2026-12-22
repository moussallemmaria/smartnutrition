using Npgsql;

namespace SmartNutrition.Data;

/// <summary>
/// Test-safety hook for the data sources the application builds. The API never sets <see cref="Validate"/>, so it has
/// no effect there. The test assembly's module initializer (SmartNutrition.Tests/TestDatabaseTargetGuard.cs) sets it,
/// so every data source built during a test run is validated before it can open any connection: the shared/production
/// project is refused before any SQL runs.
/// </summary>
internal static class NpgsqlDataSourceGuard
{
    internal static Action<NpgsqlConnectionStringBuilder>? Validate { get; set; }

    internal static NpgsqlDataSource Create(NpgsqlConnectionStringBuilder builder)
    {
        Validate?.Invoke(builder);
        return NpgsqlDataSource.Create(builder);
    }
}
