namespace SmartNutrition.Restaurants;

/// <summary>
/// Reusable restaurant catalog provider abstraction. Implementations may read a
/// licensed file snapshot, call an approved network provider, or return nothing.
/// </summary>
public interface IRestaurantCatalogSource
{
    string ProviderName { get; }

    Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken);
}
