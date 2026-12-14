using System.Reflection;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Memory;

namespace SmartNutrition.Payments;

/// <summary>
/// FR-070: lets the isolated test environment take its confirmation email settings from .NET User Secrets.
/// ASP.NET Core loads User Secrets only in Development, and the isolated API runs as Fr060Isolated, so without
/// this nothing in the secrets store reaches it.
/// <list type="bullet">
/// <item>Only in the Fr060Isolated environment. Every other environment is left exactly as it was.</item>
/// <item>Only the known <see cref="PaymentConfirmationEmailOptions"/> settings under
/// "PaymentConfirmationEmail" are copied. Connection strings, authentication settings and every other key in
/// the secrets store are never added to the application's configuration.</item>
/// <item>The copied values sit just before the environment-variable source, as User Secrets do in
/// Development, so an environment variable or a command-line argument still wins.</item>
/// </list>
/// Values are never logged.
/// </summary>
public static class PaymentConfirmationEmailUserSecrets
{
    public const string IsolatedEnvironment = "Fr060Isolated";

    /// <summary>The settings that may be copied: the settable properties of the options class.</summary>
    public static IReadOnlyCollection<string> AllowedKeys { get; } = typeof(PaymentConfirmationEmailOptions)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(property => property.CanWrite)
        .Select(property => property.Name)
        .ToArray();

    /// <summary>
    /// Adds the email settings from User Secrets in Fr060Isolated. Returns how many settings were copied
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
        var section = secrets.GetSection(PaymentConfirmationEmailOptions.SectionName);
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in AllowedKeys)
        {
            // Direct children only: a nested or unknown key under the section is never copied.
            var value = section[key];
            if (value is not null)
            {
                values[PaymentConfirmationEmailOptions.SectionName + ":" + key] = value;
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
            .AddUserSecrets(typeof(PaymentConfirmationEmailOptions).Assembly, optional: true)
            .Build();
}
