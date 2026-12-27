using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;

namespace SmartNutrition.Restaurants;

/// <summary>
/// Validates and upserts restaurant catalog snapshots into a safe development database.
/// Shared production project <c>punnhqbwgvprdjrvtwpf</c> is always refused.
/// </summary>
public sealed class RestaurantCatalogImportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly IConfiguration _configuration;
    private readonly RestaurantCatalogOptions _options;
    private readonly IRestaurantCatalogSource _fileSource;
    private readonly IRestaurantDataProvider _provider;
    private readonly ILogger<RestaurantCatalogImportService> _logger;

    public RestaurantCatalogImportService(
        IConfiguration configuration,
        IOptions<RestaurantCatalogOptions> options,
        IRestaurantCatalogSource fileSource,
        IRestaurantDataProvider provider,
        ILogger<RestaurantCatalogImportService> logger)
    {
        _configuration = configuration;
        _options = options.Value;
        _fileSource = fileSource;
        _provider = provider;
        _logger = logger;
    }

    public async Task<RestaurantCatalogImportResult> ImportFromConfiguredSnapshotAsync(
        CancellationToken cancellationToken)
    {
        var connection = _configuration.GetConnectionString("DefaultConnection");
        var gate = RestaurantCatalogImportGuard.Evaluate(connection, _options.AllowDatabaseImport);
        if (!gate.Allowed)
        {
            return new RestaurantCatalogImportResult
            {
                Succeeded = false,
                Message = gate.Reason,
                ProjectRef = gate.ProjectRef,
            };
        }

        var snapshot = await _fileSource.LoadSnapshotAsync(cancellationToken);
        if (snapshot is null)
        {
            // Force-load path even if UseFileSnapshot is false for import CLI.
            snapshot = await LoadSnapshotFromPathAsync(_options.SnapshotPath, cancellationToken);
        }

        if (snapshot is null)
        {
            return new RestaurantCatalogImportResult
            {
                Succeeded = false,
                Message = $"No snapshot available at '{_options.SnapshotPath}'.",
                ProjectRef = gate.ProjectRef,
            };
        }

        return await ImportSnapshotAsync(connection!, snapshot, cancellationToken);
    }

    public async Task<RestaurantCatalogImportResult> RefreshSnapshotFromProviderAsync(
        string searchArea,
        string outputPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = await _provider.FetchSnapshotAsync(searchArea, cancellationToken);
            var validation = RestaurantCatalogValidator.Validate(snapshot);
            if (!validation.IsValid)
            {
                return new RestaurantCatalogImportResult
                {
                    Succeeded = false,
                    Message = "Provider snapshot failed validation.",
                    Errors = validation.Errors,
                };
            }

            var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await File.WriteAllTextAsync(
                outputPath,
                JsonSerializer.Serialize(snapshot, JsonOptions),
                cancellationToken);

            return new RestaurantCatalogImportResult
            {
                Succeeded = true,
                Message = $"Wrote {snapshot.Restaurants.Count} restaurants to '{outputPath}'. Database was not modified.",
                RestaurantsUpserted = snapshot.Restaurants.Count,
            };
        }
        catch (TaskCanceledException)
        {
            return new RestaurantCatalogImportResult
            {
                Succeeded = false,
                Message = "Restaurant provider request timed out.",
            };
        }
        catch (JsonException)
        {
            // NFR-008: unreadable answer (for example a maintenance page); the saved snapshot is left as it was.
            _logger.LogWarning("Restaurant provider returned an unreadable answer.");
            return new RestaurantCatalogImportResult
            {
                Succeeded = false,
                Message = "Restaurant provider returned an unreadable answer.",
            };
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(exception, "Restaurant provider refresh failed.");
            return new RestaurantCatalogImportResult
            {
                Succeeded = false,
                Message = $"Restaurant provider failed: {exception.Message}",
            };
        }
    }

    public async Task<RestaurantCatalogImportResult> ImportSnapshotAsync(
        string connectionString,
        RestaurantCatalogSnapshotDocument snapshot,
        CancellationToken cancellationToken)
    {
        var gate = RestaurantCatalogImportGuard.Evaluate(connectionString, allowDatabaseImport: true);
        if (!gate.Allowed)
        {
            return new RestaurantCatalogImportResult
            {
                Succeeded = false,
                Message = gate.Reason,
                ProjectRef = gate.ProjectRef,
            };
        }

        // Re-check AllowDatabaseImport from options as a second latch for CLI callers.
        var optionsGate = RestaurantCatalogImportGuard.Evaluate(connectionString, _options.AllowDatabaseImport);
        if (!optionsGate.Allowed)
        {
            return new RestaurantCatalogImportResult
            {
                Succeeded = false,
                Message = optionsGate.Reason,
                ProjectRef = optionsGate.ProjectRef,
            };
        }

        var validation = RestaurantCatalogValidator.Validate(snapshot);
        if (!validation.IsValid)
        {
            return new RestaurantCatalogImportResult
            {
                Succeeded = false,
                Message = "Snapshot failed validation.",
                ProjectRef = gate.ProjectRef,
                Errors = validation.Errors,
            };
        }

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new ApplicationDbContext(options);
        var counts = await UpsertAsync(db, snapshot, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return new RestaurantCatalogImportResult
        {
            Succeeded = true,
            Message = "Restaurant catalog import completed on the approved development database.",
            ProjectRef = gate.ProjectRef,
            RestaurantsUpserted = counts.RestaurantsUpserted,
            DishesUpserted = counts.DishesUpserted,
            DishesSkippedLowerQuality = counts.DishesSkippedLowerQuality,
            DishesSkippedRetiredRestaurant = counts.DishesSkippedRetiredRestaurant,
        };
    }

    internal sealed record UpsertCounts(int RestaurantsUpserted, int DishesUpserted, int DishesSkippedLowerQuality, int DishesSkippedRetiredRestaurant);

    /// <summary>Applies a validated snapshot to the tracked context (saved by the caller). Separated for testing.</summary>
    internal static async Task<UpsertCounts> UpsertAsync(
        ApplicationDbContext db,
        RestaurantCatalogSnapshotDocument snapshot,
        CancellationToken cancellationToken)
    {
        var restaurantsUpserted = 0;
        var dishesUpserted = 0;
        var skippedLowerQuality = 0;
        var skippedRetiredRestaurant = 0;

        foreach (var incoming in snapshot.Restaurants)
        {
            var existing = await db.Restaurants.FirstOrDefaultAsync(
                item => item.ExternalReference == incoming.ExternalReference
                    || item.RestaurantID == incoming.RestaurantId,
                cancellationToken);

            if (existing is null)
            {
                db.Restaurants.Add(new Restaurant
                {
                    RestaurantID = incoming.RestaurantId,
                    Name = incoming.Name.Trim(),
                    Location = incoming.Location,
                    ExternalReference = incoming.ExternalReference.Trim(),
                });
                restaurantsUpserted++;
            }
            else
            {
                // Preserve existing non-empty fields when incoming is blank.
                if (!string.IsNullOrWhiteSpace(incoming.Name))
                {
                    existing.Name = incoming.Name.Trim();
                }

                if (!string.IsNullOrWhiteSpace(incoming.Location))
                {
                    existing.Location = PreferRicher(existing.Location, incoming.Location);
                }

                if (string.IsNullOrWhiteSpace(existing.ExternalReference))
                {
                    existing.ExternalReference = incoming.ExternalReference.Trim();
                }

                restaurantsUpserted++;
            }

            var restaurantId = existing?.RestaurantID ?? incoming.RestaurantId;

            // FR-077 Part 9D: a retired restaurant gets no new dishes (the database's offer rules never list them).
            // Its existing dishes are matched and enriched as before; no catalog status is changed by an import.
            var restaurantRetired = existing is not null && existing.CatalogStatus != DomainRules.CatalogStatuses.Active;
            foreach (var dish in incoming.Dishes)
            {
                var existingDish = await db.RestaurantDishes.FirstOrDefaultAsync(
                    item => item.DishID == dish.DishId
                        || (item.RestaurantID == restaurantId && item.Name == dish.Name),
                    cancellationToken);

                if (existingDish is null && restaurantRetired)
                {
                    skippedRetiredRestaurant++;
                    continue;
                }

                if (existingDish is null)
                {
                    db.RestaurantDishes.Add(new RestaurantDish
                    {
                        DishID = dish.DishId == Guid.Empty ? Guid.NewGuid() : dish.DishId,
                        RestaurantID = restaurantId,
                        Name = dish.Name.Trim(),
                        EstimatedCalories = dish.EstimatedCalories,
                        ProteinG = dish.ProteinG,
                        CarbsG = dish.CarbsG,
                        FatG = dish.FatG,
                        Price = dish.Price,
                        Currency = dish.Currency,
                        LastUpdatedAt = (dish.LastUpdatedAtUtc ?? DateTimeOffset.UtcNow).UtcDateTime,
                    });
                    dishesUpserted++;
                    continue;
                }

                var changed = false;
                changed |= TryFillMissing(
                    existingDish.EstimatedCalories,
                    dish.EstimatedCalories,
                    value => existingDish.EstimatedCalories = value,
                    ref skippedLowerQuality);
                changed |= TryFillMissing(
                    existingDish.ProteinG,
                    dish.ProteinG,
                    value => existingDish.ProteinG = value,
                    ref skippedLowerQuality);
                changed |= TryFillMissing(
                    existingDish.CarbsG,
                    dish.CarbsG,
                    value => existingDish.CarbsG = value,
                    ref skippedLowerQuality);
                changed |= TryFillMissing(
                    existingDish.FatG,
                    dish.FatG,
                    value => existingDish.FatG = value,
                    ref skippedLowerQuality);
                changed |= TryFillMissing(
                    existingDish.Price,
                    dish.Price,
                    value => existingDish.Price = value,
                    ref skippedLowerQuality);
                if (dish.Currency is not null && existingDish.Currency is null)
                {
                    existingDish.Currency = dish.Currency;
                    changed = true;
                }
                else if (dish.Currency is null && existingDish.Currency is not null)
                {
                    skippedLowerQuality++;
                }

                if (changed)
                {
                    existingDish.LastUpdatedAt = DateTime.UtcNow;
                    dishesUpserted++;
                }
            }
        }

        return new UpsertCounts(restaurantsUpserted, dishesUpserted, skippedLowerQuality, skippedRetiredRestaurant);
    }

    private static string PreferRicher(string? existing, string incoming)
    {
        if (string.IsNullOrWhiteSpace(existing))
        {
            return incoming;
        }

        return incoming.Length >= existing.Length ? incoming : existing;
    }

    private static bool TryFillMissing(
        decimal? existing,
        decimal? incoming,
        Action<decimal?> assign,
        ref int skipped)
    {
        if (incoming is null)
        {
            if (existing is not null)
            {
                skipped++;
            }

            return false;
        }

        if (existing is null)
        {
            assign(incoming);
            return true;
        }

        // Keep existing verified value; do not replace with a different number.
        skipped++;
        return false;
    }

    private static async Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotFromPathAsync(
        string path,
        CancellationToken cancellationToken)
    {
        var resolved = Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
        if (!File.Exists(resolved))
        {
            resolved = Path.GetFullPath(path);
        }

        if (!File.Exists(resolved))
        {
            return null;
        }

        await using var stream = File.OpenRead(resolved);
        return await JsonSerializer.DeserializeAsync<RestaurantCatalogSnapshotDocument>(
            stream,
            JsonOptions,
            cancellationToken);
    }
}
