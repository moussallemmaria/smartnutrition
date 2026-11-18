namespace SmartNutrition.Restaurants;

/// <summary>
/// Approved external restaurant data provider. Implementations must not scrape
/// sites in violation of terms and must not invent menu, allergen, or price data.
/// </summary>
public interface IRestaurantDataProvider
{
    string ProviderName { get; }

    Task<RestaurantCatalogSnapshotDocument> FetchSnapshotAsync(
        string searchArea,
        CancellationToken cancellationToken);
}
