using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using SmartNutrition.Auth;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-075 disposable billing test mode: opt-in, Development only, marked local database only, fails closed.</summary>
public class Fr075DisposableTestModeTests
{
    private const string Flag = Fr075DisposableTestMode.FlagValue;
    private const string Issuer = "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1";
    private const string Jwks = "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/.well-known/jwks.json";
    private const string LocalOwner = "Host=127.0.0.1;Port=55432;Database=smartnutrition_fr075_disposable;Username=postgres";
    private const string LocalTrusted = "Host=127.0.0.1;Port=55432;Database=smartnutrition_fr075_disposable;Username=smartnutrition_trusted";
    private const string LocalUser = "Host=127.0.0.1;Port=55432;Database=smartnutrition_fr075_disposable;Username=smartnutrition_api";
    private const string IsolatedOwner =
        "Host=aws-0-example.pooler.supabase.com;Username=postgres.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require";
    private const string IsolatedUser =
        "Host=aws-0-example.pooler.supabase.com;Username=smartnutrition_api.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require";
    private const string SharedOwner =
        "Host=aws-0-example.pooler.supabase.com;Username=postgres.punnhqbwgvprdjrvtwpf;Password=x;Database=postgres;SSL Mode=Require";

    [Fact]
    public void Off_by_default_and_not_enabled_by_configuration_files()
    {
        var values = LocalValues();
        values[Fr075DisposableTestMode.FlagVariable] = Flag; // a configuration key is not the process flag
        var result = Fr075DisposableTestMode.Evaluate(Configuration(values), Host("Development"), flag: null);
        Assert.False(result.Requested);
        Assert.False(result.Ready);
        Assert.Null(Environment.GetEnvironmentVariable(Fr075DisposableTestMode.FlagVariable));

        var called = false;
        Fr075DisposableTestMode.EnsureSafe(Configuration(values), Host("Development"), null, _ => called = true);
        Assert.False(called);
    }

    [Fact]
    public void Works_only_for_the_explicitly_identified_local_disposable_database()
    {
        var result = Fr075DisposableTestMode.Evaluate(Configuration(LocalValues()), Host("Development"), Flag);
        Assert.True(result.Requested);
        Assert.True(result.Ready, result.FailureReason);

        string? checkedConnection = null;
        Fr075DisposableTestMode.EnsureSafe(Configuration(LocalValues()), Host("Development"), Flag, cs => checkedConnection = cs);
        Assert.Equal(LocalOwner, checkedConnection);

        var ipv6 = LocalValues();
        foreach (var key in new[] { "DefaultConnection", "TrustedConnection", "UserConnection" })
        {
            ipv6["ConnectionStrings:" + key] = ipv6["ConnectionStrings:" + key]!.Replace("127.0.0.1", "::1", StringComparison.Ordinal);
        }

        Assert.True(Fr075DisposableTestMode.Evaluate(Configuration(ipv6), Host("Development"), Flag).Ready);
    }

