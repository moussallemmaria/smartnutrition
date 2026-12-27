using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Assistant;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-023: the provider is told to answer an off-topic question with exactly the refusal marker, and only a reply
/// that is the whole marker is recognised as a refusal. A stub HTTP handler stands in for OpenAI; no real call is made.
/// </summary>
public sealed class NutritionAssistantRefusalMarkerTests
{
    [Fact]
    public async Task Provider_prompt_asks_for_exactly_the_marker_and_nothing_else()
    {
        var handler = new CapturingHandler("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"OFF_TOPIC\"}}]}");
        var provider = new OpenAiCompatibleNutritionAssistantProvider(
            new FixedFactory(handler),
            Options.Create(new NutritionAssistantOptions
            {
                Endpoint = "https://ai.test.invalid/v1/chat/completions",
                ApiKey = "key-test",
                Model = "model-test",
                TimeoutSeconds = 5,
            }),
            NullLogger<OpenAiCompatibleNutritionAssistantProvider>.Instance);

        var result = await provider.CompleteAsync(
            new NutritionAssistantRequest(Guid.NewGuid(), Guid.NewGuid(), "Who is Haifa wehbe", []),
            default);

        var system = Assert.Single(handler.SystemPrompts);
        Assert.Contains("If the question is not about nutrition, reply with exactly OFF_TOPIC and nothing else.", system);
        Assert.Equal("OFF_TOPIC", result.Body.Trim());
    }

    [Theory]
    [InlineData("OFF_TOPIC", true)]
    [InlineData("off_topic", true)]
    [InlineData(" Off_Topic. ", true)]
    [InlineData("\"OFF_TOPIC\"", true)]
    [InlineData("'OFF_TOPIC'", true)]
    [InlineData("`OFF_TOPIC`", true)]
    [InlineData("**OFF_TOPIC**", true)]
    [InlineData("“OFF_TOPIC”", true)]
    [InlineData("OFF_TOPIC!", true)]
    [InlineData("OFF_TOPIC aside, lentils are rich in protein.", false)]
    [InlineData("This is OFF_TOPIC", false)]
    [InlineData("OFF TOPIC", false)]
    [InlineData("I can only help with nutrition topics.", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_the_whole_marker_is_a_refusal(string? reply, bool expected) =>
        Assert.Equal(expected, NutritionAssistantScope.IsModelRefusal(reply));

    private sealed class FixedFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class CapturingHandler(string body) : HttpMessageHandler
    {
        public List<string> SystemPrompts { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var payload = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            foreach (var message in payload["messages"]!.AsArray())
            {
                if ((string?)message!["role"] == "system")
                {
                    SystemPrompts.Add((string)message["content"]!);
                }
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }
}
