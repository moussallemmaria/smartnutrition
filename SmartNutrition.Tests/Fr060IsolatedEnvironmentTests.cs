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
        Assert.Contains("\"PermanentProcessingEnabled\": false", json, StringComparison.Ordinal);
    }

    private static Dictionary<string, string?> ValidLabValues() => new()
    {
        ["Authentication:SupabaseJwt:Issuer"] = LabIssuer,
        ["Authentication:SupabaseJwt:Signing:JwksUri"] = LabJwks,
        ["ConnectionStrings:DefaultConnection"] = LabDefault,
        ["ConnectionStrings:UserConnection"] = LabUser,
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
