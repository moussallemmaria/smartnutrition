namespace SmartNutrition.Restaurants;

/// <summary>
/// Development CLI for restaurant catalog / Travel Eat menu import.
/// </summary>
public static class RestaurantCatalogCli
{
    public const string RefreshArgument = "restaurant-catalog-refresh";
    public const string ImportArgument = "restaurant-catalog-import";
    public const string MenuImportDataset = "restaurant-menu-import-dataset";
    public const string MenuImportRun = "restaurant-menu-import-run";
    public const string MenuImportFile = "restaurant-menu-import-file";
    public const string MenuStartRun = "restaurant-menu-start-run";

    public static bool IsRequested(string[] args) =>
        args.Any(arg =>
            string.Equals(arg, RefreshArgument, StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, ImportArgument, StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, MenuImportDataset, StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, MenuImportRun, StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, MenuImportFile, StringComparison.OrdinalIgnoreCase)
            || string.Equals(arg, MenuStartRun, StringComparison.OrdinalIgnoreCase));

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var import = scope.ServiceProvider.GetRequiredService<RestaurantCatalogImportService>();
        var menuImport = scope.ServiceProvider.GetRequiredService<RestaurantMenuImportService>();
        var options = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<RestaurantCatalogOptions>>().Value;

        if (Has(args, MenuImportDataset))
        {
            var datasetId = RequiredValue(args, "--datasetId");
            var match = RequiredValue(args, "--match");
            var output = OptionalValue(args, "--output");
            var language = OptionalValue(args, "--language");
            return Write(await menuImport.ImportDatasetAsync(datasetId, match, output, language, cancellationToken));
        }

        if (Has(args, MenuImportRun))
        {
            var runId = RequiredValue(args, "--runId");
            var match = RequiredValue(args, "--match");
            var output = OptionalValue(args, "--output");
            var language = OptionalValue(args, "--language");
            return Write(await menuImport.ImportRunAsync(runId, match, output, language, cancellationToken));
        }

        if (Has(args, MenuImportFile))
        {
            var path = args.SkipWhile(item => !string.Equals(item, MenuImportFile, StringComparison.OrdinalIgnoreCase))
                .Skip(1)
                .FirstOrDefault(item => !item.StartsWith('-'))
                ?? throw new InvalidOperationException("Provide a JSON file path after restaurant-menu-import-file.");
            var match = RequiredValue(args, "--match");
            var output = OptionalValue(args, "--output");
            var language = OptionalValue(args, "--language");
            return Write(await menuImport.ImportFileAsync(path, match, output, language, cancellationToken));
        }

        if (Has(args, MenuStartRun))
        {
            var placeUrl = RequiredValue(args, "--placeUrl");
            var language = OptionalValue(args, "--language") ?? "en";
            var confirm = args.Contains("--confirm-paid-run", StringComparer.OrdinalIgnoreCase);
            return Write(await menuImport.StartPaidRunAsync(placeUrl, language, confirm, cancellationToken));
        }

        if (Has(args, RefreshArgument))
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

            return Write(await import.RefreshSnapshotFromProviderAsync(area, output, cancellationToken));
        }

        return Write(await import.ImportFromConfiguredSnapshotAsync(cancellationToken));
    }

    private static int Write(RestaurantCatalogImportResult result)
    {
        Console.WriteLine(result.Message);
        if (!string.IsNullOrWhiteSpace(result.ProjectRef))
        {
            Console.WriteLine($"ProjectRef={result.ProjectRef}");
        }

        Console.WriteLine(
            $"RestaurantsUpserted={result.RestaurantsUpserted}; DishesUpserted={result.DishesUpserted}; SkippedLowerQuality={result.DishesSkippedLowerQuality}");
        foreach (var error in result.Errors)
        {
            Console.Error.WriteLine(error);
        }

        return result.Succeeded ? 0 : 1;
    }

    private static bool Has(string[] args, string name) =>
        args.Contains(name, StringComparer.OrdinalIgnoreCase);

    private static string RequiredValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        throw new InvalidOperationException($"Missing required {flag} value.");
    }

    private static string? OptionalValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
