namespace SmartNutrition.Restaurants;

/// <summary>
/// Backend-only Apify / Travel Eat settings. ApiToken must live in User Secrets or
/// environment variables — never in Expo or source control.
/// </summary>
public sealed class ApifyOptions
{
    public const string SectionName = "Apify";

    /// <summary>Apify API token (User Secrets: Apify:ApiToken).</summary>
    public string? ApiToken { get; set; }

    /// <summary>Actor id, e.g. traveleat/google-maps-menu-scraper-managed.</summary>
    public string ActorId { get; set; } = "traveleat/google-maps-menu-scraper-managed";

    public string BaseUrl { get; set; } = "https://api.apify.com/v2";

    public int DatasetPageSize { get; set; } = 250;

    public int RequestTimeoutSeconds { get; set; } = 90;

    /// <summary>
    /// When false, StartActorRun is refused even if the CLI asks.
    /// Paid runs also require an explicit --confirm-paid-run CLI flag.
    /// </summary>
    public bool AllowStartActorRun { get; set; }

    /// <summary>Directory for local menu overlay JSON files (Development).</summary>
    public string MenusDirectory { get; set; } = "Data/RestaurantCatalog/menus";
}
