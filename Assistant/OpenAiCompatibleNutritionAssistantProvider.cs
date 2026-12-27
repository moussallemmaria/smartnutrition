using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace SmartNutrition.Assistant;

public sealed class NutritionAssistantOptions
{
    public const string SectionName = "NutritionAssistant";

    /// <summary>OpenAI-compatible chat completions URL.</summary>
    public string? Endpoint { get; set; }

    /// <summary>Server-only API key. Never sent to Expo.</summary>
    public string? ApiKey { get; set; }

    public string Model { get; set; } = "gpt-4o-mini";

    public int TimeoutSeconds { get; set; } = 45;

    /// <summary>FR-077 Part 10: further models an administrator may choose (besides <see cref="Model"/>).</summary>
    public List<string> AllowedModels { get; set; } = [];
}

/// <summary>
/// Live OpenAI-compatible chat completions when Endpoint and ApiKey are set.
/// </summary>
public sealed class OpenAiCompatibleNutritionAssistantProvider : INutritionAssistantProvider
{
    public const string ClientSafeProviderErrorMessage =
        "The AI nutrition assistant provider returned an error.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly NutritionAssistantOptions _options;
    private readonly ILogger<OpenAiCompatibleNutritionAssistantProvider> _logger;

    public OpenAiCompatibleNutritionAssistantProvider(
        IHttpClientFactory httpClientFactory,
        IOptions<NutritionAssistantOptions> options,
        ILogger<OpenAiCompatibleNutritionAssistantProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.Endpoint)
        && !string.IsNullOrWhiteSpace(_options.ApiKey);

    public async Task<NutritionAssistantResult> CompleteAsync(
        NutritionAssistantRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            throw new NutritionAssistantUnavailableException(
                "The AI nutrition assistant provider is not configured.");
        }

        var messages = new List<ChatMessageDto>
        {
            new()
            {
                Role = "system",
                Content =
                    "You are SmartNutrition's nutrition assistant. Answer only questions about "
                    + "nutrition, food, calories, macronutrients, meal planning, recipes, water, "
                    + "dietary preferences, and the user's nutrition plan. Be concise and practical. "
                    + "Do not give medical diagnoses. If the question is not about nutrition, reply with exactly "
                    + NutritionAssistantScope.ModelRefusalMarker + " and nothing else."
                    + (request.UserContext?.ToPromptText() is { Length: > 0 } restrictions ? " " + restrictions : string.Empty)
            }
        };
        foreach (var item in request.History)
        {
            messages.Add(new ChatMessageDto
            {
                Role = string.Equals(item.Sender, "Assistant", StringComparison.Ordinal)
                    ? "assistant"
                    : "user",
                Content = item.Body
            });
        }

        messages.Add(new ChatMessageDto { Role = "user", Content = request.UserMessage });

        using var http = _httpClientFactory.CreateClient(nameof(OpenAiCompatibleNutritionAssistantProvider));
        // FR-077 Part 10: an administrator's timeout and model apply per request (no restart needed).
        var timeoutSeconds = request.Runtime?.TimeoutSeconds ?? _options.TimeoutSeconds;
        if (timeoutSeconds > 0)
        {
            http.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _options.Endpoint);
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        httpRequest.Content = JsonContent.Create(
            new ChatCompletionRequest
            {
                Model = request.Runtime?.Model ?? _options.Model,
                Messages = messages,
                Temperature = 0.4
            },
            options: JsonOptions);

        using var response = await http.SendAsync(httpRequest, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // Read once for classification only; never log the body or Authorization.
            var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var upstream = NutritionAssistantUpstreamErrorParser.Parse(response.StatusCode, errorBody);
            _logger.LogWarning(
                "Nutrition assistant provider HTTP failure. Status={StatusCode} Type={ErrorType} Code={ErrorCode}",
                upstream.StatusCode,
                upstream.Type ?? "(none)",
                upstream.Code ?? "(none)");
            throw new NutritionAssistantUnavailableException(ClientSafeProviderErrorMessage, upstream);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        ChatCompletionResponse? payload;
        try
        {
            payload = await JsonSerializer.DeserializeAsync<ChatCompletionResponse>(
                stream,
                JsonOptions,
                cancellationToken);
        }
        catch (JsonException)
        {
            // NFR-008: for example a maintenance page sent with status 200.
            _logger.LogWarning("Nutrition assistant provider returned an unreadable answer.");
            throw new NutritionAssistantUnavailableException(ClientSafeProviderErrorMessage);
        }

        var text = payload?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new NutritionAssistantUnavailableException(
                "The AI nutrition assistant provider returned an empty answer.");
        }

        return new NutritionAssistantResult(text, IsLiveProvider: true, ProviderName: "OpenAICompatible");
    }

    private sealed class ChatCompletionRequest
    {
        public string Model { get; set; } = string.Empty;
        public List<ChatMessageDto> Messages { get; set; } = [];
        public double Temperature { get; set; }
    }

    private sealed class ChatMessageDto
    {
        public string Role { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
    }

    private sealed class ChatCompletionResponse
    {
        public List<ChoiceDto>? Choices { get; set; }
    }

    private sealed class ChoiceDto
    {
        public ChatMessageDto? Message { get; set; }
    }
}
