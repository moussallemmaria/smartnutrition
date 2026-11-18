namespace SmartNutrition.Restaurants;

/// <summary>
/// Development CLI for restaurant catalog refresh/import.
/// Usage:
///   dotnet run -- restaurant-catalog-refresh [Beirut] [output.json]
///   dotnet run -- restaurant-catalog-import
/// </summary>
public static class RestaurantCatalogCli
{
    public const string RefreshArgument = "restaurant-catalog-refresh";
    public const string ImportArgument = "restaurant-catalog-import";

    public static bool IsRequested(string[] args) =>
        args.Contains(RefreshArgument, StringComparer.OrdinalIgnoreCase)
        || args.Contains(ImportArgument, StringComparer.OrdinalIgnoreCase);

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var import = scope.ServiceProvider.GetRequiredService<RestaurantCatalogImportService>();
        var options = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<RestaurantCatalogOptions>>().Value;

        if (args.Contains(RefreshArgument, StringComparer.OrdinalIgnoreCase))
        {
            var area = args.SkipWhile(item => !string.Equals(item, RefreshArgument, StringComparison.OrdinalIgnoreCase))
                .Skip(1)
                .FirstOrDefault(item => !item.StartsWith('-'))
                ?? "Beirut";
            var output = args.SkipWhile(item => !string.Equals(item, RefreshArgument, StringComparison.OrdinalIgnoreCase))
                .Skip(1)
                .Where(item => !string.Equals(item, area, StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault(item => item.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                ?? options.SnapshotPath;

            var result = await import.RefreshSnapshotFromProviderAsync(area, output, cancellationToken);
            Console.WriteLine(result.Message);
            foreach (var error in result.Errors)
            {
                Console.Error.WriteLine(error);
            }

            return result.Succeeded ? 0 : 1;
        }

        var importResult = await import.ImportFromConfiguredSnapshotAsync(cancellationToken);
        Console.WriteLine(importResult.Message);
        if (!string.IsNullOrWhiteSpace(importResult.ProjectRef))
        {
            Console.WriteLine($"ProjectRef={importResult.ProjectRef}");
        }

        Console.WriteLine(
            $"RestaurantsUpserted={importResult.RestaurantsUpserted}; DishesUpserted={importResult.DishesUpserted}; SkippedLowerQuality={importResult.DishesSkippedLowerQuality}");
        foreach (var error in importResult.Errors)
        {
            Console.Error.WriteLine(error);
        }

        return importResult.Succeeded ? 0 : 1;
    }
}
