using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Assessments;
using SmartNutrition.Restaurants;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>NFR-008: body scan AI and restaurant data against a broken service. The others are tested beside their own services.</summary>
public class ExternalServiceOutageTests
{
    [Theory]
    [MemberData(nameof(ExternalServiceOutages.Cases), MemberType = typeof(ExternalServiceOutages))]
    public async Task Body_scan_reports_the_ai_as_unavailable(string outage)
    {
        var provider = new OpenAiCompatibleBodyAssessmentAiProvider(
            ExternalServiceOutages.Factory(outage), "https://ai.example.test/v1/chat/completions", "test-only", "test", 5,
            NullLogger<OpenAiCompatibleBodyAssessmentAiProvider>.Instance);
        var request = new BodyAssessmentAiRequest(
            Guid.NewGuid(), Guid.NewGuid(), ["Front"], [new BodyAssessmentPhoto("Front", "image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF })]);

        var error = await Assert.ThrowsAsync<BodyAssessmentAnalysisUnavailableException>(
            () => provider.AnalyzeAsync(request, CancellationToken.None));

        Assert.DoesNotContain("<html", error.Message);
    }

    [Theory]
    [MemberData(nameof(ExternalServiceOutages.Cases), MemberType = typeof(ExternalServiceOutages))]
    public async Task A_restaurant_service_outage_keeps_the_saved_restaurant_list(string outage)
    {
        var path = Path.Combine(Path.GetTempPath(), "nfr008-" + Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(path, "saved list");
        try
        {
            var options = Options.Create(new RestaurantCatalogOptions
            {
                NominatimBaseUrl = "https://restaurants.example.test",
                NominatimRequestDelayMilliseconds = 0
            });
            var service = new RestaurantCatalogImportService(
                new ConfigurationBuilder().Build(),
                options,
                new NoSource(),
                new OsmNominatimRestaurantProvider(new HttpClient(new ExternalServiceOutages.BrokenHandler(outage)), options),
                NullLogger<RestaurantCatalogImportService>.Instance);

            var result = await service.RefreshSnapshotFromProviderAsync("Beirut", path, CancellationToken.None);

            Assert.False(result.Succeeded);
            Assert.False(string.IsNullOrWhiteSpace(result.Message));
            Assert.Equal("saved list", await File.ReadAllTextAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class NoSource : IRestaurantCatalogSource
    {
        public string ProviderName => "none";

        public Task<RestaurantCatalogSnapshotDocument?> LoadSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult<RestaurantCatalogSnapshotDocument?>(null);
    }
}
