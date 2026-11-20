using System.Text.Json;
using Microsoft.Extensions.Options;

namespace SmartNutrition.Restaurants;

/// <summary>
/// Loads the OSM location snapshot and merges Travel Eat menu overlay JSON files.
/// Caches the merged snapshot briefly so FR-027 / FR-028 do not re-parse large JSON on every request.
/// </summary>
public sealed class CompositeRestaurantCatalogSource : IRestaurantCatalogSource
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    private readonly FileRestaurantCatalogSource _fileSource;
    private readonly ApifyOptions _apify;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<CompositeRestaurantCatalogSource> _logger;
    private readonly object _cacheGate = new();
    private byte[]? _cachedBytes;
    private DateTimeOffset _cachedAt;

    public CompositeRestaurantCatalogSource(
        FileRestaurantCatalogSource fileSource,
        IOptions<ApifyOptions> apify,
        IHostEnvironment environment,
        ILogger<CompositeRestaurantCatalogSource> logger)
    {
        _fileSource = fileSource;
        _apify = apify.Value;
        _environment = environment;
        _logger = logger;
    }

    public string ProviderName => "composite-osm-traveleat";

    public async Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken)
    {
        if (TryGetCached(out var cached))
        {
            return cached;
        }

        var snapshot = await _fileSource.LoadSnapshotAsync(cancellationToken);
        var overlays = await LoadMenuOverlaysAsync(cancellationToken);
        if (snapshot is null)
        {
            return null;
        }

        // Attach overlay metadata onto matching restaurants' dish lists for consumers
        // that only read the snapshot (merger also accepts overlays separately).
        foreach (var overlay in overlays)
        {
            var restaurant = snapshot.Restaurants.FirstOrDefault(item =>
                (overlay.MatchedRestaurantId is Guid id && item.RestaurantId == id)
                || (!string.IsNullOrWhiteSpace(overlay.MatchedExternalReference)
                    && string.Equals(item.ExternalReference, overlay.MatchedExternalReference, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(overlay.MatchedRestaurantName)
                    && string.Equals(item.Name, overlay.MatchedRestaurantName, StringComparison.OrdinalIgnoreCase)));
            if (restaurant is null)
            {
                continue;
            }

            restaurant.GoogleMapsUrl ??= overlay.ResolvedPlaceUrl ?? overlay.GoogleMapsUrl;
            restaurant.Latitude ??= overlay.Latitude;
            restaurant.Longitude ??= overlay.Longitude;
            restaurant.MenuSyncedAtUtc = overlay.SyncedAtUtc;
            foreach (var dish in overlay.Dishes)
            {
                if (restaurant.Dishes.Any(existing => existing.DishId == dish.DishId
                    || (!string.IsNullOrWhiteSpace(dish.ExternalDishKey)
                        && string.Equals(existing.ExternalDishKey, dish.ExternalDishKey, StringComparison.Ordinal))))
                {
                    continue;
                }

                restaurant.Dishes.Add(dish);
            }
        }

        if (overlays.Count > 0)
        {
            snapshot.Notes.Add(
                $"Travel Eat menu overlays loaded: {overlays.Count}. OpenStreetMap supplies locations only; menus come from Travel Eat / Apify imports.");
        }

        StoreCache(snapshot);
        return snapshot;
    }

    public async Task<IReadOnlyList<RestaurantMenuOverlayDocument>> LoadMenuOverlaysAsync(
        CancellationToken cancellationToken)
    {
        var directory = ResolveMenusDirectory();
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var overlays = new List<RestaurantMenuOverlayDocument>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            try
            {
                await using var stream = File.OpenRead(path);
                var document = await JsonSerializer.DeserializeAsync<RestaurantMenuOverlayDocument>(
                    stream,
                    JsonOptions,
                    cancellationToken);
                if (document is null)
                {
                    continue;
                }

                overlays.Add(document);
            }
            catch (Exception exception) when (exception is IOException or JsonException)
            {
                _logger.LogWarning(exception, "Skipping invalid menu overlay {Path}.", path);
            }
        }

        return overlays;
    }

    private bool TryGetCached(out RestaurantCatalogSnapshotDocument? snapshot)
    {
        lock (_cacheGate)
        {
            if (_cachedBytes is null || DateTimeOffset.UtcNow - _cachedAt > CacheTtl)
            {
                snapshot = null;
                return false;
            }

            snapshot = JsonSerializer.Deserialize<RestaurantCatalogSnapshotDocument>(_cachedBytes, JsonOptions);
            return snapshot is not null;
        }
    }

    private void StoreCache(RestaurantCatalogSnapshotDocument snapshot)
    {
        lock (_cacheGate)
        {
            _cachedBytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions);
            _cachedAt = DateTimeOffset.UtcNow;
        }
    }

    private string ResolveMenusDirectory()
    {
        var configured = _apify.MenusDirectory;
        if (Path.IsPathRooted(configured))
        {
            return configured;
        }

        var fromContent = Path.Combine(_environment.ContentRootPath, configured);
        if (Directory.Exists(fromContent))
        {
            return fromContent;
        }

        return Path.Combine(AppContext.BaseDirectory, configured);
    }
}
