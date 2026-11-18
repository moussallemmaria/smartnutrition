using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace SmartNutrition.Restaurants;

/// <summary>
/// OpenStreetMap Nominatim provider for restaurant name/location discovery.
/// Free under Nominatim usage policy + ODbL. Does not supply menus, allergens, or prices.
/// </summary>
public sealed class OsmNominatimRestaurantProvider : IRestaurantDataProvider
{
    public const string DefaultUserAgent =
        "SmartNutrition-FYP/1.0 (student project; restaurant catalog; local development)";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient _http;
    private readonly RestaurantCatalogOptions _options;

    public OsmNominatimRestaurantProvider(HttpClient http, IOptions<RestaurantCatalogOptions> options)
    {
        _http = http;
        _options = options.Value;
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(DefaultUserAgent);
        }

        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.Timeout = TimeSpan.FromSeconds(45);
    }

    public string ProviderName => "openstreetmap-nominatim";

    public async Task<RestaurantCatalogSnapshotDocument> FetchSnapshotAsync(
        string searchArea,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(searchArea))
        {
            throw new ArgumentException("searchArea is required.", nameof(searchArea));
        }

        var baseUrl = _options.NominatimBaseUrl.TrimEnd('/');
        var queries = new[]
        {
            $"amenity=restaurant&city={Uri.EscapeDataString(searchArea)}&country=Lebanon&format=jsonv2&addressdetails=1&extratags=1&limit=25",
            $"q={Uri.EscapeDataString($"restaurant {searchArea} Lebanon")}&format=jsonv2&addressdetails=1&extratags=1&limit=15",
            $"q={Uri.EscapeDataString($"cafe {searchArea} Lebanon")}&format=jsonv2&addressdetails=1&extratags=1&limit=10",
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var restaurants = new List<RestaurantCatalogRestaurantDocument>();

        foreach (var query in queries)
        {
            using var response = await _http.GetAsync($"{baseUrl}/search?{query}", cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"Nominatim returned {(int)response.StatusCode} for query '{query}'.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var items = await JsonSerializer.DeserializeAsync<List<NominatimPlace>>(stream, JsonOptions, cancellationToken)
                ?? [];

            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.Name) || item.OsmId is null || string.IsNullOrWhiteSpace(item.OsmType))
                {
                    continue;
                }

                var external = $"osm:{item.OsmType}/{item.OsmId}";
                if (!seen.Add(external))
                {
                    continue;
                }

                restaurants.Add(new RestaurantCatalogRestaurantDocument
                {
                    RestaurantId = StableGuid(external),
                    Name = item.Name.Trim(),
                    Location = FormatLocation(item),
                    ExternalReference = external,
                    Source = "openstreetmap",
                    SourceUrl = $"https://www.openstreetmap.org/{item.OsmType}/{item.OsmId}",
                    Latitude = item.Latitude,
                    Longitude = item.Longitude,
                    Cuisine = item.Extratags?.Cuisine,
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    Dishes = [],
                });
            }

            // Nominatim usage policy: max 1 request/second.
            if (_options.NominatimRequestDelayMilliseconds > 0)
            {
                await Task.Delay(_options.NominatimRequestDelayMilliseconds, cancellationToken);
            }
        }

        return new RestaurantCatalogSnapshotDocument
        {
            SchemaVersion = 1,
            Provider = ProviderName,
            License = "ODbL-1.0",
            Attribution = "© OpenStreetMap contributors",
            AttributionUrl = "https://www.openstreetmap.org/copyright",
            SearchArea = $"{searchArea}, Lebanon",
            FetchedAtUtc = DateTimeOffset.UtcNow,
            Notes =
            [
                "Restaurant names and locations come from OpenStreetMap via the Nominatim geocoding API.",
                "Menus, ingredients, allergens, macronutrients, and prices are not provided by this source and remain unknown.",
            ],
            Restaurants = restaurants,
        };
    }

    internal static Guid StableGuid(string seed)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(seed));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x40);
        hash[7] = (byte)((hash[7] & 0x3F) | 0x80);
        return new Guid(hash);
    }

    private static string FormatLocation(NominatimPlace item)
    {
        var address = item.Address;
        if (address is null)
        {
            return string.IsNullOrWhiteSpace(item.DisplayName) ? "Lebanon" : item.DisplayName!;
        }

        var parts = new List<string>();
        Add(parts, address.Road);
        Add(parts, address.Suburb ?? address.Neighbourhood);
        Add(parts, address.City ?? address.Town);
        Add(parts, address.State);
        Add(parts, address.Country);
        return parts.Count == 0
            ? (item.DisplayName ?? "Lebanon")
            : string.Join(", ", parts);
    }

    private static void Add(List<string> parts, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parts.Add(value.Trim());
        }
    }

    private sealed class NominatimPlace
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("display_name")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("osm_id")]
        public long? OsmId { get; set; }

        [JsonPropertyName("osm_type")]
        public string? OsmType { get; set; }

        // Nominatim returns lat/lon as JSON strings.
        [JsonPropertyName("lat")]
        public JsonElement Lat { get; set; }

        [JsonPropertyName("lon")]
        public JsonElement Lon { get; set; }

        [JsonPropertyName("address")]
        public NominatimAddress? Address { get; set; }

        [JsonPropertyName("extratags")]
        public NominatimExtraTags? Extratags { get; set; }

        public double? Latitude => ReadCoordinate(Lat);
        public double? Longitude => ReadCoordinate(Lon);
    }

    private static double? ReadCoordinate(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var number))
        {
            return number;
        }

        if (element.ValueKind == JsonValueKind.String
            && double.TryParse(element.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private sealed class NominatimAddress
    {
        public string? Road { get; set; }
        public string? Suburb { get; set; }
        public string? Neighbourhood { get; set; }
        public string? City { get; set; }
        public string? Town { get; set; }
        public string? State { get; set; }
        public string? Country { get; set; }
    }

    private sealed class NominatimExtraTags
    {
        public string? Cuisine { get; set; }
    }
}
