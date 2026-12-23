using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using SmartNutrition.Assistant;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;

namespace SmartNutrition.Assessments;

// FR-006. Off unless BodyAssessmentAnalysis:Enabled is true. Endpoint, ApiKey and Model fall
// back to FoodPhotoAnalysis:* and then NutritionAssistant:* (the existing vision credentials).
public sealed class BodyAssessmentAnalysisOptions
{
    public const string SectionName = "BodyAssessmentAnalysis";

    public bool Enabled { get; set; }
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public string? Model { get; set; }
    public int TimeoutSeconds { get; set; } = 90;

    // Shown in the consent step so the user knows who receives the photographs and where they are processed.
    public string ProviderDisplayName { get; set; } = "OpenAI";
    public string ProviderCountry { get; set; } = "the United States";
}

// Sends the user's own Front/Side/Back photographs to an OpenAI-compatible vision model
// (chat completions with image_url parts, as FR-040 food photo analysis does) and validates
// the JSON answer strictly. Never logs image bytes, data URLs, Storage paths or the API key.
public sealed class OpenAiCompatibleBodyAssessmentAiProvider : IBodyAssessmentAiProvider
{
    public const string ProviderName = "OpenAICompatibleVision";
    public const string ClientSafeProviderErrorMessage =
        "The AI body assessment provider is unavailable right now. No estimate was saved. Try again later.";
    public const string ClientSafeTimeoutMessage =
        "The AI body assessment took too long. No estimate was saved. Try again.";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _endpoint;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly int _timeoutSeconds;
    private readonly ILogger<OpenAiCompatibleBodyAssessmentAiProvider> _logger;

