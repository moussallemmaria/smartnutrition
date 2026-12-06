using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using SmartNutrition.Auth;
using Xunit;

namespace SmartNutrition.Tests;

public class OAuthLabEnvironmentTests
{
    [Fact]
    public void Constants_target_lab_auth_and_refuse_shared_project()
    {
        Assert.Equal("OAuthLab", OAuthLabEnvironment.EnvironmentName);
        Assert.Equal("oyfkgluxjnflnppkijyb", OAuthLabEnvironment.AllowedAuthProjectRef);
        Assert.Equal("punnhqbwgvprdjrvtwpf", OAuthLabEnvironment.ForbiddenSharedProjectRef);
        Assert.True(OAuthLabEnvironment.IsAuthOnly(new ConfigurationBuilder().Build()));
    }

    [Fact]
    public void AuthOnly_with_lab_issuer_accepts_empty_connection()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["OAuthLab:AuthOnly"] = "true",
            ["Authentication:SupabaseJwt:Issuer"] =
                "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1",
            ["Authentication:SupabaseJwt:Signing:JwksUri"] =
                "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/.well-known/jwks.json"
        });

        var result = OAuthLabEnvironment.Evaluate(configuration, new FakeHostEnvironment("OAuthLab"));

        Assert.True(result.Ready);
        Assert.True(result.AuthOnly);
        Assert.Equal(OAuthLabEnvironment.AuthOnlyPlaceholderConnection, result.ConnectionString);
        Assert.Equal(OAuthLabEnvironment.AllowedAuthProjectRef, result.AuthProjectRef);
    }

    [Fact]
    public void Refuses_shared_project_in_issuer_or_connection()
    {
        var sharedIssuer = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Authentication:SupabaseJwt:Issuer"] =
                "https://punnhqbwgvprdjrvtwpf.supabase.co/auth/v1",
            ["Authentication:SupabaseJwt:Signing:JwksUri"] =
                "https://punnhqbwgvprdjrvtwpf.supabase.co/auth/v1/.well-known/jwks.json"
        });

        var issuerResult = OAuthLabEnvironment.Evaluate(
            sharedIssuer,
            new FakeHostEnvironment("OAuthLab"));
        Assert.False(issuerResult.Ready);
        Assert.Contains(
            OAuthLabEnvironment.ForbiddenSharedProjectRef,
            issuerResult.FailureReason,
            StringComparison.Ordinal);

        var sharedDb = BuildConfiguration(new Dictionary<string, string?>
        {
            ["OAuthLab:AuthOnly"] = "true",
            ["Authentication:SupabaseJwt:Issuer"] =
                "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1",
            ["Authentication:SupabaseJwt:Signing:JwksUri"] =
                "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/.well-known/jwks.json",
            ["ConnectionStrings:DefaultConnection"] =
                "Host=db.punnhqbwgvprdjrvtwpf.supabase.co;Username=postgres;Password=x;Database=postgres"
        });

        var dbResult = OAuthLabEnvironment.Evaluate(sharedDb, new FakeHostEnvironment("OAuthLab"));
        Assert.False(dbResult.Ready);
        Assert.Contains(
            OAuthLabEnvironment.ForbiddenSharedProjectRef,
            dbResult.FailureReason,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Non_AuthOnly_requires_lab_connection()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["OAuthLab:AuthOnly"] = "false",
            ["Authentication:SupabaseJwt:Issuer"] =
                "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1",
            ["Authentication:SupabaseJwt:Signing:JwksUri"] =
                "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/.well-known/jwks.json"
        });

        var result = OAuthLabEnvironment.Evaluate(configuration, new FakeHostEnvironment("OAuthLab"));
        Assert.False(result.Ready);
        Assert.Contains("AuthOnly", result.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void EnsureSafe_is_noop_outside_OAuthLab()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Authentication:SupabaseJwt:Issuer"] =
                "https://punnhqbwgvprdjrvtwpf.supabase.co/auth/v1"
        });

        OAuthLabEnvironment.EnsureSafe(configuration, new FakeHostEnvironment("Development"));
    }

    [Fact]
    public void Refuses_database_migrations_only_in_OAuthLab()
    {
        Assert.True(
            OAuthLabEnvironment.RefusesDatabaseMigrations(new FakeHostEnvironment("OAuthLab")));
        Assert.False(
            OAuthLabEnvironment.RefusesDatabaseMigrations(new FakeHostEnvironment("Development")));
    }

    [Fact]
    public void OAuthLab_example_enables_Google_and_keeps_AuthOnly()
    {
        var path = Path.Combine(FindRepoRoot(), "appsettings.OAuthLab.example.json");
        Assert.True(File.Exists(path));
        var json = File.ReadAllText(path);
        Assert.Contains("\"GoogleEnabled\": true", json, StringComparison.Ordinal);
        Assert.DoesNotContain("AppleEnabled", json, StringComparison.Ordinal);
        Assert.Contains("\"ManualLinkingEnabled\": true", json, StringComparison.Ordinal);
        Assert.Contains("\"AuthOnly\": true", json, StringComparison.Ordinal);
        Assert.Contains("oyfkgluxjnflnppkijyb", json, StringComparison.Ordinal);
        Assert.Contains("smartnutrition://auth/callback", json, StringComparison.Ordinal);
        Assert.DoesNotContain("punnhqbwgvprdjrvtwpf", json, StringComparison.Ordinal);
        Assert.DoesNotContain("sb_secret_", json, StringComparison.Ordinal);
        Assert.DoesNotContain("service_role", json, StringComparison.Ordinal);
    }

    [Fact]
    public void FromConfiguration_with_lab_publishable_key_reports_Google_ready()
    {
        var configuration = BuildConfiguration(new Dictionary<string, string?>
        {
            ["Authentication:SupabaseJwt:Issuer"] =
                "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1",
            ["Authentication:SupabaseAuth:PublishableKey"] = "sb_publishable_test-only-lab",
            ["Authentication:SupabaseAuth:OAuth:GoogleEnabled"] = "true",
            ["Authentication:SupabaseAuth:OAuth:ManualLinkingEnabled"] = "true",
            ["Authentication:SupabaseAuth:AllowedOAuthRedirectUris:0"] =
                "smartnutrition://auth/callback"
        });

        var settings = SupabaseAuthSettings.FromConfiguration(configuration);
        Assert.NotNull(settings);
        Assert.True(settings!.GoogleEnabled);
        Assert.False(settings.IsProviderEnabled("apple"));
        Assert.True(settings.ManualLinkingEnabled);
        Assert.True(settings.IsAllowedRedirectUri("smartnutrition://auth/callback"));
        Assert.Contains(
            OAuthLabEnvironment.AllowedAuthProjectRef,
            settings.AuthBaseUri.Host,
            StringComparison.OrdinalIgnoreCase);
    }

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
