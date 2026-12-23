using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-070: the isolated environment takes only the confirmation email settings from User Secrets. Every test
/// supplies its own in-memory "secrets"; the real User Secrets store is never read here.
/// </summary>
public sealed class PaymentConfirmationEmailUserSecretsTests
{
    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "SmartNutrition";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static readonly Dictionary<string, string?> Secrets = new()
    {
        ["PaymentConfirmationEmail:SmtpHost"] = "smtp.test.invalid",
        ["PaymentConfirmationEmail:SmtpPort"] = "2525",
        ["PaymentConfirmationEmail:EnableSsl"] = "true",
        ["PaymentConfirmationEmail:FromAddress"] = "sender@test.invalid",
        ["PaymentConfirmationEmail:Username"] = "user-test",
        ["PaymentConfirmationEmail:Password"] = "password-test",
        ["PaymentConfirmationEmail:TestRecipientOverride"] = "inbox@test.invalid",
        ["PaymentConfirmationEmail:LookbackHours"] = "1",
        // Unrelated keys that must never be copied.
        ["PaymentConfirmationEmail:Unknown"] = "nope",
        ["PaymentConfirmationEmail:Nested:SmtpHost"] = "nested.invalid",
        ["PaymentConfirmationEmailExtra:SmtpHost"] = "lookalike.invalid",
        ["ConnectionStrings:DefaultConnection"] = "Host=shared.invalid;Password=secret-db",
        ["ConnectionStrings:TrustedConnection"] = "Host=shared.invalid;Password=secret-trusted",
        ["Supabase:JwtSecret"] = "secret-jwt",
        ["Authentication:Google:ClientSecret"] = "secret-google",
        ["Deletion:CompletionEmail:Password"] = "secret-deletion",
        ["Payments:Methods:Card"] = "Simulated",
    };

    private static IConfiguration SecretsStore(Dictionary<string, string?>? values = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(values ?? Secrets).Build();

    private static (IConfigurationRoot Config, int Copied, int Loads) Build(
        string environment,
        Dictionary<string, string?>? secrets = null,
        Dictionary<string, string?>? environmentVariables = null)
    {
        var builder = new ConfigurationBuilder();
        builder.AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = "Information" });
        builder.AddEnvironmentVariables(prefix: "FR070_TEST_UNUSED_");
        if (environmentVariables is not null)
        {
            builder.AddInMemoryCollection(environmentVariables);
        }

