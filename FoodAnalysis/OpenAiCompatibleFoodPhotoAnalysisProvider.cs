using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartNutrition.Assistant;

namespace SmartNutrition.FoodAnalysis;

/// <summary>
/// Vision analysis via OpenAI-compatible chat completions with image_url content parts.
/// Reuses NutritionAssistant Endpoint/ApiKey/Model unless FoodPhotoAnalysis overrides are set.
/// </summary>
public sealed class FoodPhotoAnalysisOptions
{
    public const string SectionName = "FoodPhotoAnalysis";

    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public string? Model { get; set; }
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>FR-077 Part 10: further models an administrator may choose (besides <see cref="Model"/>).</summary>
    public List<string> AllowedModels { get; set; } = [];
}

public sealed class OpenAiCompatibleFoodPhotoAnalysisProvider : IFoodPhotoAnalysisProvider
{
    public const string ClientSafeProviderErrorMessage =
        "The food photo analysis provider returned an error.";

    public const string ClientSafeQuotaExhaustedMessage =
        "Food photo analysis can't run because the AI provider has no remaining credits. Add OpenAI billing credits for the API key on the server, then try again.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly JsonSerializerOptions ResultJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _endpoint;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly int _timeoutSeconds;
    private readonly ILogger<OpenAiCompatibleFoodPhotoAnalysisProvider> _logger;

    public OpenAiCompatibleFoodPhotoAnalysisProvider(
        IHttpClientFactory httpClientFactory,
        string endpoint,
        string apiKey,
        string model,
        int timeoutSeconds,
        ILogger<OpenAiCompatibleFoodPhotoAnalysisProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _endpoint = endpoint;
        _apiKey = apiKey;
        _model = model;
        _timeoutSeconds = timeoutSeconds;
        _logger = logger;
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_endpoint) && !string.IsNullOrWhiteSpace(_apiKey);

    public async Task<FoodPhotoAnalysisProviderResult> AnalyzeAsync(
        FoodPhotoAnalysisProviderRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            throw new FoodPhotoAnalysisUnavailableException(
                "The food photo analysis provider is not configured.");
        }

        var dataUrl =
            $"data:{request.ContentType};base64,{Convert.ToBase64String(request.ImageBytes.Span)}";

        var payload = new ChatCompletionRequest
        {
            Model = request.Model ?? _model, // FR-077 Part 10: the administrator's model, per request
            Temperature = 0.2,
            ResponseFormat = new ResponseFormatDto { Type = "json_object" },
            Messages =
            [
                new ChatMessageDto
                {
                    Role = "system",
                    Content =
                    [
                        new ContentPartDto
                        {
                            Type = "text",
                            Text =
                                "You are SmartNutrition's food photo analyst. Identify likely food items "
                                + "in the image and estimate portion size in grams plus calories, protein_g, "
                                + "carbs_g, and fat_g for each item. Reply with JSON only: "
                                + "{\"items\":[{\"description\":\"string\",\"quantity_grams\":number|null,"
                                + "\"estimated_calories\":number|null,\"protein_g\":number|null,"
                                + "\"carbs_g\":number|null,\"fat_g\":number|null}]}. "
                                + "If no food is visible, return {\"items\":[]}."
                        }
                    ]
                },
                new ChatMessageDto
                {
                    Role = "user",
                    Content =
                    [
                        new ContentPartDto
                        {
                            Type = "text",
                            Text = "Analyze this food photograph for nutritional estimates."
                        },
                        new ContentPartDto
                        {
                            Type = "image_url",
                            ImageUrl = new ImageUrlDto { Url = dataUrl }
                        }
                    ]
                }
            ]
        };

