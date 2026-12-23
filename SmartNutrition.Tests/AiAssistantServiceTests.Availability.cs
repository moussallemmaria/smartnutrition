using System.Text.Json;
using SmartNutrition.Admin;
using SmartNutrition.Assistant;
using SmartNutrition.Billing;
using Xunit;
using static SmartNutrition.Tests.AiFeatureAvailabilityTestSupport;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 10: the access endpoint reports the assistant unavailable while an administrator has it off.</summary>
public partial class AiAssistantServiceTests
{
    private static AiAssistantService WithSettings(TestDatabase database, INutritionAssistantProvider provider, IAiRuntimeSettings? settings) =>
        new(database, provider, new FixedTimeProvider(ClockNow), PassthroughPlanAccessLoader.Instance, settings);

    [Fact]
    public async Task Fr077_access_is_available_only_with_credentials_and_the_administrator_switch_on()
    {
        var database = await TestDatabase.CreateAsync();
        var enabled = await WithSettings(database, new FakeProvider(), new CountingRuntime(true)).GetAccessAsync(database.UserId, CancellationToken.None);
        var disabled = await WithSettings(database, new FakeProvider(), new CountingRuntime(false)).GetAccessAsync(database.UserId, CancellationToken.None);
        var noCredentials = await WithSettings(database, new UnconfiguredNutritionAssistantProvider(), new CountingRuntime(true)).GetAccessAsync(database.UserId, CancellationToken.None);
        var unreadable = await WithSettings(database, new FakeProvider(), Unreadable()).GetAccessAsync(database.UserId, CancellationToken.None);
        var noSettings = await WithSettings(database, new FakeProvider(), null).GetAccessAsync(database.UserId, CancellationToken.None);

        Assert.True(enabled.Value!.ProviderConfigured);
        Assert.False(disabled.Value!.ProviderConfigured);
        Assert.False(noCredentials.Value!.ProviderConfigured);
        Assert.False(unreadable.Value!.ProviderConfigured);
        Assert.True(noSettings.Value!.ProviderConfigured); // without the settings service: unchanged behaviour

        // Same contract and plan values; only availability differs, and nothing about the settings is exposed.
        var enabledJson = JsonSerializer.Serialize(enabled.Value);
        var disabledJson = JsonSerializer.Serialize(disabled.Value);
        Assert.Equal(enabledJson.Replace("\"ProviderConfigured\":true", "\"ProviderConfigured\":false"), disabledJson);
        Assert.Equal(enabled.Value.CanAsk, disabled.Value.CanAsk);
        Assert.Equal(enabled.Value.Message, disabled.Value.Message);
        Assert.DoesNotContain("gpt-4o", disabledJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fr077_a_question_reads_the_settings_once_and_keeps_the_503_when_off_or_unreadable()
    {
        var database = await TestDatabase.CreateAsync();
        var provider = new FakeProvider();
        var runtime = new CountingRuntime(true);
        var answered = await WithSettings(database, provider, runtime).AskAsync(database.UserId, null, "Snack ideas with protein?", CancellationToken.None);
        Assert.Equal(AssistantOutcome.Success, answered.Outcome);
        Assert.True(answered.Value!.Access.ProviderConfigured);
        Assert.Equal(1, runtime.Reads); // one read per request, shared by the gate and the access summary
        Assert.Equal("gpt-4o-secret-choice", provider.LastRequest!.Runtime!.Model);

        foreach (var settings in new IAiRuntimeSettings[] { new CountingRuntime(false), Unreadable() })
        {
            var refused = await WithSettings(database, provider, settings).AskAsync(database.UserId, null, "Snack ideas with protein?", CancellationToken.None);
            Assert.Equal(AssistantOutcome.ProviderUnavailable, refused.Outcome);
            Assert.Equal(AiAssistantService.DisabledMessage, refused.Message);
        }

        Assert.Equal(1, provider.Calls);
    }
}