    [Fact]
    public void A_missing_or_wrong_marker_stops_startup()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Fr075DisposableTestMode.EnsureSafe(
            Configuration(LocalValues()), Host("Development"), Flag,
            _ => throw new InvalidOperationException("FR-075 disposable test mode: the database has no disposable-test marker; refusing to start.")));
        Assert.Contains("marker", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Fr060Isolated")]
    [InlineData("development")]
    public void Refused_outside_Development(string environment)
    {
        var result = Fr075DisposableTestMode.Evaluate(Configuration(LocalValues()), Host(environment), Flag);
        Assert.True(result.Requested);
        Assert.False(result.Ready);
        Assert.Throws<InvalidOperationException>(() =>
            Fr075DisposableTestMode.EnsureSafe(Configuration(LocalValues()), Host(environment), Flag, _ => { }));
    }

    [Theory]
    [InlineData("10.0.0.5")]
    [InlineData("localhost")]
    [InlineData("db.example.com")]
    [InlineData("127.0.0.1,10.0.0.5")]
    public void Refused_for_a_remote_or_ambiguous_host(string host)
    {
        var values = LocalValues();
        values["ConnectionStrings:TrustedConnection"] = LocalTrusted.Replace("127.0.0.1", host, StringComparison.Ordinal);
        AssertRefused(values, "127.0.0.1 or ::1");
    }

    [Fact]
    public void Refused_for_the_shared_project_anywhere_in_configuration()
    {
        var connection = LocalValues();
        connection["ConnectionStrings:DefaultConnection"] = SharedOwner;
        AssertRefused(connection, "punnhqbwgvprdjrvtwpf");

        var other = LocalValues();
        other["Deletion:Privileged:ProjectUrl"] = "https://punnhqbwgvprdjrvtwpf.supabase.co";
        AssertRefused(other, "Deletion:Privileged:ProjectUrl");

        var auth = LocalValues();
        auth["Authentication:SupabaseJwt:Issuer"] = "https://punnhqbwgvprdjrvtwpf.supabase.co/auth/v1";
        AssertRefused(auth, "punnhqbwgvprdjrvtwpf");
    }

    [Fact]
    public void Refused_for_the_real_isolated_project_database()
    {
        var owner = LocalValues();
        owner["ConnectionStrings:DefaultConnection"] = IsolatedOwner;
        AssertRefused(owner, "local only");

        var user = LocalValues();
        user["ConnectionStrings:UserConnection"] = IsolatedUser;
        AssertRefused(user, "local only");
    }

    [Fact]
    public void Refused_for_another_database_a_disguised_login_a_missing_connection_or_a_wrong_flag()
    {
        var database = LocalValues();
        database["ConnectionStrings:UserConnection"] = LocalUser.Replace("smartnutrition_fr075_disposable", "postgres", StringComparison.Ordinal);
        AssertRefused(database, "must use database");

        var suffixed = LocalValues();
        suffixed["ConnectionStrings:TrustedConnection"] = LocalTrusted.Replace("Username=smartnutrition_trusted", "Username=smartnutrition_trusted.oyfkgluxjnflnppkijyb", StringComparison.Ordinal);
        AssertRefused(suffixed, "local only");

        var swapped = LocalValues();
        swapped["ConnectionStrings:UserConnection"] = LocalOwner;
        AssertRefused(swapped, "must use login smartnutrition_api");

        var missing = LocalValues();
        missing.Remove("ConnectionStrings:TrustedConnection");
        AssertRefused(missing, "TrustedConnection is required");

        var authElsewhere = LocalValues();
        authElsewhere.Remove("Authentication:SupabaseJwt:Issuer");
        AssertRefused(authElsewhere, "Auth on the isolated project");

        var wrongFlag = Fr075DisposableTestMode.Evaluate(Configuration(LocalValues()), Host("Development"), "1");
        Assert.True(wrongFlag.Requested);
        Assert.False(wrongFlag.Ready);
    }

    [Fact]
    public void The_simulator_runs_in_Development_only_with_the_flag_and_the_local_database()
    {
        var values = WithSimulatedMethods(LocalValues());
        PaymentMethodPlan.EnsureSimulatorAllowed(Configuration(values), Host("Development"), Flag);

        var withoutFlag = Assert.Throws<InvalidOperationException>(() =>
            PaymentMethodPlan.EnsureSimulatorAllowed(Configuration(values), Host("Development"), null));
        Assert.Contains("allowed only in the Fr060Isolated environment", withoutFlag.Message, StringComparison.Ordinal);

        var remote = WithSimulatedMethods(LocalValues());
        remote["ConnectionStrings:DefaultConnection"] = IsolatedOwner;
        var refused = Assert.Throws<InvalidOperationException>(() =>
            PaymentMethodPlan.EnsureSimulatorAllowed(Configuration(remote), Host("Development"), Flag));
        Assert.Contains("disposable test mode", refused.Message, StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(() =>
            PaymentMethodPlan.EnsureSimulatorAllowed(Configuration(values), Host("Production"), Flag));
    }

    [Fact]
    public void The_normal_isolated_configuration_is_unchanged()
    {
        var isolated = WithSimulatedMethods(new Dictionary<string, string?>
        {
            ["Authentication:SupabaseJwt:Issuer"] = Issuer,
            ["Authentication:SupabaseJwt:Signing:JwksUri"] = Jwks,
            ["ConnectionStrings:DefaultConnection"] = IsolatedOwner,
            ["ConnectionStrings:UserConnection"] = IsolatedUser,
            ["ConnectionStrings:TrustedConnection"] = IsolatedUser.Replace("smartnutrition_api.", "smartnutrition_trusted.", StringComparison.Ordinal),
        });

        Assert.True(Fr060IsolatedEnvironment.Evaluate(Configuration(isolated), Host("Fr060Isolated")).Ready);
        PaymentMethodPlan.EnsureSimulatorAllowed(Configuration(isolated), Host("Fr060Isolated"), null);
        Assert.True(PaymentMethodPlan.Resolve(Configuration(isolated), Host("Fr060Isolated")).UsesSimulated);
        Assert.False(Fr075DisposableTestMode.Evaluate(Configuration(isolated), Host("Fr060Isolated"), null).Requested);

        // With the flag present the run is meant to be disposable, so the isolated project is refused.
        Assert.Throws<InvalidOperationException>(() =>
            PaymentMethodPlan.EnsureSimulatorAllowed(Configuration(isolated), Host("Fr060Isolated"), Flag));
    }

    [Fact]
    public void Configuration_files_never_enable_the_mode()
    {
        var root = FindRepoRoot();
        foreach (var file in Directory.GetFiles(root, "appsettings*.json"))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain(Fr075DisposableTestMode.FlagVariable, text, StringComparison.Ordinal);
            Assert.DoesNotContain(Fr075DisposableTestMode.FlagValue, text, StringComparison.Ordinal);
        }
    }

    private static void AssertRefused(Dictionary<string, string?> values, string reason)
    {
        var result = Fr075DisposableTestMode.Evaluate(Configuration(values), Host("Development"), Flag);
        Assert.True(result.Requested);
        Assert.False(result.Ready);
        Assert.Contains(reason, result.FailureReason, StringComparison.Ordinal);
        var called = false;
        Assert.Throws<InvalidOperationException>(() =>
            Fr075DisposableTestMode.EnsureSafe(Configuration(values), Host("Development"), Flag, _ => called = true));
        Assert.False(called);
    }

    private static Dictionary<string, string?> LocalValues() => new()
    {
        ["Authentication:SupabaseJwt:Issuer"] = Issuer,
        ["Authentication:SupabaseJwt:Signing:JwksUri"] = Jwks,
        ["ConnectionStrings:DefaultConnection"] = LocalOwner,
        ["ConnectionStrings:TrustedConnection"] = LocalTrusted,
        ["ConnectionStrings:UserConnection"] = LocalUser,
    };

    private static Dictionary<string, string?> WithSimulatedMethods(Dictionary<string, string?> values)
    {
        values["Payments:Methods:Card"] = "Simulated";
        values["Payments:Methods:Whish"] = "Simulated";
        values["Payments:Methods:OMT"] = "Simulated";
        return values;
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static IHostEnvironment Host(string name) => new FakeHost(name);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SmartNutrition.csproj")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Could not locate SmartNutrition.csproj.");
    }

    private sealed class FakeHost(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