        using var http = _httpClientFactory.CreateClient(nameof(OpenAiCompatibleFoodPhotoAnalysisProvider));
        var timeoutSeconds = request.TimeoutSeconds ?? _timeoutSeconds;
        if (timeoutSeconds > 0)
        {
            http.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        httpRequest.Content = JsonContent.Create(payload, options: JsonOptions);

        using var response = await http.SendAsync(httpRequest, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var upstream = NutritionAssistantUpstreamErrorParser.Parse(response.StatusCode, errorBody);
            _logger.LogWarning(
                "Food photo analysis provider HTTP failure. Status={StatusCode} Type={ErrorType} Code={ErrorCode}",
                upstream.StatusCode,
                upstream.Type ?? "(none)",
                upstream.Code ?? "(none)");
            throw new FoodPhotoAnalysisUnavailableException(ClientSafeMessage(upstream), upstream);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        ChatCompletionResponse? completion;
        try
        {
            completion = await JsonSerializer.DeserializeAsync<ChatCompletionResponse>(
                stream,
                JsonOptions,
                cancellationToken);
        }
        catch (JsonException)
        {
            // NFR-008: for example a maintenance page sent with status 200.
            _logger.LogWarning("Food photo analysis provider returned an unreadable answer.");
            throw new FoodPhotoAnalysisUnavailableException(ClientSafeProviderErrorMessage);
        }

        var text = completion?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FoodPhotoAnalysisUnavailableException(
                "The food photo analysis provider returned an empty answer.");
        }

        AnalysisPayload? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<AnalysisPayload>(text, ResultJsonOptions);
        }
        catch (JsonException)
        {
            throw new FoodPhotoAnalysisUnavailableException(
                "The food photo analysis provider returned an unreadable answer.");
        }

        var items = (parsed?.Items ?? [])
            .Where(item => !string.IsNullOrWhiteSpace(item.Description))
            .Select(item => new FoodPhotoDetectedItem(
                item.Description!.Trim(),
                item.QuantityGrams,
                item.EstimatedCalories,
                item.ProteinG,
                item.CarbsG,
                item.FatG))
            .Take(20)
            .ToList();

        return new FoodPhotoAnalysisProviderResult(items, IsLiveProvider: true, ProviderName: "OpenAICompatibleVision");
    }

    public static string ClientSafeMessage(NutritionAssistantUpstreamError upstream) =>
        IsQuotaExhausted(upstream) ? ClientSafeQuotaExhaustedMessage : ClientSafeProviderErrorMessage;

    public static bool IsQuotaExhausted(NutritionAssistantUpstreamError upstream)
    {
        static bool Matches(string? value, string needle) =>
            !string.IsNullOrWhiteSpace(value)
            && value.Contains(needle, StringComparison.OrdinalIgnoreCase);

        return Matches(upstream.Type, "insufficient_quota")
            || Matches(upstream.Code, "insufficient_quota")
            || Matches(upstream.Code, "credit_balance_exhausted");
    }

    private sealed class ChatCompletionRequest
    {
        public string Model { get; set; } = string.Empty;
        public List<ChatMessageDto> Messages { get; set; } = [];
        public double Temperature { get; set; }
        public ResponseFormatDto? ResponseFormat { get; set; }
    }

    private sealed class ResponseFormatDto
    {
        public string Type { get; set; } = "json_object";
    }

    private sealed class ChatMessageDto
    {
        public string Role { get; set; } = string.Empty;
        public List<ContentPartDto> Content { get; set; } = [];
    }

    private sealed class ContentPartDto
    {
        public string Type { get; set; } = string.Empty;
        public string? Text { get; set; }
        public ImageUrlDto? ImageUrl { get; set; }
    }

    private sealed class ImageUrlDto
    {
        public string Url { get; set; } = string.Empty;
    }

    private sealed class ChatCompletionResponse
    {
        public List<ChoiceDto>? Choices { get; set; }
    }

    private sealed class ChoiceDto
    {
        public ChoiceMessageDto? Message { get; set; }
    }

    private sealed class ChoiceMessageDto
    {
        public string? Content { get; set; }
    }

    private sealed class AnalysisPayload
    {
        public List<AnalysisItemDto>? Items { get; set; }
    }

    private sealed class AnalysisItemDto
    {
        public string? Description { get; set; }
        public decimal? QuantityGrams { get; set; }
        public decimal? EstimatedCalories { get; set; }
        public decimal? ProteinG { get; set; }
        public decimal? CarbsG { get; set; }
        public decimal? FatG { get; set; }
    }
}
