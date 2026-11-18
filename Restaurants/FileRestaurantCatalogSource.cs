using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace SmartNutrition.Restaurants;

/// <summary>
/// Loads a licensed restaurant snapshot from disk for Development overlays.
/// </summary>
public sealed class FileRestaurantCatalogSource : IRestaurantCatalogSource
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly RestaurantCatalogOptions _options;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<FileRestaurantCatalogSource> _logger;

    public FileRestaurantCatalogSource(
        IOptions<RestaurantCatalogOptions> options,
        IHostEnvironment environment,
        ILogger<FileRestaurantCatalogSource> logger)
    {
        _options = options.Value;
        _environment = environment;
        _logger = logger;
    }

    public string ProviderName => "file-snapshot";

    public async Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken)
    {
        if (!_options.UseFileSnapshot)
        {
            return null;
        }

        var path = ResolvePath(_options.SnapshotPath);
        if (!File.Exists(path))
        {
            _logger.LogWarning("Restaurant catalog snapshot was configured but not found at {Path}.", path);
            return null;
        }

        try
        {
            await using var stream = File.OpenRead(path);
            var document = await JsonSerializer.DeserializeAsync<RestaurantCatalogSnapshotDocument>(
                stream,
                JsonOptions,
                cancellationToken);
            if (document is null)
            {
                _logger.LogWarning("Restaurant catalog snapshot at {Path} could not be parsed.", path);
                return null;
            }

            var validation = RestaurantCatalogValidator.Validate(document);
            if (!validation.IsValid)
            {
                _logger.LogWarning(
                    "Restaurant catalog snapshot at {Path} failed validation: {Errors}",
                    path,
                    string.Join("; ", validation.Errors));
                return null;
            }

            return document;
        }
        catch (IOException exception)
        {
            _logger.LogWarning(exception, "Restaurant catalog snapshot at {Path} could not be read.", path);
            return null;
        }
        catch (JsonException exception)
        {
            _logger.LogWarning(exception, "Restaurant catalog snapshot at {Path} is not valid JSON.", path);
            return null;
        }
    }

    private string ResolvePath(string configured)
    {
        if (Path.IsPathRooted(configured))
        {
            return configured;
        }

        var fromContent = Path.GetFullPath(Path.Combine(_environment.ContentRootPath, configured));
        if (File.Exists(fromContent))
        {
            return fromContent;
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configured));
    }
}
