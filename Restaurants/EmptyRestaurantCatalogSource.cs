namespace SmartNutrition.Restaurants;

public sealed class EmptyRestaurantCatalogSource : IRestaurantCatalogSource
{
    public string ProviderName => "none";

    public Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken) =>
        Task.FromResult<RestaurantCatalogSnapshotDocument?>(null);
}