    public OpenAiCompatibleBodyAssessmentAiProvider(
        IHttpClientFactory httpClientFactory,
        string endpoint,
        string apiKey,
        string model,
        int timeoutSeconds,
        ILogger<OpenAiCompatibleBodyAssessmentAiProvider> logger)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(model))
        {
            throw new ArgumentException("Endpoint, API key and model are required.");
        }

        _httpClientFactory = httpClientFactory;
        _endpoint = endpoint;
        _apiKey = apiKey;
        _model = model;
        _timeoutSeconds = timeoutSeconds > 0 ? timeoutSeconds : 90;
        _logger = logger;
    }

    public bool SendsPhotosToExternalProvider => true;

    public async Task<BodyAssessmentAiResult> AnalyzeAsync(
        BodyAssessmentAiRequest request,
        CancellationToken cancellationToken)
    {
        var photos = (request.Photos ?? [])
            .Where(photo => DomainRules.BodyViews.All.Contains(photo.View, StringComparer.Ordinal) && !photo.Bytes.IsEmpty)
            .GroupBy(photo => photo.View, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(photo => Array.IndexOf(DomainRules.BodyViews.All, photo.View))
            .ToList();
        if (photos.Count == 0)
        {
            throw new BodyAssessmentAnalysisNotUsableException(
                "Upload at least one Front, Side or Back photo before running the AI assessment.");
        }

        var payload = BuildPayload(_model, photos);

        using var http = _httpClientFactory.CreateClient(nameof(OpenAiCompatibleBodyAssessmentAiProvider));
        http.Timeout = TimeSpan.FromSeconds(_timeoutSeconds);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        httpRequest.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");

        string? text;
        try
        {
            using var response = await http.SendAsync(httpRequest, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                var upstream = NutritionAssistantUpstreamErrorParser.Parse(response.StatusCode, errorBody);
                _logger.LogWarning(
                    "Body assessment provider HTTP failure. Status={StatusCode} Type={ErrorType} Code={ErrorCode}",
                    upstream.StatusCode,
                    upstream.Type ?? "(none)",
                    upstream.Code ?? "(none)");
                throw new BodyAssessmentAnalysisUnavailableException(
                    OpenAiCompatibleFoodPhotoAnalysisProvider.IsQuotaExhausted(upstream)
                        ? "The AI body assessment can't run because the AI provider has no remaining credits. No estimate was saved."
                        : ClientSafeProviderErrorMessage);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            text = ReadMessageContent(body);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Body assessment provider timed out after {TimeoutSeconds}s.", _timeoutSeconds);
            throw new BodyAssessmentAnalysisUnavailableException(ClientSafeTimeoutMessage);
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning("Body assessment provider request failed: {ErrorType}", exception.GetType().Name);
            throw new BodyAssessmentAnalysisUnavailableException(ClientSafeProviderErrorMessage);
        }

        var estimate = BodyAssessmentEstimateParser.Parse(text, photos.Select(photo => photo.View).ToList());
        var summary = BodyAssessmentEstimateParser.FormatSummary(estimate, photos.Select(photo => photo.View).ToList());
        return new BodyAssessmentAiResult(summary, IsSimulated: false)
        {
            Estimate = estimate,
            ProviderName = ProviderName
        };
    }

    internal const string SystemPrompt =
        "You are SmartNutrition's body assessment assistant. An adult user uploaded their own photographs "
        + "(labelled Front, Side and/or Back) and asked for a cautious, non-judgmental visual wellness estimate. "
        + "Rules: never diagnose, never name or suggest medical conditions, never comment on attractiveness, "
        + "never identify the person, and never guess age, ethnicity or identity. Do not give a single exact "
        + "body-fat number. Give body_fat_percent_range only when the body outline is clearly visible in at least "
        + "one usable view; it must be at least 4 percentage points wide; otherwise set it to null. Confidence "
        + "must be \"low\" or \"medium\". If an image does not show one person's body, is too dark, blurry, "
        + "cropped or obstructed, mark that view unusable with a short issue. If no view is usable set status to "
        + "\"insufficient_images\". If the person may be under 18 or you cannot help, set status to \"refused\". "
        + "Reply with JSON only: {\"status\":\"ok\"|\"insufficient_images\"|\"refused\","
        + "\"reason\":string|null,"
        + "\"image_quality\":[{\"view\":\"Front\"|\"Side\"|\"Back\",\"usable\":boolean,\"issue\":string|null}],"
        + "\"body_fat_percent_range\":{\"low\":number,\"high\":number}|null,"
        + "\"body_composition_notes\":string|null,"
        + "\"visible_characteristics\":[string],"
        + "\"confidence\":\"low\"|\"medium\","
        + "\"limitations\":[string]}.";

    internal static JsonObject BuildPayload(string model, IReadOnlyList<BodyAssessmentPhoto> photos)
    {
        var views = photos.Select(photo => photo.View).ToList();
        var missing = DomainRules.BodyViews.All.Where(view => !views.Contains(view, StringComparer.Ordinal)).ToList();
        var userContent = new JsonArray
        {
            new JsonObject
            {
                ["type"] = "text",
                ["text"] = "Views provided: " + string.Join(", ", views)
                    + (missing.Count == 0 ? "." : ". Views not provided: " + string.Join(", ", missing) + ".")
                    + " Each image is preceded by its view label."
            }
        };
        foreach (var photo in photos)
        {
            userContent.Add(new JsonObject { ["type"] = "text", ["text"] = "View: " + photo.View });
            userContent.Add(new JsonObject
            {
                ["type"] = "image_url",
                ["image_url"] = new JsonObject
                {
                    ["url"] = $"data:{photo.ContentType};base64,{Convert.ToBase64String(photo.Bytes.Span)}"
                }
            });
        }

        return new JsonObject
        {
            ["model"] = model,
            ["temperature"] = 0.1,
            // Ask the provider not to keep this completion (OpenAI chat completions "store").
            ["store"] = false,
            ["response_format"] = new JsonObject { ["type"] = "json_object" },
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = SystemPrompt },
                new JsonObject { ["role"] = "user", ["content"] = userContent }
            }
        };
    }

    private static string? ReadMessageContent(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var message = document.RootElement.GetProperty("choices")[0].GetProperty("message");
            if (message.TryGetProperty("refusal", out var refusal)
                && refusal.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(refusal.GetString()))
            {
                throw new BodyAssessmentAnalysisNotUsableException(
                    "The AI provider declined to assess these photos. No estimate was saved.");
            }

            return message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String
                ? content.GetString()
                : null;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or IndexOutOfRangeException or InvalidOperationException)
        {
            throw new BodyAssessmentAnalysisUnavailableException(
                "The AI body assessment provider returned an unreadable answer. No estimate was saved.");
        }
    }
}

