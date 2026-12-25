using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Memory;

namespace SmartNutrition.Assistant;

/// <summary>
/// FR-006: lets the isolated test environment use the existing OpenAI-compatible settings from .NET User Secrets.
/// ASP.NET Core loads User Secrets only in Development, and the isolated API runs as Fr060Isolated, so without
/// this the Body Scan provider (and its NutritionAssistant fallback) sees no endpoint or API key.
/// <list type="bullet">
/// <item>Only in the Fr060Isolated environment. Every other environment is left exactly as it was.</item>
/// <item>Only the four allow-listed "NutritionAssistant" settings are copied. Every other key in the secrets
/// store is never added to the application's configuration.</item>
/// <item>The copied values sit just before the environment-variable source, as User Secrets do in
/// Development, so an environment variable or a command-line argument still wins.</item>
/// </list>
/// Values are never logged. Modelled on <c>PaymentConfirmationEmailUserSecrets</c>, which is unchanged.
/// </summary>
public static class NutritionAssistantUserSecrets
{
    public const string IsolatedEnvironment = "Fr060Isolated";

    /// <summary>The only settings that may be copied, all under <see cref="NutritionAssistantOptions.SectionName"/>.</summary>
    public static IReadOnlyCollection<string> AllowedKeys { get; } = new[] { "Endpoint", "ApiKey", "Model", "TimeoutSeconds" };

    /// <summary>
    /// Adds the allow-listed settings from User Secrets in Fr060Isolated. Returns how many settings were copied
    /// (0 in any other environment, without reading the secrets store at all).
    /// </summary>
    /// <param name="loadUserSecrets">Test hook. By default the project's User Secrets store (optional).</param>
    public static int Apply(
        IConfigurationBuilder configuration,
        IHostEnvironment environment,
        Func<IConfiguration>? loadUserSecrets = null)
    {
        if (!string.Equals(environment.EnvironmentName, IsolatedEnvironment, StringComparison.Ordinal))
        {
            return 0;
        }

        var secrets = (loadUserSecrets ?? LoadProjectUserSecrets)();
        var section = secrets.GetSection(NutritionAssistantOptions.SectionName);
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in AllowedKeys)
        {
            // Direct children only: a nested or unknown key under the section is never copied.
            var value = section[key];
            if (value is not null)
            {
                values[NutritionAssistantOptions.SectionName + ":" + key] = value;
            }
        }

        if (values.Count == 0)
        {
            return 0;
        }

        var source = new MemoryConfigurationSource { InitialData = values };
        var sources = configuration.Sources;
        var environmentIndex = -1;
        for (var index = 0; index < sources.Count; index++)
        {
            if (sources[index] is EnvironmentVariablesConfigurationSource)
            {
                environmentIndex = index;
                break;
            }
        }

        if (environmentIndex >= 0)
        {
            sources.Insert(environmentIndex, source);
        }
        else
        {
            sources.Insert(0, source);
        }

        // ConfigurationManager rebuilds itself when a source is added through Add, not through Insert.
        if (configuration is IConfigurationRoot root)
        {
            root.Reload();
        }

        return values.Count;
    }

    /// <summary>The project's User Secrets store, read into a private configuration that is then discarded.</summary>
    private static IConfiguration LoadProjectUserSecrets() =>
        new ConfigurationBuilder()
            .AddUserSecrets(typeof(NutritionAssistantOptions).Assembly, optional: true)
            .Build();
}
