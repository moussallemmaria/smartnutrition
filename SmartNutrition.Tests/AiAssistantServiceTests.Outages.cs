using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Assistant;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>NFR-008: the real assistant provider against a broken AI service.</summary>
public partial class AiAssistantServiceTests
{
    [Theory]
    [MemberData(nameof(ExternalServiceOutages.Cases), MemberType = typeof(ExternalServiceOutages))]
    public async Task Nfr008_an_ai_outage_gives_a_clear_message_and_keeps_the_earlier_conversation(string outage)
    {
        var database = await TestDatabase.CreateAsync();
        var before = await database.CreateService(new FakeProvider())
            .AskAsync(database.UserId, null, "How much protein is in eggs?", CancellationToken.None);
        var broken = database.CreateService(new OpenAiCompatibleNutritionAssistantProvider(
            ExternalServiceOutages.Factory(outage),
            Options.Create(new NutritionAssistantOptions
            {
                Endpoint = "https://ai.example.test/v1/chat/completions",
                ApiKey = "test-only",
                Model = "test",
                TimeoutSeconds = 5
            }),
            NullLogger<OpenAiCompatibleNutritionAssistantProvider>.Instance));

        var result = await broken.AskAsync(
            database.UserId, before.Value!.ConversationId, "And how much fiber is in beans?", CancellationToken.None);

        Assert.Equal(AssistantOutcome.ProviderUnavailable, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.DoesNotContain("<html", result.Message);
        await using var db = database.CreateContext();
        Assert.Equal(2, await db.AiMessages.CountAsync());
        Assert.Equal(1, await db.AiConversations.CountAsync());
        var after = await broken.GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(before.Value.Access.Remaining, after.Value!.Remaining);
    }
}
