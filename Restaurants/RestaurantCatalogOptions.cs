namespace SmartNutrition.Restaurants;

/// <summary>
/// Development restaurant catalog settings. File snapshots are preferred when the
/// Development connection targets a shared/production database that must not be written.
/// </summary>
public sealed class RestaurantCatalogOptions
{
    public const string SectionName = "RestaurantCatalog";

    /// <summary>
    /// When true, merge restaurants from <see cref="SnapshotPath"/> into recommendations
    /// without writing to the database.
    /// </summary>
    public bool UseFileSnapshot { get; set; }

    /// <summary>
    /// Relative or absolute path to a JSON catalog snapshot (OpenStreetMap ODbL data).
    /// </summary>
    public string SnapshotPath { get; set; } = "Data/RestaurantCatalog/beirut-osm-snapshot.json";

    /// <summary>
    /// When true, the import CLI may upsert into the database. Still refused for the
    /// shared production project ref regardless of this flag.
    /// </summary>
    public bool AllowDatabaseImport { get; set; }

    /// <summary>
    /// Optional Nominatim base URL for live refresh (credentials not required; User-Agent is).
    /// </summary>
    public string NominatimBaseUrl { get; set; } = "https://nominatim.openstreetmap.org";

    /// <summary>
    /// Delay between Nominatim requests (usage policy is max 1 request/second). Use 0 in tests.
    /// </summary>
    public int NominatimRequestDelayMilliseconds { get; set; } = 1100;
}
