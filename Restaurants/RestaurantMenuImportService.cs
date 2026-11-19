using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace SmartNutrition.Restaurants;

/// <summary>
/// Imports Travel Eat menus into local Development overlays. Does not write the
/// shared production database. Prefer dataset/run import over paid re-runs.
/// </summary>
public sealed class RestaurantMenuImportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    private readonly IRestaurantMenuProvider _provider;
    private readonly IRestaurantCatalogSource _catalogSource;
    private readonly IHostEnvironment _environment;
    private readonly ApifyOptions _apify;
    private readonly RestaurantCatalogOptions _catalogOptions;
    private readonly ILogger<RestaurantMenuImportService> _logger;

    public RestaurantMenuImportService(
        IRestaurantMenuProvider provider,
        IRestaurantCatalogSource catalogSource,
        IHostEnvironment environment,
        IOptions<ApifyOptions> apify,
        IOptions<RestaurantCatalogOptions> catalogOptions,
        ILogger<RestaurantMenuImportService> logger)
    {
        _provider = provider;
        _catalogSource = catalogSource;
        _environment = environment;
        _apify = apify.Value;
        _catalogOptions = catalogOptions.Value;
        _logger = logger;
    }

    public async Task<RestaurantCatalogImportResult> ImportDatasetAsync(
        string datasetId,
        string matchRestaurantName,
        string? outputPath,
        string? language,
        CancellationToken cancellationToken)
    {
        var items = await _provider.FetchDatasetItemsAsync(datasetId, cancellationToken);
        var normalized = TravelEatMenuNormalizer.NormalizeDataset(items, datasetId, runId: null, language);
        return await PersistOverlayAsync(normalized, matchRestaurantName, outputPath, cancellationToken);
    }

    public async Task<RestaurantCatalogImportResult> ImportRunAsync(
        string runId,
        string matchRestaurantName,
        string? outputPath,
        string? language,
        CancellationToken cancellationToken)
    {
        var items = await _provider.FetchRunItemsAsync(runId, cancellationToken);
        var run = await _provider.GetRunAsync(runId, cancellationToken);
        var normalized = TravelEatMenuNormalizer.NormalizeDataset(items, run.DefaultDatasetId, runId, language);
        return await PersistOverlayAsync(normalized, matchRestaurantName, outputPath, cancellationToken);
    }

    public async Task<RestaurantCatalogImportResult> ImportFileAsync(
        string inputPath,
        string matchRestaurantName,
        string? outputPath,
        string? language,
        CancellationToken cancellationToken)
    {
        var resolved = ResolvePath(inputPath);
        if (!File.Exists(resolved))
        {
            return Fail($"Menu file not found: {resolved}");
        }

        await using var stream = File.OpenRead(resolved);
        var items = await JsonSerializer.DeserializeAsync<List<TravelEatRawItem>>(stream, JsonOptions, cancellationToken)
            ?? [];
        var normalized = TravelEatMenuNormalizer.NormalizeDataset(items, datasetId: null, runId: null, language);
        return await PersistOverlayAsync(normalized, matchRestaurantName, outputPath, cancellationToken);
    }

    public async Task<RestaurantCatalogImportResult> StartPaidRunAsync(
        string placeUrl,
        string language,
        bool confirmPaidRun,
        CancellationToken cancellationToken)
    {
        if (!confirmPaidRun)
        {
            return Fail("Refused: pass --confirm-paid-run to authorize a new paid Travel Eat / Apify Actor run.");
        }

        if (!_apify.AllowStartActorRun)
        {
            return Fail("Refused: Apify:AllowStartActorRun is false.");
        }

        try
        {
            var run = await _provider.StartActorRunAsync(
                new TravelEatActorInput
                {
                    PlaceUrls = [placeUrl],
                    Language = language,
                },
                cancellationToken);
            return new RestaurantCatalogImportResult
            {
                Succeeded = true,
                Message = $"Started Apify run {run.Id} (status {run.Status}). Import later with restaurant-menu-import-run --runId {run.Id}.",
            };
        }
        catch (Exception exception) when (exception is InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(exception, "Paid Travel Eat run was not started.");
            return Fail(exception.Message);
        }
    }

    private async Task<RestaurantCatalogImportResult> PersistOverlayAsync(
        NormalizedMenuImport normalized,
        string matchRestaurantName,
        string? outputPath,
        CancellationToken cancellationToken)
    {
        if (normalized.Dishes.Count == 0)
        {
            return Fail("No importable DISH records were found in the dataset.");
        }

        var snapshot = await _catalogSource.LoadSnapshotAsync(cancellationToken)
            ?? await LoadOsmSnapshotFallbackAsync(cancellationToken);
        var match = MatchRestaurant(snapshot, matchRestaurantName, normalized);
        var document = ToOverlayDocument(normalized, match);

        var path = string.IsNullOrWhiteSpace(outputPath)
            ? Path.Combine(ResolveMenusDirectory(), SanitizeFileName(match.RestaurantName) + ".json")
            : ResolvePath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(document, JsonOptions), cancellationToken);

        var review = document.MatchStatus == "matched" ? "matched" : "review-required";
        return new RestaurantCatalogImportResult
        {
            Succeeded = true,
            Message = $"Wrote {document.Dishes.Count} dish(es) to '{path}' ({review}). Shared production database was not modified.",
            RestaurantsUpserted = 1,
            DishesUpserted = document.Dishes.Count,
            Errors = document.ReviewFlags,
        };
    }

    private static RestaurantMenuOverlayDocument ToOverlayDocument(
        NormalizedMenuImport normalized,
        RestaurantMatch match) =>
        new()
        {
            SchemaVersion = 2,
            Provider = normalized.Provider,
            SourceDatasetId = normalized.SourceDatasetId,
            SourceRunId = normalized.SourceRunId,
            MatchedRestaurantId = match.RestaurantId,
            MatchedRestaurantName = match.RestaurantName,
            MatchedExternalReference = match.ExternalReference,
            MatchStatus = match.Status,
            GoogleMapsUrl = normalized.GoogleMapsUrl,
            ResolvedPlaceUrl = normalized.ResolvedPlaceUrl,
            Language = normalized.Language,
            SyncedAtUtc = normalized.SyncedAtUtc,
            Notes = normalized.Notes.ToList(),
            ReviewFlags = normalized.ReviewFlags.Concat(match.ReviewFlags).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Latitude = match.Latitude,
            Longitude = match.Longitude,
            Location = match.Location,
            Dishes = normalized.Dishes.Select(dish => new RestaurantCatalogDishDocument
            {
                DishId = GuidFromKey(dish.ExternalDishKey),
                ExternalDishKey = dish.ExternalDishKey,
                Name = dish.Name,
                DisplayName = dish.DisplayName,
                Description = dish.Description,
                Price = dish.Price,
                Currency = dish.Currency,
                PriceRaw = dish.PriceRaw,
                DietaryType = dish.DietaryType,
                DietaryTypeExplanation = dish.DietaryTypeExplanation,
                IsAlcoholic = dish.IsAlcoholic,
                Ingredients = dish.Ingredients.Select(ingredient => new RestaurantCatalogIngredientDocument
                {
                    Name = ingredient.Name,
                    DisplayName = ingredient.DisplayName,
                    Explanation = ingredient.Explanation,
                    Allergens = ingredient.Allergens.Select(ToAllergenDoc).ToList(),
                }).ToList(),
                AllergenEstimates = dish.AllergenEstimates.Select(ToAllergenDoc).ToList(),
                CaloriesRange = ToRangeDoc(dish.Calories),
                ProteinRange = ToRangeDoc(dish.ProteinG),
                FatRange = ToRangeDoc(dish.FatG),
                CarbsRange = ToRangeDoc(dish.CarbsG),
                ServingSizeGrams = ToRangeDoc(dish.ServingSizeGrams),
                MenuPhotoUrls = dish.MenuPhotoUrls.ToList(),
                Language = dish.Language,
                Provenance = dish.Provenance.ToString(),
                Source = "traveleat-apify",
                LastUpdatedAtUtc = normalized.SyncedAtUtc,
            }).ToList(),
        };

    private static RestaurantCatalogAllergenDocument ToAllergenDoc(MenuAllergenEstimate estimate) =>
        new()
        {
            Name = estimate.Name,
            MappedCatalogAllergenName = estimate.MappedCatalogAllergenName,
            Confidence = estimate.Confidence,
            Provenance = estimate.Provenance.ToString(),
        };

    private static RestaurantCatalogNutritionRangeDocument? ToRangeDoc(NutritionRangeValue? range) =>
        range is null
            ? null
            : new RestaurantCatalogNutritionRangeDocument
            {
                Raw = range.Raw,
                Min = range.Min,
                Max = range.Max,
                Unit = range.Unit,
            };

    private RestaurantMatch MatchRestaurant(
        RestaurantCatalogSnapshotDocument? snapshot,
        string matchName,
        NormalizedMenuImport normalized)
    {
        var review = new List<string>();
        var restaurants = snapshot?.Restaurants ?? [];
        var exact = restaurants.FirstOrDefault(item =>
            string.Equals(item.Name, matchName, StringComparison.OrdinalIgnoreCase));
        var contains = exact ?? restaurants.FirstOrDefault(item =>
            item.Name.Contains(matchName, StringComparison.OrdinalIgnoreCase)
            || matchName.Contains(item.Name, StringComparison.OrdinalIgnoreCase));

        if (contains is null)
        {
            review.Add($"No OSM/catalog restaurant matched '{matchName}'. Overlay saved for review.");
            return new RestaurantMatch(
                null,
                matchName,
                null,
                null,
                null,
                null,
                "review-required",
                review);
        }

        if (string.IsNullOrWhiteSpace(normalized.ResolvedPlaceUrl))
        {
            review.Add("Travel Eat resolvedPlaceUrl missing; confirm this overlay belongs to the matched OSM restaurant.");
        }

        var status = review.Count == 0 ? "matched" : "review-required";
        return new RestaurantMatch(
            contains.RestaurantId,
            contains.Name,
            contains.ExternalReference,
            contains.Location,
            contains.Latitude,
            contains.Longitude,
            status,
            review);
    }

    private async Task<RestaurantCatalogSnapshotDocument?> LoadOsmSnapshotFallbackAsync(
        CancellationToken cancellationToken)
    {
        var path = ResolvePath(_catalogOptions.SnapshotPath);
        if (!File.Exists(path))
        {
            return null;
        }

        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<RestaurantCatalogSnapshotDocument>(stream, JsonOptions, cancellationToken);
    }

    private string ResolveMenusDirectory()
    {
        var configured = _apify.MenusDirectory;
        if (Path.IsPathRooted(configured))
        {
            return configured;
        }

        var fromContent = Path.Combine(_environment.ContentRootPath, configured);
        Directory.CreateDirectory(fromContent);
        return fromContent;
    }

    private string ResolvePath(string path)
    {
        if (Path.IsPathRooted(path))
        {
            return path;
        }

        var fromContent = Path.GetFullPath(Path.Combine(_environment.ContentRootPath, path));
        if (File.Exists(fromContent) || Directory.Exists(Path.GetDirectoryName(fromContent)!))
        {
            return fromContent;
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(ch => invalid.Contains(ch) ? '-' : ch).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "menu-overlay" : cleaned.Trim().ToLowerInvariant().Replace(' ', '-');
    }

    private static Guid GuidFromKey(string key)
    {
        var hash = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(key));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x40);
        hash[7] = (byte)((hash[7] & 0x3F) | 0x80);
        return new Guid(hash);
    }

    private static RestaurantCatalogImportResult Fail(string message) =>
        new() { Succeeded = false, Message = message };

    private sealed record RestaurantMatch(
        Guid? RestaurantId,
        string RestaurantName,
        string? ExternalReference,
        string? Location,
        double? Latitude,
        double? Longitude,
        string Status,
        IReadOnlyList<string> ReviewFlags);
}

public sealed class RestaurantMenuOverlayDocument
{
    public int SchemaVersion { get; set; } = 2;
    public string Provider { get; set; } = "traveleat-apify";
    public string? SourceDatasetId { get; set; }
    public string? SourceRunId { get; set; }
    public Guid? MatchedRestaurantId { get; set; }
    public string? MatchedRestaurantName { get; set; }
    public string? MatchedExternalReference { get; set; }
    public string MatchStatus { get; set; } = "unmatched";
    public string? GoogleMapsUrl { get; set; }
    public string? ResolvedPlaceUrl { get; set; }
    public string? Language { get; set; }
    public DateTimeOffset? SyncedAtUtc { get; set; }
    public List<string> Notes { get; set; } = [];
    public List<string> ReviewFlags { get; set; } = [];
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? Location { get; set; }
    public List<RestaurantCatalogDishDocument> Dishes { get; set; } = [];
}
