using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using SmartNutrition.Assistant;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-006: the isolated environment takes only four NutritionAssistant settings from User Secrets. Every test
/// supplies its own in-memory "secrets" through the test hook; the real User Secrets store is never read here.
/// </summary>
public sealed class NutritionAssistantIsolatedConfigTests
{
    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "SmartNutrition";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static readonly Dictionary<string, string?> FakeSecrets = new()
    {
        ["NutritionAssistant:Endpoint"] = "https://ai.test.invalid/v1/chat/completions",
        ["NutritionAssistant:ApiKey"] = "key-test",
        ["NutritionAssistant:Model"] = "model-test",
        ["NutritionAssistant:TimeoutSeconds"] = "45",
        // Keys that must never be copied.
        ["NutritionAssistant:Enabled"] = "true",
        ["NutritionAssistant:AllowedModels:0"] = "other-model",
        ["NutritionAssistant:Nested:ApiKey"] = "nested-key",
        ["NutritionAssistantExtra:ApiKey"] = "lookalike-key",
        ["BodyAssessmentAnalysis:Enabled"] = "true",
        ["FoodPhotoAnalysis:ApiKey"] = "food-key",
        ["ConnectionStrings:DefaultConnection"] = "Host=shared.invalid;Password=secret-db",
        ["Supabase:JwtSecret"] = "secret-jwt",
        ["PaymentConfirmationEmail:Password"] = "secret-mail",
    };

    private static IConfiguration Fake(IDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static ConfigurationManager NewManager()
    {
        var manager = new ConfigurationManager();
        manager.AddEnvironmentVariables(prefix: "SN_TEST_NOT_SET_");
        return manager;
    }

    [Fact]
    public void Isolated_copies_exactly_the_four_allowed_settings()
    {
        var manager = NewManager();

        var copied = NutritionAssistantUserSecrets.Apply(manager, new Env("Fr060Isolated"), () => Fake(FakeSecrets));

        Assert.Equal(4, copied);
        Assert.Equal("https://ai.test.invalid/v1/chat/completions", manager["NutritionAssistant:Endpoint"]);
        Assert.Equal("key-test", manager["NutritionAssistant:ApiKey"]);
        Assert.Equal("model-test", manager["NutritionAssistant:Model"]);
        Assert.Equal("45", manager["NutritionAssistant:TimeoutSeconds"]);

        Assert.Null(manager["NutritionAssistant:Enabled"]);
        Assert.Null(manager["NutritionAssistant:AllowedModels:0"]);
        Assert.Null(manager["NutritionAssistant:Nested:ApiKey"]);
        Assert.Null(manager["NutritionAssistantExtra:ApiKey"]);
        Assert.Null(manager["BodyAssessmentAnalysis:Enabled"]);
        Assert.Null(manager["FoodPhotoAnalysis:ApiKey"]);
        Assert.Null(manager["ConnectionStrings:DefaultConnection"]);
        Assert.Null(manager["Supabase:JwtSecret"]);
        Assert.Null(manager["PaymentConfirmationEmail:Password"]);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    [InlineData("OAuthLab")]
    [InlineData("DeletionIsolated")]
    [InlineData("fr060isolated")]
    public void Other_environments_copy_nothing_and_never_read_the_store(string environment)
    {
        var manager = NewManager();
        var read = false;

        var copied = NutritionAssistantUserSecrets.Apply(manager, new Env(environment), () =>
        {
            read = true;
            return Fake(FakeSecrets);
        });

        Assert.Equal(0, copied);
        Assert.False(read);
        Assert.Null(manager["NutritionAssistant:ApiKey"]);
        Assert.Null(manager["NutritionAssistant:Endpoint"]);
    }

    [Fact]
    public void Environment_variables_still_override_the_copied_values()
    {
        const string variable = "SN_NA_TEST_NutritionAssistant__Model";
        Environment.SetEnvironmentVariable(variable, "env-model");
        try
        {
            var manager = new ConfigurationManager();
            manager.AddEnvironmentVariables(prefix: "SN_NA_TEST_");

            NutritionAssistantUserSecrets.Apply(manager, new Env("Fr060Isolated"), () => Fake(FakeSecrets));

            Assert.Equal("env-model", manager["NutritionAssistant:Model"]);
            Assert.Equal("key-test", manager["NutritionAssistant:ApiKey"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Fact]
    public void Missing_section_copies_nothing()
    {
        var manager = NewManager();

        var copied = NutritionAssistantUserSecrets.Apply(
            manager,
            new Env("Fr060Isolated"),
            () => Fake(new Dictionary<string, string?> { ["Other:ApiKey"] = "x" }));

        Assert.Equal(0, copied);
        Assert.Null(manager["NutritionAssistant:ApiKey"]);
    }
}
