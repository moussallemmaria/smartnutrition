using System.Net;
using System.Net.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Assistant;
using Xunit;

namespace SmartNutrition.Tests;

public class NutritionAssistantUpstreamErrorTests
{
    [Theory]
    [InlineData(
        HttpStatusCode.TooManyRequests,
        """{"error":{"message":"Rate limit reached","type":"tokens","code":"rate_limit_exceeded"}}""",
        429,
        "tokens",
        "rate_limit_exceeded")]
    [InlineData(
        HttpStatusCode.TooManyRequests,
        """{"error":{"message":"You exceeded your current quota","type":"insufficient_quota","code":"insufficient_quota"}}""",
        429,
        "insufficient_quota",
        "insufficient_quota")]
    [InlineData(
        HttpStatusCode.Unauthorized,
        """{"error":{"message":"Incorrect API key","type":"invalid_request_error","code":"invalid_api_key"}}""",
        401,
        "invalid_request_error",
        "invalid_api_key")]
    [InlineData(
        HttpStatusCode.TooManyRequests,
        """{"error":{"message":"no type or code"}}""",
        429,
        null,
        null)]
    [InlineData(
        HttpStatusCode.BadGateway,
        "not-json",
        502,
        null,
        null)]
    public void Parser_extracts_only_status_type_and_code(
        HttpStatusCode status,
        string body,
        int expectedStatus,
        string? expectedType,
        string? expectedCode)
    {
        var parsed = NutritionAssistantUpstreamErrorParser.Parse(status, body);

        Assert.Equal(expectedStatus, parsed.StatusCode);
        Assert.Equal(expectedType, parsed.Type);
        Assert.Equal(expectedCode, parsed.Code);
    }

    [Fact]
    public async Task Provider_classifies_429_rate_limit_without_exposing_body_in_exception_message()
    {
        var body =
            """{"error":{"message":"Rate limit reached for gpt-4o-mini","type":"tokens","code":"rate_limit_exceeded","param":null}}""";
        var provider = CreateProvider(
            HttpStatusCode.TooManyRequests,
            body);

        var exception = await Assert.ThrowsAsync<NutritionAssistantUnavailableException>(() =>
            provider.CompleteAsync(
                new NutritionAssistantRequest(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    "How much protein in eggs?",
                    []),
                CancellationToken.None));

        Assert.Equal(
            OpenAiCompatibleNutritionAssistantProvider.ClientSafeProviderErrorMessage,
            exception.Message);
        Assert.DoesNotContain("Rate limit reached", exception.Message, StringComparison.Ordinal);
        Assert.NotNull(exception.Upstream);
        Assert.Equal(429, exception.Upstream!.Value.StatusCode);
        Assert.Equal("tokens", exception.Upstream.Value.Type);
        Assert.Equal("rate_limit_exceeded", exception.Upstream.Value.Code);
    }

    [Fact]
    public async Task Provider_classifies_429_insufficient_quota()
    {
        var body =
            """{"error":{"message":"You exceeded your current quota, please check your plan and billing details.","type":"insufficient_quota","code":"insufficient_quota"}}""";
        var provider = CreateProvider(HttpStatusCode.TooManyRequests, body);

        var exception = await Assert.ThrowsAsync<NutritionAssistantUnavailableException>(() =>
            provider.CompleteAsync(
                new NutritionAssistantRequest(Guid.NewGuid(), Guid.NewGuid(), "Calorie tip?", []),
                CancellationToken.None));

        Assert.Equal(429, exception.Upstream!.Value.StatusCode);
        Assert.Equal("insufficient_quota", exception.Upstream.Value.Type);
        Assert.Equal("insufficient_quota", exception.Upstream.Value.Code);
        Assert.Equal(
            OpenAiCompatibleNutritionAssistantProvider.ClientSafeQuotaExhaustedMessage,
            exception.Message);
        Assert.DoesNotContain("sk-", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Quota_exhausted_codes_use_billing_message()
    {
        var exhausted = new NutritionAssistantUpstreamError(
            429,
            "insufficient_quota",
            "credit_balance_exhausted");

        Assert.True(OpenAiCompatibleNutritionAssistantProvider.IsQuotaExhausted(exhausted));
        Assert.Equal(
            OpenAiCompatibleNutritionAssistantProvider.ClientSafeQuotaExhaustedMessage,
            OpenAiCompatibleNutritionAssistantProvider.ClientSafeMessage(exhausted));
    }

    private static OpenAiCompatibleNutritionAssistantProvider CreateProvider(
        HttpStatusCode status,
        string body)
    {
        var handler = new FixedHandler(status, body);
        var factory = new FixedFactory(handler);
        var options = Options.Create(new NutritionAssistantOptions
        {
            Endpoint = "https://api.openai.com/v1/chat/completions",
            ApiKey = "sk-test-not-a-real-key-for-unit-tests",
            Model = "gpt-4o-mini",
            TimeoutSeconds = 5
        });
        return new OpenAiCompatibleNutritionAssistantProvider(
            factory,
            options,
            NullLogger<OpenAiCompatibleNutritionAssistantProvider>.Instance);
    }

    private sealed class FixedFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class FixedHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            // Ensure the unit test never asserts on Authorization material.
            Assert.NotNull(request.Headers.Authorization);
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body)
            });
        }
    }
}
