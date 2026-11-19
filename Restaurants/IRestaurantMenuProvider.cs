namespace SmartNutrition.Restaurants;

/// <summary>
/// Menu data provider. Prefer reading existing Apify datasets/runs; starting a new
/// paid Actor run is opt-in and never triggered by the mobile recommend path.
/// </summary>
public interface IRestaurantMenuProvider
{
    string ProviderName { get; }

    Task<IReadOnlyList<TravelEatRawItem>> FetchDatasetItemsAsync(
        string datasetId,
        CancellationToken cancellationToken);

    Task<ApifyActorRunInfo> GetRunAsync(string runId, CancellationToken cancellationToken);

    Task<IReadOnlyList<TravelEatRawItem>> FetchRunItemsAsync(
        string runId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Starts a new Actor run. Must only be called from admin CLI when explicitly confirmed.
    /// </summary>
    Task<ApifyActorRunInfo> StartActorRunAsync(
        TravelEatActorInput input,
        CancellationToken cancellationToken);
}
