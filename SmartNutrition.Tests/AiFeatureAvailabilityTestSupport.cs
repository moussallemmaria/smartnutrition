using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using SmartNutrition.Admin;
using SmartNutrition.Assistant;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 10: administrator settings stand-ins for the user-facing availability tests.</summary>
internal static class AiFeatureAvailabilityTestSupport
{
    public sealed class CountingRuntime(bool enabled) : IAiRuntimeSettings
    {
        public int Reads { get; private set; }

        public Task<AiFeatureRuntime> GetAsync(string feature, CancellationToken cancellationToken)
        {
            Reads++;
            // A model and timeout are set on purpose: the access response must not reveal them.
            return Task.FromResult(new AiFeatureRuntime(enabled, "gpt-4o-secret-choice", 17));
        }
    }

    /// <summary>The real reader over a trusted database that is down: the fail-safe treats the feature as off.</summary>
    public static IAiRuntimeSettings Unreadable() => new AiRuntimeSettings(
        new DownTrusted(),
        new AiModelCatalog(Options.Create(new NutritionAssistantOptions()), Options.Create(new FoodPhotoAnalysisOptions())),
        NullLogger<AiRuntimeSettings>.Instance);

    private sealed class DownTrusted : ITrustedDatabase
    {
        public bool IsConfigured => true;
        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) => throw new NpgsqlException("down");
    }
}
