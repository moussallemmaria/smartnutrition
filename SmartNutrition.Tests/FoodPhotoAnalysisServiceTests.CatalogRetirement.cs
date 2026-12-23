using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;
using SmartNutrition.Models.FoodAnalysis;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 9D: photo matching names active foods only; a food retired after matching never breaks confirmation.</summary>
public partial class FoodPhotoAnalysisServiceTests
{
    [Fact]
    public async Task Fr077_correction_matches_active_foods_only()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());
        var created = await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "meal.jpg", TinyJpeg, CancellationToken.None);
        var itemId = created.Value!.Items[0].ItemId;
        Guid oats;
        await using (var db = database.CreateContext())
        {
            var food = await db.Foods.SingleAsync(f => f.Name == "Rolled oats");
            oats = food.FoodID;
            food.CatalogStatus = DomainRules.CatalogStatuses.Retired;
            await db.SaveChangesAsync();
        }

        var corrected = await service.CorrectItemsAsync(database.UserId, created.Value.AnalysisId,
            new FoodPhotoCorrectionRequest { Items = [new FoodPhotoItemCorrectionRequest { ItemId = itemId, Description = "Rolled oats", QuantityGrams = 40m }] },
            "token", CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.Success, corrected.Outcome);
        await using (var db = database.CreateContext())
        {
            Assert.NotEqual(oats, (await db.FoodPhotoAnalysisItems.SingleAsync(i => i.ItemID == itemId)).FoodID);
        }

        var active = await service.CorrectItemsAsync(database.UserId, created.Value.AnalysisId,
            new FoodPhotoCorrectionRequest { Items = [new FoodPhotoItemCorrectionRequest { ItemId = itemId, Description = "Whole wheat pita bread", QuantityGrams = 40m }] },
            "token", CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.Success, active.Outcome);
        await using (var db = database.CreateContext())
        {
            var pita = await db.Foods.SingleAsync(f => f.Name == "Whole wheat pita bread");
            Assert.Equal(pita.FoodID, (await db.FoodPhotoAnalysisItems.SingleAsync(i => i.ItemID == itemId)).FoodID);
        }
    }

    [Fact]
    public async Task Fr077_confirm_does_not_link_a_food_retired_after_matching_and_keeps_the_analysis_record()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());
        var created = await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "meal.jpg", TinyJpeg, CancellationToken.None);
        var itemId = created.Value!.Items[0].ItemId;
        Guid oats;
        await using (var db = database.CreateContext())
        {
            var food = await db.Foods.SingleAsync(f => f.Name == "Rolled oats");
            oats = food.FoodID;
            (await db.FoodPhotoAnalysisItems.SingleAsync(i => i.ItemID == itemId)).FoodID = oats;
            food.CatalogStatus = DomainRules.CatalogStatuses.Retired;
            await db.SaveChangesAsync();
        }

        var confirmed = await service.ConfirmAsync(database.UserId, created.Value.AnalysisId, "token", CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, confirmed.Outcome);
        await using var check = database.CreateContext();
        var analysisItem = await check.FoodPhotoAnalysisItems.SingleAsync(i => i.ItemID == itemId);
        Assert.Equal(oats, analysisItem.FoodID); // the photo-analysis record is unchanged
        var logItem = await check.FoodLogItems.SingleAsync(i => i.FoodLogItemID == analysisItem.FoodLogItemID);
        Assert.Null(logItem.FoodID);
        Assert.Equal(analysisItem.Description, logItem.Description);
        Assert.Equal(analysisItem.EstimatedCalories, logItem.EstimatedCalories);
        Assert.Equal(DomainRules.CatalogStatuses.Retired, (await check.Foods.SingleAsync(f => f.FoodID == oats)).CatalogStatus);
    }
}
