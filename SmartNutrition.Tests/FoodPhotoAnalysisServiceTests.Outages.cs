using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.FoodAnalysis;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>NFR-008: the real food photo provider against a broken AI service.</summary>
public partial class FoodPhotoAnalysisServiceTests
{
    [Theory]
    [MemberData(nameof(ExternalServiceOutages.Cases), MemberType = typeof(ExternalServiceOutages))]
    public async Task Nfr008_an_ai_outage_gives_a_clear_message_and_keeps_earlier_analyses(string outage)
    {
        var database = await TestDatabase.CreateAsync();
        var before = await database.CreateService(new FakeProvider()).AnalyzeAsync(
            database.UserId, "token", "image/jpeg", "meal.jpg", TinyJpeg, CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.Success, before.Outcome);
        var broken = database.CreateService(new OpenAiCompatibleFoodPhotoAnalysisProvider(
            ExternalServiceOutages.Factory(outage),
            "https://ai.example.test/v1/chat/completions",
            "test-only",
            "test",
            5,
            NullLogger<OpenAiCompatibleFoodPhotoAnalysisProvider>.Instance));
        var remaining = (await broken.GetAccessAsync(database.UserId, CancellationToken.None)).Value!.Remaining;

        var result = await broken.AnalyzeAsync(
            database.UserId, "token", "image/jpeg", "meal.jpg", TinyJpeg, CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.ProviderUnavailable, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        Assert.DoesNotContain("<html", result.Message);
        await using var db = database.CreateContext();
        Assert.Equal(1, await db.FoodPhotoAnalyses.CountAsync());
        Assert.Equal(1, await db.FoodPhotoAnalysisItems.CountAsync());
        Assert.Equal(remaining, (await broken.GetAccessAsync(database.UserId, CancellationToken.None)).Value!.Remaining);
    }
}