        var loads = 0;
        var copied = PaymentConfirmationEmailUserSecrets.Apply(builder, new Env(environment), () =>
        {
            loads++;
            return SecretsStore(secrets);
        });
        return (builder.Build(), copied, loads);
    }

    private static PaymentConfirmationEmailOptions Options(IConfiguration config) =>
        config.GetSection(PaymentConfirmationEmailOptions.SectionName).Get<PaymentConfirmationEmailOptions>() ?? new();

    [Fact]
    public void In_Fr060Isolated_the_email_settings_are_loaded_from_user_secrets()
    {
        var (config, copied, loads) = Build("Fr060Isolated");

        Assert.Equal((8, 1), (copied, loads));
        var options = Options(config);
        Assert.True(options.IsConfigured);
        Assert.Equal(("smtp.test.invalid", 2525, true, "sender@test.invalid"), (options.SmtpHost, options.SmtpPort, options.EnableSsl, options.FromAddress));
        Assert.Equal(("user-test", "password-test", "inbox@test.invalid", 1),
            (options.Username, options.Password, options.TestRecipientOverride, options.LookbackHours));
    }

    [Fact]
    public void Unrelated_user_secrets_never_reach_the_application_configuration()
    {
        var (config, _, _) = Build("Fr060Isolated");
        var all = config.AsEnumerable().ToList();

        Assert.Null(config.GetConnectionString("DefaultConnection"));
        Assert.Null(config.GetConnectionString("TrustedConnection"));
        Assert.Null(config["Supabase:JwtSecret"]);
        Assert.Null(config["Authentication:Google:ClientSecret"]);
        Assert.Null(config["Deletion:CompletionEmail:Password"]);
        Assert.Null(config["Payments:Methods:Card"]);
        Assert.Null(config["PaymentConfirmationEmail:Unknown"]);
        Assert.Null(config["PaymentConfirmationEmail:Nested:SmtpHost"]);
        Assert.Null(config["PaymentConfirmationEmailExtra:SmtpHost"]);
        Assert.DoesNotContain(all, pair => pair.Value is not null && pair.Value.Contains("secret-", StringComparison.Ordinal));
        Assert.All(
            all.Where(pair => pair.Value is not null && !pair.Key.StartsWith("Logging:", StringComparison.Ordinal)),
            pair => Assert.StartsWith("PaymentConfirmationEmail:", pair.Key, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("DeletionIsolated")]
    [InlineData("OAuthLab")]
    [InlineData("fr060isolated")]
    [InlineData("Fr060Isolated2")]
    public void Other_environments_do_not_read_user_secrets_through_this_mechanism(string environment)
    {
        var (config, copied, loads) = Build(environment);

        Assert.Equal((0, 0), (copied, loads));
        Assert.Null(config["PaymentConfirmationEmail:SmtpHost"]);
        Assert.False(Options(config).IsConfigured);
    }

    [Fact]
    public void Missing_smtp_settings_keep_email_disabled()
    {
        var noHost = new Dictionary<string, string?>(Secrets);
        noHost.Remove("PaymentConfirmationEmail:SmtpHost");
        var noSender = new Dictionary<string, string?>(Secrets);
        noSender.Remove("PaymentConfirmationEmail:FromAddress");
        var blankHost = new Dictionary<string, string?>(Secrets) { ["PaymentConfirmationEmail:SmtpHost"] = "   " };

        Assert.False(Options(Build("Fr060Isolated", noHost).Config).IsConfigured);
        Assert.False(Options(Build("Fr060Isolated", noSender).Config).IsConfigured);
        Assert.False(Options(Build("Fr060Isolated", blankHost).Config).IsConfigured);

        var (empty, copied, loads) = Build("Fr060Isolated", new Dictionary<string, string?>());
        Assert.Equal((0, 1), (copied, loads));
        Assert.False(Options(empty).IsConfigured);
        Assert.False(new UnconfiguredPaymentConfirmationMailer().IsConfigured);
    }

    [Fact]
    public void An_environment_variable_still_overrides_a_user_secret()
    {
        var (config, _, _) = Build(
            "Fr060Isolated",
            environmentVariables: new Dictionary<string, string?> { ["PaymentConfirmationEmail:LookbackHours"] = "6" });

        Assert.Equal(6, Options(config).LookbackHours);
        Assert.Equal("smtp.test.invalid", Options(config).SmtpHost);
    }

    [Fact]
    public void It_works_on_the_live_configuration_manager_the_api_uses()
    {
        var manager = new ConfigurationManager();
        manager.AddInMemoryCollection(new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = "Information" });
        manager.AddEnvironmentVariables(prefix: "FR070_TEST_UNUSED_");

        var copied = PaymentConfirmationEmailUserSecrets.Apply(manager, new Env("Fr060Isolated"), () => SecretsStore());

        Assert.Equal(8, copied);
        Assert.True(Options(manager).IsConfigured);
        Assert.Null(manager.GetConnectionString("DefaultConnection"));
        // The copied settings sit directly before the environment variables, so those still win.
        var sources = manager.Sources.ToList();
        var environment = sources.FindIndex(source => source is Microsoft.Extensions.Configuration.EnvironmentVariables.EnvironmentVariablesConfigurationSource);
        var copiedSource = Assert.IsType<Microsoft.Extensions.Configuration.Memory.MemoryConfigurationSource>(sources[environment - 1]);
        Assert.Equal(8, copiedSource.InitialData!.Count());
        Assert.All(copiedSource.InitialData!, pair => Assert.StartsWith("PaymentConfirmationEmail:", pair.Key, StringComparison.Ordinal));
    }

    [Fact]
    public void The_allowed_keys_are_exactly_the_email_options()
    {
        Assert.Equal(
            ["BatchSize", "EnableSsl", "FromAddress", "IntervalSeconds", "LookbackHours", "MaxAttempts", "Password",
             "RetryAfterMinutes", "SmtpHost", "SmtpPort", "TestRecipientOverride", "Username"],
            PaymentConfirmationEmailUserSecrets.AllowedKeys.OrderBy(key => key, StringComparer.Ordinal));
    }

    [Fact]
    public void Program_applies_it_once_right_after_the_builder_is_created_and_before_email_is_configured()
    {
        var program = File.ReadAllText(Path.Combine(PaymentEndpointsTests.RepoRoot(), "Program.cs"));
        const string call = "PaymentConfirmationEmailUserSecrets.Apply(builder.Configuration, builder.Environment);";

        Assert.Equal(1, program.Split(call).Length - 1);
        var created = program.IndexOf("WebApplication.CreateBuilder(args);", StringComparison.Ordinal);
        var applied = program.IndexOf(call, StringComparison.Ordinal);
        var emailRead = program.IndexOf("PaymentConfirmationEmailOptions.SectionName))", StringComparison.Ordinal);
        Assert.True(created < applied && applied < emailRead);
        Assert.DoesNotContain("AddUserSecrets", program, StringComparison.Ordinal);
    }
}
