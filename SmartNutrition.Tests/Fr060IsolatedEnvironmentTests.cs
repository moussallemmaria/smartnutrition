using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using SmartNutrition.Auth;
using Xunit;

namespace SmartNutrition.Tests;

public class Fr060IsolatedEnvironmentTests
{
    private const string LabIssuer = "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1";
    private const string LabJwks =
        "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/.well-known/jwks.json";
    private const string LabDefault =
        "Host=db.oyfkgluxjnflnppkijyb.supabase.co;Username=postgres.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require";
    private const string LabUser =
        "Host=aws-0-example.pooler.supabase.com;Username=smartnutrition_api.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require";
    private const string LabTrusted =
        "Host=aws-0-example.pooler.supabase.com;Username=smartnutrition_trusted.oyfkgluxjnflnppkijyb;Password=x;Database=postgres;SSL Mode=Require";
    private const string SecretMarker = "Pw-FR077-do-not-print";

    [Fact]
    public void Constants_target_isolated_project_and_refuse_shared()
    {
        Assert.Equal("Fr060Isolated", Fr060IsolatedEnvironment.EnvironmentName);
        Assert.Equal("oyfkgluxjnflnppkijyb", Fr060IsolatedEnvironment.AllowedProjectRef);
        Assert.Equal("punnhqbwgvprdjrvtwpf", Fr060IsolatedEnvironment.ForbiddenSharedProjectRef);
        Assert.Equal("smartnutrition_api", Fr060IsolatedEnvironment.RestrictedApiLogin);
    }

    [Fact]
    public void Accepts_isolated_issuer_jwks_default_and_restricted_user_connection()
    {
        var configuration = BuildConfiguration(ValidLabValues());
        var result = Fr060IsolatedEnvironment.Evaluate(
            configuration,
            new FakeHostEnvironment("Fr060Isolated"));

        Assert.True(result.Ready);
        Assert.Equal(Fr060IsolatedEnvironment.AllowedProjectRef, result.ProjectRef);
        Assert.Equal(LabDefault, result.DefaultConnection);
        Assert.Equal(LabUser, result.UserConnection);
        Assert.Equal(
            LabDefault,
            Fr060IsolatedEnvironment.ResolveDefaultConnection(
                configuration,
                new FakeHostEnvironment("Fr060Isolated")));
    }