// Validates the model's JSON. Anything unsupported is dropped, never filled in.
public static class BodyAssessmentEstimateParser
{
    public const string FixedLimitation =
        "AI visual estimate from photographs only. It is not a medical, clinical or laboratory measurement and may be inaccurate.";

    private const int MaxTextLength = 280;
    private const int MaxItems = 6;

    // Medical, diagnostic or appearance-judging wording is not shown to the user.
    private static readonly Regex Disallowed = new(
        @"\b(diagnos\w*|disease\w*|disorder\w*|syndrome\w*|obes\w*|overweight|underweight|anorexi\w*|bulimi\w*|diabet\w*|cancer\w*|tumou?r\w*|scoliosis|lipedema|lymphedema|gynecomastia|pregnan\w*|attractive\w*|unattractive|ugly|beautiful|sexy)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static BodyAssessmentEstimate Parse(string? text, IReadOnlyList<string> sentViews)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new BodyAssessmentAnalysisUnavailableException(
                "The AI body assessment provider returned an empty answer. No estimate was saved.");
        }

        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(text);
            root = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new BodyAssessmentAnalysisUnavailableException(
                "The AI body assessment provider returned an unreadable answer. No estimate was saved.");
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new BodyAssessmentAnalysisUnavailableException(
                "The AI body assessment provider returned an unreadable answer. No estimate was saved.");
        }

        var status = ReadString(root, "status")?.ToLowerInvariant();
        if (status is not ("ok" or "insufficient_images" or "refused"))
        {
            throw new BodyAssessmentAnalysisUnavailableException(
                "The AI body assessment provider returned an unreadable answer. No estimate was saved.");
        }

        var quality = ReadQuality(root, sentViews);
        if (status == "refused")
        {
            throw new BodyAssessmentAnalysisNotUsableException(
                "The AI provider declined to assess these photos. No estimate was saved.");
        }

        var usableViews = quality.Where(item => item.Usable).Select(item => item.View).ToList();
        if (status == "insufficient_images" || usableViews.Count == 0)
        {
            var issues = quality.Where(item => !item.Usable)
                .Select(item => item.Issue is null ? item.View : $"{item.View}: {item.Issue}")
                .ToList();
            throw new BodyAssessmentAnalysisNotUsableException(
                "The photos could not be assessed"
                + (issues.Count == 0 ? "." : " (" + string.Join("; ", issues) + ").")
                + " Retake them in good light, showing your whole body, and try again. No estimate was saved.");
        }

        var limitations = new List<string> { FixedLimitation };
        double? low = null;
        double? high = null;
        if (root.TryGetProperty("body_fat_percent_range", out var range) && range.ValueKind == JsonValueKind.Object)
        {
            var candidateLow = ReadNumber(range, "low");
            var candidateHigh = ReadNumber(range, "high");
            if (candidateLow is { } l && candidateHigh is { } h
                && l >= 3 && h <= 60 && h - l >= 3 && h - l <= 15)
            {
                low = Math.Round(l);
                high = Math.Round(h);
            }
            else
            {
                limitations.Add("No body-fat range is shown because the AI estimate was not well supported.");
            }
        }
        else
        {
            limitations.Add("The AI could not support a body-fat range from these photos.");
        }

        var notes = Clean(ReadString(root, "body_composition_notes"));
        var characteristics = ReadStrings(root, "visible_characteristics");
        limitations.AddRange(ReadStrings(root, "limitations"));

        var missing = DomainRules.BodyViews.All.Where(view => !usableViews.Contains(view, StringComparer.Ordinal)).ToList();
        if (missing.Count > 0)
        {
            limitations.Add("Not assessed: " + string.Join(", ", missing) + " view. Estimates are less reliable without all three views.");
        }

        // Medium confidence only with all three views usable; otherwise low.
        var confidence = ReadString(root, "confidence")?.ToLowerInvariant() == "medium" && missing.Count == 0
            ? "medium"
            : "low";

        if (low is null && notes is null && characteristics.Count == 0)
        {
            throw new BodyAssessmentAnalysisNotUsableException(
                "The AI could not produce a supported estimate from these photos. Retake them and try again. No estimate was saved.");
        }

        return new BodyAssessmentEstimate
        {
            BodyFatPercentLow = low,
            BodyFatPercentHigh = high,
            BodyCompositionNotes = notes,
            VisibleCharacteristics = characteristics,
            Confidence = confidence,
            Limitations = limitations.Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxItems + 2).ToList(),
            ImageQuality = quality
        };
    }

    // Stored as EstimateSummary (FR-007 completion marker, FR-008 comparison text).
    public static string FormatSummary(BodyAssessmentEstimate estimate, IReadOnlyList<string> sentViews)
    {
        var lines = new List<string> { "AI ESTIMATE — not a medical or laboratory measurement." };
        lines.Add(estimate.BodyFatPercentLow is { } low && estimate.BodyFatPercentHigh is { } high
            ? $"Estimated body fat: {low:0}–{high:0}% (confidence: {estimate.Confidence})."
            : $"Estimated body fat: not estimated (confidence: {estimate.Confidence}).");
        if (estimate.BodyCompositionNotes is not null)
        {
            lines.Add("Body composition: " + estimate.BodyCompositionNotes);
        }

        if (estimate.VisibleCharacteristics.Count > 0)
        {
            lines.Add("Visible characteristics: " + string.Join("; ", estimate.VisibleCharacteristics) + ".");
        }

        lines.Add("Views analyzed: " + string.Join(", ", estimate.ImageQuality.Where(item => item.Usable).Select(item => item.View)) + ".");
        lines.Add("Limitations: " + string.Join(" ", estimate.Limitations));
        return string.Join("\n", lines);
    }

    private static List<BodyAssessmentViewQuality> ReadQuality(JsonElement root, IReadOnlyList<string> sentViews)
    {
        var reported = new Dictionary<string, BodyAssessmentViewQuality>(StringComparer.Ordinal);
        if (root.TryGetProperty("image_quality", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var view = ReadString(item, "view");
                var match = sentViews.FirstOrDefault(sent => string.Equals(sent, view, StringComparison.OrdinalIgnoreCase));
                if (match is null || reported.ContainsKey(match))
                {
                    continue;
                }

                var usable = item.TryGetProperty("usable", out var flag) && flag.ValueKind == JsonValueKind.True;
                reported[match] = new BodyAssessmentViewQuality(match, usable, Clean(ReadString(item, "issue")));
            }
        }

        // A sent view the model did not report on is not counted as assessed.
        return sentViews
            .Select(view => reported.TryGetValue(view, out var value)
                ? value
                : new BodyAssessmentViewQuality(view, false, "not assessed by the AI"))
            .ToList();
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static double? ReadNumber(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var number) && double.IsFinite(number)
            ? number
            : null;

    private static List<string> ReadStrings(JsonElement root, string name) =>
        root.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => Clean(item.GetString()))
                .OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxItems)
                .ToList()
            : [];

    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = Regex.Replace(value.Trim(), @"\s+", " ");
        if (Disallowed.IsMatch(text) || text.Contains("simulated", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return text.Length <= MaxTextLength ? text : text[..MaxTextLength].TrimEnd() + "…";
    }
}
