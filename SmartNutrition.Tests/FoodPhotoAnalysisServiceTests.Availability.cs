using System.Text.Json;
using SmartNutrition.Admin;
using SmartNutrition.Billing;
using SmartNutrition.FoodAnalysis;
using Xunit;
using static SmartNutrition.Tests.AiFeatureAvailabilityTestSupport;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 10: the access endpoint reports food photo analysis unavailable while an administrator has it off.</summary>
public partial class FoodPhotoAnalysisServiceTests
{
    private static FoodPhotoAnalysisService WithSettings(TestDatabase database, IFoodPhotoAnalysisProvider provider, IAiRuntimeSettings? settings) =>
        new(database, new RecordingStorage(), provider, new FixedTimeProvider(ClockNow), PassthroughPlanAccessLoader.Instance, settings);

    [Fact]
    public async Task Fr077_access_is_available_only_with_credentials_and_the_administrator_switch_on()
    {
        var database = await TestDatabase.CreateAsync();
        var enabled = await WithSettings(database, new FakeProvider(), new CountingRuntime(true)).GetAccessAsync(database.UserId, CancellationToken.None);
        var disabled = await WithSettings(database, new FakeProvider(), new CountingRuntime(false)).GetAccessAsync(database.UserId, CancellationToken.None);
        var noCredentials = await WithSettings(database, new UnconfiguredFoodPhotoAnalysisProvider(), new CountingRuntime(true)).GetAccessAsync(database.UserId, CancellationToken.None);
        var unreadable = await WithSettings(database, new FakeProvider(), Unreadable()).GetAccessAsync(database.UserId, CancellationToken.None);
        var noSettings = await WithSettings(database, new FakeProvider(), null).GetAccessAsync(database.UserId, CancellationToken.None);

        Assert.True(enabled.Value!.ProviderConfigured);
        Assert.False(disabled.Value!.ProviderConfigured);
        Assert.False(noCredentials.Value!.ProviderConfigured);
        Assert.False(unreadable.Value!.ProviderConfigured);
        Assert.True(noSettings.Value!.ProviderConfigured);

        var enabledJson = JsonSerializer.Serialize(enabled.Value);
        var disabledJson = JsonSerializer.Serialize(disabled.Value);
        Assert.Equal(enabledJson.Replace("\"ProviderConfigured\":true", "\"ProviderConfigured\":false"), disabledJson);
        Assert.Equal(enabled.Value.CanAnalyze, disabled.Value.CanAnalyze);
        Assert.Equal(enabled.Value.Message, disabled.Value.Message);
        Assert.DoesNotContain("gpt-4o", disabledJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fr077_analysis_keeps_the_503_when_off_or_unreadable()
    {
        var database = await TestDatabase.CreateAsync();
        foreach (var settings in new IAiRuntimeSettings[] { new CountingRuntime(false), Unreadable() })
        {
            var refused = await WithSettings(database, new FakeProvider(), settings)
                .AnalyzeAsync(database.UserId, "token", "image/jpeg", "a.jpg", TinyJpeg, CancellationToken.None);
            Assert.Equal(FoodPhotoOutcome.ProviderUnavailable, refused.Outcome);
            Assert.Equal(FoodPhotoAnalysisService.DisabledMessage, refused.Message);
        }
    }
}