    [Fact]
    public void Refuses_shared_project_in_issuer()
    {
        var values = ValidLabValues();
        values["Authentication:SupabaseJwt:Issuer"] =
            "https://punnhqbwgvprdjrvtwpf.supabase.co/auth/v1";
        values["Authentication:SupabaseJwt:Signing:JwksUri"] =
            "https://punnhqbwgvprdjrvtwpf.supabase.co/auth/v1/.well-known/jwks.json";

        var result = Fr060IsolatedEnvironment.Evaluate(
            BuildConfiguration(values),
            new FakeHostEnvironment("Fr060Isolated"));

        Assert.False(result.Ready);
        Assert.Contains(
            Fr060IsolatedEnvironment.ForbiddenSharedProjectRef,
            result.FailureReason,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_shared_project_in_user_connection()
    {
        var values = ValidLabValues();
        values["ConnectionStrings:UserConnection"] =
            "Host=db.punnhqbwgvprdjrvtwpf.supabase.co;Username=smartnutrition_api.punnhqbwgvprdjrvtwpf;Password=x;Database=postgres";

        var result = Fr060IsolatedEnvironment.Evaluate(
            BuildConfiguration(values),
            new FakeHostEnvironment("Fr060Isolated"));

        Assert.False(result.Ready);
        Assert.Contains(
            Fr060IsolatedEnvironment.ForbiddenSharedProjectRef,
            result.FailureReason,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_owner_login_on_user_connection()
    {
        var values = ValidLabValues();
        values["ConnectionStrings:UserConnection"] =
            "Host=db.oyfkgluxjnflnppkijyb.supabase.co;Username=postgres.oyfkgluxjnflnppkijyb;Password=x;Database=postgres";

        var result = Fr060IsolatedEnvironment.Evaluate(
            BuildConfiguration(values),
            new FakeHostEnvironment("Fr060Isolated"));

        Assert.False(result.Ready);
        Assert.Contains("postgres", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Refuses_missing_user_connection()
    {
        var values = ValidLabValues();
        values.Remove("ConnectionStrings:UserConnection");

        var result = Fr060IsolatedEnvironment.Evaluate(
            BuildConfiguration(values),
            new FakeHostEnvironment("Fr060Isolated"));

        Assert.False(result.Ready);
        Assert.Contains("UserConnection", result.FailureReason, StringComparison.Ordinal);
        Assert.Contains("AuthOnly", result.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_wrong_isolated_typo_ref()
    {
        var values = ValidLabValues();
        values["ConnectionStrings:DefaultConnection"] =
            "Host=db.oyfkgluxjnflnppkjyb.supabase.co;Username=postgres.oyfkgluxjnflnppkjyb;Password=x;Database=postgres";
        values["ConnectionStrings:UserConnection"] =
            "Host=db.oyfkgluxjnflnppkjyb.supabase.co;Username=smartnutrition_api.oyfkgluxjnflnppkjyb;Password=x;Database=postgres";

        var result = Fr060IsolatedEnvironment.Evaluate(
            BuildConfiguration(values),
            new FakeHostEnvironment("Fr060Isolated"));

        Assert.False(result.Ready);
        Assert.Contains("oyfkgluxjnflnppkijyb", result.FailureReason, StringComparison.Ordinal);
    }

    // FR-077 live-verification preflight: all three connections are checked, and a missing or wrong project identity
    // in any of them refuses startup.
    [Theory]
    [InlineData("DefaultConnection", "postgres")]
    [InlineData("UserConnection", "smartnutrition_api")]
    [InlineData("TrustedConnection", "smartnutrition_trusted")]
    public void Each_connection_must_name_the_isolated_project(string name, string login)
    {
        var cases = new Dictionary<string, string?>
        {
            ["shared project"] = $"Host=aws-0-example.pooler.supabase.com;Username={login}.punnhqbwgvprdjrvtwpf;Password={SecretMarker};Database=postgres",
            ["other project"] = $"Host=aws-0-example.pooler.supabase.com;Username={login}.abcdefghijklmnopqrst;Password={SecretMarker};Database=postgres",
            ["typo of the isolated ref"] = $"Host=aws-0-example.pooler.supabase.com;Username={login}.oyfkgluxjnflnppkjyb;Password={SecretMarker};Database=postgres",
            ["no project identity"] = $"Host=127.0.0.1;Port=5432;Username={login};Password={SecretMarker};Database=postgres",
            ["missing"] = null,
        };

        foreach (var (label, connection) in cases)
        {
            var values = ValidLabValues();
            if (connection is null)
            {
                values.Remove($"ConnectionStrings:{name}");
            }
            else
            {
                values[$"ConnectionStrings:{name}"] = connection;
            }

            var configuration = BuildConfiguration(values);
            var result = Fr060IsolatedEnvironment.Evaluate(configuration, new FakeHostEnvironment("Fr060Isolated"));

            Assert.False(result.Ready, $"{name} with {label} must be refused");
            // The shared project is refused by name before any per-connection check; every other case names the connection.
            Assert.Contains(label == "shared project" ? "punnhqbwgvprdjrvtwpf" : name, result.FailureReason, StringComparison.Ordinal);
            Assert.DoesNotContain(SecretMarker, result.FailureReason, StringComparison.Ordinal);
            Assert.DoesNotContain("Host=", result.FailureReason, StringComparison.OrdinalIgnoreCase);

            // Startup is prevented: both startup entry points throw.
            var ensure = Assert.Throws<InvalidOperationException>(() =>
                Fr060IsolatedEnvironment.EnsureSafe(configuration, new FakeHostEnvironment("Fr060Isolated")));
            Assert.DoesNotContain(SecretMarker, ensure.Message, StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() =>
                Fr060IsolatedEnvironment.ResolveDefaultConnection(configuration, new FakeHostEnvironment("Fr060Isolated")));
        }
    }

    [Fact]
    public void Trusted_connection_must_use_the_trusted_login()
    {
        foreach (var login in new[] { "postgres", "smartnutrition_api", "service_role" })
        {
            var values = ValidLabValues();
            values["ConnectionStrings:TrustedConnection"] =
                $"Host=aws-0-example.pooler.supabase.com;Username={login}.oyfkgluxjnflnppkijyb;Password={SecretMarker};Database=postgres";

            var result = Fr060IsolatedEnvironment.Evaluate(BuildConfiguration(values), new FakeHostEnvironment("Fr060Isolated"));

            Assert.False(result.Ready, $"trusted login {login} must be refused");
            Assert.Contains("TrustedConnection", result.FailureReason, StringComparison.Ordinal);
            Assert.Contains("smartnutrition_trusted", result.FailureReason, StringComparison.Ordinal);
            Assert.DoesNotContain(SecretMarker, result.FailureReason, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Missing_trusted_connection_refuses_startup()
    {
        var values = ValidLabValues();
        values.Remove("ConnectionStrings:TrustedConnection");
        var configuration = BuildConfiguration(values);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            Fr060IsolatedEnvironment.EnsureSafe(configuration, new FakeHostEnvironment("Fr060Isolated")));
        Assert.Contains("TrustedConnection is required", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Evaluate_refuses_any_environment_but_Fr060Isolated()
    {
        foreach (var environment in new[] { "Development", "Production", "OAuthLab", "fr060isolated-copy" })
        {
            var result = Fr060IsolatedEnvironment.Evaluate(
                BuildConfiguration(ValidLabValues()),
                new FakeHostEnvironment(environment));
            Assert.False(result.Ready);
            Assert.Contains("Fr060Isolated", result.FailureReason, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Local_isolated_settings_name_the_isolated_project_in_all_three_connections()
    {
        var path = Path.Combine(FindRepoRoot(), "appsettings.Fr060Isolated.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();

        var result = Fr060IsolatedEnvironment.Evaluate(configuration, new FakeHostEnvironment("Fr060Isolated"));

        // Only the outcome is asserted; no value of the file is printed.
        Assert.True(result.Ready, "appsettings.Fr060Isolated.json must pass the isolated startup guard");
        foreach (var name in new[] { "DefaultConnection", "UserConnection", "TrustedConnection" })
        {
            Assert.Equal(
                Fr060IsolatedEnvironment.AllowedProjectRef,
                Fr060IsolatedEnvironment.TryReadProjectRef(configuration.GetConnectionString(name)));
        }
    }

    [Fact]
    public void Startup_script_isolated_verification_requires_Fr060Isolated_and_never_writes_env()
    {
        var script = File.ReadAllText(Path.Combine(FindRepoRoot(), "Scripts", "start-smartnutrition-dev.ps1"));

        Assert.Contains("[switch]$IsolatedVerification", script, StringComparison.Ordinal);
        Assert.Contains("-IsolatedVerification requires -AspNetEnvironment Fr060Isolated", script, StringComparison.Ordinal);
        var check = script.IndexOf("if ($IsolatedVerification -and $AspNetEnvironment -ne 'Fr060Isolated')", StringComparison.Ordinal);
        var firstStart = script.IndexOf("Start-Process", StringComparison.Ordinal);
        Assert.True(check > 0 && check < firstStart, "the environment check must run before any process starts");
        var verify = script.IndexOf("if ($IsolatedVerification) {", StringComparison.Ordinal);
        var write = script.IndexOf("Set-Content -Path $envPath", StringComparison.Ordinal);
        Assert.True(verify > 0 && verify < write, ".env must be written only in the else branch");
        Assert.Equal(1, CountOf(script, "Set-Content -Path $envPath"));
        Assert.True(write < firstStart, ".env is checked before any process starts");
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    [Fact]
    public void EnsureSafe_is_noop_outside_Fr060Isolated()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Authentication:SupabaseJwt:Issuer"] =
                "https://punnhqbwgvprdjrvtwpf.supabase.co/auth/v1"
        });

        Fr060IsolatedEnvironment.EnsureSafe(configuration, new FakeHostEnvironment("Development"));
        Fr060IsolatedEnvironment.EnsureSafe(configuration, new FakeHostEnvironment("OAuthLab"));
    }

    [Fact]
    public void Example_and_env_templates_target_isolated_project_only()
    {
        var root = FindRepoRoot();
        var example = File.ReadAllText(Path.Combine(root, "appsettings.Fr060Isolated.example.json"));
        var env = File.ReadAllText(Path.Combine(root, ".env.fr060.example"));
        var launch = File.ReadAllText(Path.Combine(root, "Properties/launchSettings.json"));

        Assert.Contains("oyfkgluxjnflnppkijyb", example, StringComparison.Ordinal);
        Assert.Contains("smartnutrition_api.oyfkgluxjnflnppkijyb", example, StringComparison.Ordinal);
        Assert.Contains("\"PermanentProcessingEnabled\": false", example, StringComparison.Ordinal);
        Assert.Contains("\"Enabled\": false", example, StringComparison.Ordinal);
        Assert.DoesNotContain("\"AuthOnly\"", example, StringComparison.Ordinal);
        Assert.Contains("Not AuthOnly", example, StringComparison.Ordinal);
        Assert.DoesNotContain("punnhqbwgvprdjrvtwpf", example, StringComparison.Ordinal);
        Assert.DoesNotContain("sb_secret_", example, StringComparison.Ordinal);
        Assert.DoesNotContain("service_role", example, StringComparison.Ordinal);

        Assert.Contains("oyfkgluxjnflnppkijyb", env, StringComparison.Ordinal);
        Assert.Contains(":5257", env, StringComparison.Ordinal);
        Assert.DoesNotContain("punnhqbwgvprdjrvtwpf", env, StringComparison.Ordinal);

        Assert.Contains("\"Fr060Isolated\"", launch, StringComparison.Ordinal);
        Assert.Contains("5257", launch, StringComparison.Ordinal);
        Assert.Contains("\"ASPNETCORE_ENVIRONMENT\": \"Fr060Isolated\"", launch, StringComparison.Ordinal);
    }

    [Fact]
    public void Local_appsettings_keeps_isolated_issuer_without_shared_ref()
    {
        var path = Path.Combine(FindRepoRoot(), "appsettings.Fr060Isolated.json");
        Assert.True(File.Exists(path));
        var json = File.ReadAllText(path);
        Assert.Contains("oyfkgluxjnflnppkijyb", json, StringComparison.Ordinal);
        Assert.DoesNotContain("punnhqbwgvprdjrvtwpf", json, StringComparison.Ordinal);
        // The value, not the spacing: it must be present and false.
        var setting = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build()["Deletion:PermanentProcessingEnabled"];
        Assert.True(bool.TryParse(setting, out var enabled), "Deletion:PermanentProcessingEnabled must be set");
        Assert.False(enabled);
    }

    private static Dictionary<string, string?> ValidLabValues() => new()
    {
        ["Authentication:SupabaseJwt:Issuer"] = LabIssuer,
        ["Authentication:SupabaseJwt:Signing:JwksUri"] = LabJwks,
        ["ConnectionStrings:DefaultConnection"] = LabDefault,
        ["ConnectionStrings:UserConnection"] = LabUser,
        ["ConnectionStrings:TrustedConnection"] = LabTrusted,
    };

    private static IConfiguration BuildConfiguration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SmartNutrition.csproj")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate SmartNutrition.csproj.");
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } =
            new NullFileProvider();
    }
}
