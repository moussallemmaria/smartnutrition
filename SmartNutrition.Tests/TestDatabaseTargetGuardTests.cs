using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// The central test database guard. No test here can reach Supabase: every runtime connection targets 127.0.0.1
/// port 1, where nothing listens, so a guard failure would only produce a refused local connection.
/// </summary>
public sealed class TestDatabaseTargetGuardTests
{
    private const string Production = TestDatabaseTargetGuard.ForbiddenProjectRef;
    private const string Isolated = TestDatabaseTargetGuard.IsolatedProjectRef;
    private const string FakePassword = "not-a-real-password";

    // Production-shaped but harmless: loopback port 1 with the production tenant in the login.
    private static readonly string ProductionLoopback =
        $"Host=127.0.0.1;Port=1;Database=postgres;Username=postgres.{Production};Password={FakePassword};Timeout=2;Pooling=false";

    [Fact]
    public void Guard_is_installed_for_the_whole_test_assembly_by_a_module_initializer()
    {
        Assert.True(TestDatabaseTargetGuard.Installed);
        var method = typeof(TestDatabaseTargetGuard).GetMethod("Install", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        Assert.NotNull(method.GetCustomAttributes(typeof(System.Runtime.CompilerServices.ModuleInitializerAttribute), false).SingleOrDefault());
    }

    [Theory]
    [InlineData("Host=aws-0-eu-central-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.punnhqbwgvprdjrvtwpf;Password=not-a-real-password")]
    [InlineData("Host=aws-0-eu-central-1.pooler.supabase.com;Port=6543;Database=postgres;Username=smartnutrition_trusted.punnhqbwgvprdjrvtwpf;Password=not-a-real-password")]
    [InlineData("Host=db.punnhqbwgvprdjrvtwpf.supabase.co;Port=5432;Database=postgres;Username=postgres;Password=not-a-real-password")]
    [InlineData("Host=127.0.0.1;Port=1;Database=postgres;Username=postgres;Application Name=punnhqbwgvprdjrvtwpf")]
    [InlineData("Host=127.0.0.1;Port=1;Database=postgres;Username=postgres.PUNNHQBWGVPRDJRVTWPF")]
    public void Production_connection_strings_are_rejected_without_revealing_secrets(string connectionString)
    {
        var refused = Assert.Throws<UnsafeTestDatabaseTargetException>(() => TestDatabaseTargetGuard.Validate(connectionString, "User Secrets ConnectionStrings:DefaultConnection"));

        Assert.Contains("shared/production Supabase project", refused.Message, StringComparison.Ordinal);
        Assert.Contains("No connection was opened", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(FakePassword, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Host=aws-0-eu-central-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.oyfkgluxjnflnppkijyb;Password=not-a-real-password")]
    [InlineData("Host=aws-0-eu-central-1.pooler.supabase.com;Port=6543;Database=postgres;Username=smartnutrition_trusted.oyfkgluxjnflnppkijyb;Password=not-a-real-password")]
    [InlineData("Host=db.oyfkgluxjnflnppkijyb.supabase.co;Port=5432;Database=postgres;Username=postgres;Password=not-a-real-password")]
    [InlineData("Host=127.0.0.1;Port=55432;Database=fr077p8e_disposable;Username=supabase_admin;Pooling=false")]
    [InlineData("Host=localhost;Port=55432;Database=postgres;Username=smartnutrition_trusted")]
    public void Isolated_project_and_loopback_connection_strings_are_accepted_unchanged(string connectionString)
    {
        Assert.Equal(connectionString, TestDatabaseTargetGuard.Validate(connectionString, "test"));
    }

    [Theory]
    [InlineData("Host=aws-0-eu-central-1.pooler.supabase.com;Database=postgres;Username=postgres.someotherproject00;Password=x")]
    [InlineData("Host=db.someotherproject00.supabase.co;Database=postgres;Username=postgres;Password=x")]
    [InlineData("Host=aws-0-eu-central-1.pooler.supabase.com;Database=postgres;Username=postgres;Password=x")]
    [InlineData("Host=db.example.com;Database=postgres;Username=postgres;Password=x")]
    [InlineData("Host=127.0.0.1,db.example.com;Database=postgres;Username=postgres")]
    [InlineData("")]
    public void Other_supabase_projects_unknown_hosts_and_missing_strings_are_rejected(string connectionString)
    {
        Assert.Throws<UnsafeTestDatabaseTargetException>(() => TestDatabaseTargetGuard.Validate(connectionString, "test"));
    }

    [Fact]
    public async Task Npgsql_connection_to_production_is_refused_before_any_socket_is_opened()
    {
        await using var connection = new NpgsqlConnection(ProductionLoopback);

        // Without the guard this would be a refused local socket (NpgsqlException / SocketException).
        var refused = await Assert.ThrowsAsync<UnsafeTestDatabaseTargetException>(() => connection.OpenAsync());
        Assert.Contains("shared/production Supabase project", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(FakePassword, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Application_data_sources_and_ef_core_connections_to_production_are_refused_centrally()
    {
        // The API's restricted user database does not refuse the shared project itself (production uses it): the
        // guard refuses it while the data source is built, before any connection exists.
        var user = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{NpgsqlUserDatabase.ConnectionStringName}"] =
                $"Host=127.0.0.1;Port=1;Database=postgres;Username=smartnutrition_api.{Production};Password={FakePassword}",
        }).Build();
        var refused = Assert.Throws<UnsafeTestDatabaseTargetException>(() => new NpgsqlUserDatabase(user));
        Assert.DoesNotContain(FakePassword, refused.Message, StringComparison.Ordinal);

        // A remote host other than the isolated project is refused the same way.
        var other = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{NpgsqlTrustedDatabase.ConnectionStringName}"] =
                "Host=aws-0-eu-central-1.pooler.supabase.com;Database=postgres;Username=smartnutrition_trusted.someotherproject00;Password=x",
        }).Build();
        Assert.Throws<UnsafeTestDatabaseTargetException>(() => new NpgsqlTrustedDatabase(other));

        await using var db = new ApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(ProductionLoopback).Options);
        await Assert.ThrowsAsync<UnsafeTestDatabaseTargetException>(() => db.Database.OpenConnectionAsync());
    }

    [Fact]
    public void Application_data_sources_are_validated_and_isolated_ones_are_built()
    {
        Assert.NotNull(NpgsqlDataSourceGuard.Validate);
        var isolated = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{NpgsqlTrustedDatabase.ConnectionStringName}"] =
                $"Host=127.0.0.1;Port=1;Database=postgres;Username=smartnutrition_trusted.{Isolated}",
        }).Build();
        var trusted = new NpgsqlTrustedDatabase(isolated);
        Assert.True(trusted.IsConfigured);

        // Every data source the application builds goes through the guard.
        var root = Path.GetDirectoryName(Path.GetDirectoryName(FindFile("TestDatabaseTargetGuard.cs")))!;
        var raw = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !path.EndsWith("NpgsqlDataSourceGuard.cs", StringComparison.Ordinal)
                           && !path.EndsWith("TestDatabaseTargetGuardTests.cs", StringComparison.Ordinal))
            .Where(path => Regex.IsMatch(File.ReadAllText(path), @"NpgsqlDataSource\.Create\(|new NpgsqlDataSourceBuilder\(|new NpgsqlSlimDataSourceBuilder\("))
            .Select(path => Path.GetRelativePath(root, path))
            .ToList();
        Assert.Empty(raw);
    }

    [Theory]
    [InlineData("Host=127.0.0.1;Port=1;Database=postgres;Username=postgres;Timeout=2;Pooling=false")]
    [InlineData("Host=127.0.0.1;Port=1;Database=postgres;Username=smartnutrition_trusted.oyfkgluxjnflnppkijyb;Timeout=2;Pooling=false")]
    public async Task Permitted_targets_pass_the_guard_and_reach_the_network_layer(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);

        // The guard lets it through; the only failure is the refused loopback port.
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => connection.OpenAsync());
        Assert.IsNotType<UnsafeTestDatabaseTargetException>(failure);
        Assert.True(failure is NpgsqlException or SocketException, failure.GetType().FullName);
    }

    [Fact]
    public void Environment_variables_naming_production_are_removed_from_the_test_process()
    {
        const string name = "SMARTNUTRITION_GUARD_TEST_CONNECTION";
        const string kept = "SMARTNUTRITION_GUARD_TEST_ISOLATED";
        try
        {
            Environment.SetEnvironmentVariable(name, $"Host=127.0.0.1;Username=postgres.{Production}");
            Environment.SetEnvironmentVariable(kept, $"Host=127.0.0.1;Username=postgres.{Isolated}");

            TestDatabaseTargetGuard.ScrubEnvironment();

            Assert.Null(Environment.GetEnvironmentVariable(name));
            Assert.Contains(name, TestDatabaseTargetGuard.ScrubbedEnvironmentVariables);
            Assert.NotNull(Environment.GetEnvironmentVariable(kept));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
            Environment.SetEnvironmentVariable(kept, null);
        }
    }

    [Fact]
    public void Every_test_that_reads_user_secrets_or_settings_and_opens_connections_validates_the_target()
    {
        var folder = Path.GetDirectoryName(FindFile("TestDatabaseTargetGuard.cs"))!;
        var offenders = Directory.GetFiles(folder, "*.cs")
            .Where(path => !path.EndsWith("TestDatabaseTargetGuard.cs", StringComparison.Ordinal)
                           && !path.EndsWith("TestDatabaseTargetGuardTests.cs", StringComparison.Ordinal))
            .Select(path => (path, text: File.ReadAllText(path)))
            .Where(file => (file.text.Contains("AddUserSecrets", StringComparison.Ordinal)
                            || file.text.Contains("appsettings.Fr060Isolated.json", StringComparison.Ordinal))
                           && (file.text.Contains("new NpgsqlConnection(", StringComparison.Ordinal)
                               || file.text.Contains("NpgsqlDatabase(", StringComparison.Ordinal)
                               || file.text.Contains("TryConnectionString(", StringComparison.Ordinal))
                           && !file.text.Contains("TestDatabaseTargetGuard.Validate(", StringComparison.Ordinal))
            .Select(file => Path.GetFileName(file.path))
            .ToList();

        Assert.Empty(offenders);
    }

    private static string FindFile(string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "SmartNutrition.Tests", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(fileName);
    }
}
