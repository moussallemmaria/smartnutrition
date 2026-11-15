using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SmartNutrition.Assistant;

/// <summary>
/// One-shot FR-023 probe: a single provider completion. Prints only sanitized
/// upstream Status/Type/Code (never secrets or response bodies).
/// </summary>
public static class Fr023ProviderProbe
{
    public static bool IsRequested(string[] args) =>
        args.Any(arg => string.Equals(arg, "fr023-provider-probe", StringComparison.OrdinalIgnoreCase));

    public static async Task<int> RunAsync(IConfiguration configuration, CancellationToken cancellationToken)
    {
        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddConsole();
            builder.SetMinimumLevel(LogLevel.Warning);
        });
        services.Configure<NutritionAssistantOptions>(configuration.GetSection(NutritionAssistantOptions.SectionName));
        services.AddHttpClient(nameof(OpenAiCompatibleNutritionAssistantProvider));
        services.AddSingleton<INutritionAssistantProvider>(provider =>
        {
            var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<NutritionAssistantOptions>>();
            if (string.IsNullOrWhiteSpace(options.Value.Endpoint)
                || string.IsNullOrWhiteSpace(options.Value.ApiKey))
            {
                return new UnconfiguredNutritionAssistantProvider();
            }

            return new OpenAiCompatibleNutritionAssistantProvider(
                provider.GetRequiredService<IHttpClientFactory>(),
                options,
                provider.GetRequiredService<ILogger<OpenAiCompatibleNutritionAssistantProvider>>());
        });

        await using var sp = services.BuildServiceProvider();
        var assistant = sp.GetRequiredService<INutritionAssistantProvider>();
        if (!assistant.IsConfigured)
        {
            Console.Error.WriteLine("PROBE_RESULT status=(none) type=(none) code=(none) reason=not_configured");
            return 2;
        }

        try
        {
            var result = await assistant.CompleteAsync(
                new NutritionAssistantRequest(
                    Guid.Empty,
                    Guid.Empty,
                    "How much protein is in 100g of cooked chicken breast?",
                    []),
                cancellationToken);
            Console.WriteLine(
                "PROBE_RESULT status=200 type=(none) code=(none) outcome=success providerIsLive="
                + (result.IsLiveProvider ? "true" : "false"));
            return 0;
        }
        catch (NutritionAssistantUnavailableException exception) when (exception.Upstream is { } upstream)
        {
            Console.WriteLine(
                $"PROBE_RESULT status={upstream.StatusCode} type={upstream.Type ?? "(none)"} code={upstream.Code ?? "(none)"}");
            return 1;
        }
        catch (NutritionAssistantUnavailableException)
        {
            Console.WriteLine("PROBE_RESULT status=(none) type=(none) code=(none) reason=unavailable_without_upstream");
            return 1;
        }
    }
}
