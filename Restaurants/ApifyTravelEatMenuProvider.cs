using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace SmartNutrition.Restaurants;

public sealed class ApifyTravelEatMenuProvider : IRestaurantMenuProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly ApifyOptions _options;
    private readonly ILogger<ApifyTravelEatMenuProvider> _logger;

    public ApifyTravelEatMenuProvider(
        HttpClient http,
        IOptions<ApifyOptions> options,
        ILogger<ApifyTravelEatMenuProvider> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
        _http.Timeout = TimeSpan.FromSeconds(Math.Clamp(_options.RequestTimeoutSeconds, 15, 300));
        if (_http.DefaultRequestHeaders.Accept.Count == 0)
        {
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }
    }

    public string ProviderName => "traveleat-apify";

    public async Task<IReadOnlyList<TravelEatRawItem>> FetchDatasetItemsAsync(
        string datasetId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(datasetId))
        {
            throw new ArgumentException("datasetId is required.", nameof(datasetId));
        }

        EnsureToken();
        var pageSize = Math.Clamp(_options.DatasetPageSize, 1, 1000);
        var offset = 0;
        var all = new List<TravelEatRawItem>();

        while (true)
        {
            using var request = CreateAuthorizedRequest(
                HttpMethod.Get,
                $"datasets/{Uri.EscapeDataString(datasetId)}/items?format=json&clean=1&offset={offset}&limit={pageSize}");
            using var response = await _http.SendAsync(request, cancellationToken);
            await EnsureSuccessAsync(response, "dataset items", cancellationToken);

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var page = await JsonSerializer.DeserializeAsync<List<TravelEatRawItem>>(stream, JsonOptions, cancellationToken)
                ?? [];
            all.AddRange(page);

            var totalHeader = response.Headers.TryGetValues("X-Apify-Pagination-Total", out var totals)
                ? totals.FirstOrDefault()
                : null;
            var countHeader = response.Headers.TryGetValues("X-Apify-Pagination-Count", out var counts)
                ? counts.FirstOrDefault()
                : null;

            if (page.Count == 0)
            {
                break;
            }

            offset += page.Count;
            if (int.TryParse(totalHeader, out var total) && offset >= total)
            {
                break;
            }

            if (page.Count < pageSize)
            {
                break;
            }

            // Safety against infinite loops if headers are missing but API keeps returning the same page.
            if (int.TryParse(countHeader, out var count) && count == 0)
            {
                break;
            }
        }

        _logger.LogInformation("Loaded {Count} Travel Eat dataset item(s) from dataset {DatasetId}.", all.Count, datasetId);
        return all;
    }

    public async Task<ApifyActorRunInfo> GetRunAsync(string runId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(runId))
        {
            throw new ArgumentException("runId is required.", nameof(runId));
        }

        EnsureToken();
        using var request = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"actor-runs/{Uri.EscapeDataString(runId)}");
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, "actor run", cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var envelope = await JsonSerializer.DeserializeAsync<ApifyDataEnvelope<ApifyRunDto>>(stream, JsonOptions, cancellationToken);
        var data = envelope?.Data ?? throw new InvalidOperationException("Apify run response was empty.");
        return new ApifyActorRunInfo
        {
            Id = data.Id ?? runId,
            Status = data.Status ?? "UNKNOWN",
            DefaultDatasetId = data.DefaultDatasetId,
            StatusMessage = data.StatusMessage,
        };
    }

    public async Task<IReadOnlyList<TravelEatRawItem>> FetchRunItemsAsync(
        string runId,
        CancellationToken cancellationToken)
    {
        var run = await GetRunAsync(runId, cancellationToken);
        if (!string.Equals(run.Status, "SUCCEEDED", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Apify run '{run.Id}' status is '{run.Status}'. Only SUCCEEDED runs can be imported.");
        }

        if (string.IsNullOrWhiteSpace(run.DefaultDatasetId))
        {
            throw new InvalidOperationException($"Apify run '{run.Id}' has no defaultDatasetId.");
        }

        return await FetchDatasetItemsAsync(run.DefaultDatasetId, cancellationToken);
    }

    public async Task<ApifyActorRunInfo> StartActorRunAsync(
        TravelEatActorInput input,
        CancellationToken cancellationToken)
    {
        if (!_options.AllowStartActorRun)
        {
            throw new InvalidOperationException(
                "Starting Apify Actor runs is disabled. Set Apify:AllowStartActorRun=true and pass --confirm-paid-run only when you intentionally authorize a paid extraction.");
        }

        if (input.PlaceUrls.Count == 0)
        {
            throw new ArgumentException("At least one place URL is required.", nameof(input));
        }

        EnsureToken();
        var actorPath = _options.ActorId.Replace('/', '~');
        var body = new Dictionary<string, object?>
        {
            ["placeUrls"] = input.PlaceUrls.ToList(),
            ["language"] = input.Language,
            ["maxMenuPhotos"] = input.MaxMenuPhotos,
        };
        if (!string.IsNullOrWhiteSpace(input.GeminiModel))
        {
            body["geminiModel"] = input.GeminiModel;
        }

        using var request = CreateAuthorizedRequest(
            HttpMethod.Post,
            $"acts/{Uri.EscapeDataString(actorPath)}/runs");
        request.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, "start actor run", cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var envelope = await JsonSerializer.DeserializeAsync<ApifyDataEnvelope<ApifyRunDto>>(stream, JsonOptions, cancellationToken);
        var data = envelope?.Data ?? throw new InvalidOperationException("Apify start-run response was empty.");
        _logger.LogWarning(
            "Started Apify Actor run {RunId} for actor {ActorId}. This may incur Travel Eat / Apify charges.",
            data.Id,
            _options.ActorId);
        return new ApifyActorRunInfo
        {
            Id = data.Id ?? string.Empty,
            Status = data.Status ?? "READY",
            DefaultDatasetId = data.DefaultDatasetId,
            StatusMessage = data.StatusMessage,
        };
    }

    private string GetApiToken()
    {
        var token = _options.ApiToken?.Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException(
                "Apify:ApiToken is not configured. Set it with: dotnet user-secrets set \"Apify:ApiToken\" \"apify_api_...\" --project SmartNutrition.csproj");
        }

        // Reject truncated / SecureString-paste corruption before it becomes an opaque HTTP 400.
        if (token.Any(ch => char.IsControl(ch)) || token.Length < 20 || !token.StartsWith("apify_api_", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Apify:ApiToken is present but not a valid Apify API token (expected a value starting with 'apify_api_' and at least 20 characters, with no control characters). " +
                "Re-save it with: dotnet user-secrets set \"Apify:ApiToken\" \"apify_api_...\" --project SmartNutrition.csproj " +
                "(prefer a quoted paste in the shell; avoid Read-Host -AsSecureString if paste truncates).");
        }

        return token;
    }

    private void EnsureToken() => _ = GetApiToken();

    private HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string relativePath)
    {
        var baseUrl = _options.BaseUrl.TrimEnd('/');
        var request = new HttpRequestMessage(method, $"{baseUrl}/{relativePath.TrimStart('/')}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", GetApiToken());
        return request;
    }

    private async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        string operation,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var raw = await response.Content.ReadAsStringAsync(cancellationToken);
        var detail = FormatApifyErrorDetail(raw, response.ReasonPhrase);
        detail = RedactSecrets(detail);

        throw new HttpRequestException(
            $"Apify {operation} failed with HTTP {(int)response.StatusCode}. {detail}");
    }

    private string RedactSecrets(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var token = _options.ApiToken?.Trim();
        if (!string.IsNullOrEmpty(token))
        {
            text = text.Replace(token, "[redacted]", StringComparison.Ordinal);
        }

        // Never echo Authorization header values if Apify (or a proxy) reflects them.
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"(?i)(authorization\s*[:=]\s*bearer\s+)(\S+)",
            "$1[redacted]");
        text = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"(?i)(apify_api_)[A-Za-z0-9]+",
            "$1[redacted]");

        return text;
    }

    private static string FormatApifyErrorDetail(string rawBody, string? reasonPhrase)
    {
        var trimmed = rawBody?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            var reason = string.IsNullOrWhiteSpace(reasonPhrase) ? "empty response body" : reasonPhrase.Trim();
            return $"No Apify error body returned ({reason}). If this was HTTP 400 with a short/corrupt ApiToken, re-save Apify:ApiToken and retry.";
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                var type = error.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                    ? typeEl.GetString()
                    : null;
                var message = error.TryGetProperty("message", out var messageEl) && messageEl.ValueKind == JsonValueKind.String
                    ? messageEl.GetString()
                    : null;
                if (!string.IsNullOrWhiteSpace(type) || !string.IsNullOrWhiteSpace(message))
                {
                    return $"error.type={type ?? "unknown"}; error.message={message ?? "unknown"}";
                }
            }
        }
        catch (JsonException)
        {
            // Fall through to raw snippet.
        }

        var snippet = trimmed.Length > 400 ? trimmed[..400] : trimmed;
        return snippet;
    }

    private sealed class ApifyDataEnvelope<T>
    {
        public T? Data { get; set; }
    }

    private sealed class ApifyRunDto
    {
        public string? Id { get; set; }
        public string? Status { get; set; }
        public string? DefaultDatasetId { get; set; }
        public string? StatusMessage { get; set; }
    }
}
