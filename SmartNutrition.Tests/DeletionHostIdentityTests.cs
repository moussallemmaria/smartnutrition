using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

public class DeletionHostIdentityTests
{
    private const string IsolatedHost = "abcd1234.supabase.co";

    [Fact]
    public void Disabled_processing_skips_host_checks()
    {
        var result = DeletionHostIdentity.Evaluate(
            permanentProcessingEnabled: false,
            environmentName: "Development",
            isolatedProjectHost: null,
            connectionString: "Host=shared.example;Database=x",
            jwtIssuer: "https://shared.example/auth/v1",
            privilegedProjectUrl: null);

        Assert.True(result.Succeeded);
        Assert.True(result.SkippedBecauseDisabled);
    }

    [Fact]
    public void Enabled_processing_requires_DeletionIsolated_environment()
    {
        var result = Evaluate(enabled: true, environment: "Development");

        Assert.False(result.Succeeded);
        Assert.Contains("DeletionIsolated", result.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Enabled_processing_requires_matching_hosts()
    {
        var ok = Evaluate(enabled: true, environment: DeletionHostIdentity.IsolatedEnvironmentName);
        Assert.True(ok.Succeeded);

        var mismatch = Evaluate(
            enabled: true,
            environment: DeletionHostIdentity.IsolatedEnvironmentName,
            connectionHost: "other.supabase.co");
        Assert.False(mismatch.Succeeded);
        Assert.Contains("do not all match", mismatch.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Placeholder_isolated_host_is_rejected()
    {
        var result = DeletionHostIdentity.Evaluate(
            true,
            DeletionHostIdentity.IsolatedEnvironmentName,
            "<ISOLATED-PROJECT-REF>.supabase.co",
            $"Host={IsolatedHost};Database=postgres",
            $"https://{IsolatedHost}/auth/v1",
            $"https://{IsolatedHost}");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public void EnsureSafeToEnable_throws_when_enabled_outside_isolated_hosts()
    {
        var configuration = BuildConfiguration(
            permanentProcessingEnabled: true,
            isolatedHost: IsolatedHost,
            connectionHost: "shared-project.supabase.co",
            projectHost: IsolatedHost);
        var environment = new FakeHostEnvironment("DeletionIsolated");

        var error = Assert.Throws<InvalidOperationException>(() =>
            DeletionHostIdentity.EnsureSafeToEnable(configuration, environment));
        Assert.Contains("do not all match", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Configuration_gate_stays_off_in_Development_even_when_flag_is_true()
    {
        var configuration = BuildConfiguration(
            permanentProcessingEnabled: true,
            isolatedHost: IsolatedHost,
            connectionHost: IsolatedHost,
            projectHost: IsolatedHost);
        var gate = new ConfigurationDeletionProcessingGate(
            Options.Create(new DeletionProcessingOptions
            {
                PermanentProcessingEnabled = true,
                IsolatedProjectHost = IsolatedHost
            }),
            configuration,
            new FakeHostEnvironment("Development"));

        Assert.False(gate.PermanentProcessingEnabled);
    }

    [Fact]
    public void Configuration_gate_enables_only_when_isolated_identity_matches()
    {
        var configuration = BuildConfiguration(
            permanentProcessingEnabled: true,
            isolatedHost: IsolatedHost,
            connectionHost: IsolatedHost,
            projectHost: IsolatedHost);
        var gate = new ConfigurationDeletionProcessingGate(
            Options.Create(new DeletionProcessingOptions
            {
                PermanentProcessingEnabled = true,
                IsolatedProjectHost = IsolatedHost
            }),
            configuration,
            new FakeHostEnvironment(DeletionHostIdentity.IsolatedEnvironmentName));

        Assert.True(gate.PermanentProcessingEnabled);
    }

    [Fact]
    public void Configuration_gate_remains_off_when_flag_is_false()
    {
        var configuration = BuildConfiguration(
            permanentProcessingEnabled: false,
            isolatedHost: IsolatedHost,
            connectionHost: IsolatedHost,
            projectHost: IsolatedHost);
        var gate = new ConfigurationDeletionProcessingGate(
            Options.Create(new DeletionProcessingOptions
            {
                PermanentProcessingEnabled = false,
                IsolatedProjectHost = IsolatedHost
            }),
            configuration,
            new FakeHostEnvironment(DeletionHostIdentity.IsolatedEnvironmentName));

        Assert.False(gate.PermanentProcessingEnabled);
    }

    private static DeletionHostIdentityResult Evaluate(
        bool enabled,
        string environment,
        string? connectionHost = IsolatedHost,
        string? projectHost = IsolatedHost) =>
        DeletionHostIdentity.Evaluate(
            enabled,
            environment,
            IsolatedHost,
            $"Host={connectionHost};Port=5432;Database=postgres;Username=postgres;Password=test",
            $"https://{projectHost}/auth/v1",
            $"https://{projectHost}");

    private static IConfiguration BuildConfiguration(
        bool permanentProcessingEnabled,
        string isolatedHost,
        string connectionHost,
        string projectHost) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Deletion:PermanentProcessingEnabled"] = permanentProcessingEnabled ? "true" : "false",
                ["Deletion:IsolatedProjectHost"] = isolatedHost,
                ["Deletion:Privileged:ProjectUrl"] = $"https://{projectHost}",
                ["ConnectionStrings:DefaultConnection"] =
                    $"Host={connectionHost};Port=5432;Database=postgres;Username=postgres;Password=test",
                ["Authentication:SupabaseJwt:Issuer"] = $"https://{projectHost}/auth/v1"
            })
            .Build();

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public FakeHostEnvironment(string name) => EnvironmentName = name;
        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
