using Microsoft.EntityFrameworkCore;
using SmartNutrition.Assessments;
using SmartNutrition.Billing;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;
using SmartNutrition.Models.FoodAnalysis;
using Xunit;

namespace SmartNutrition.Tests;

public partial class FoodPhotoAnalysisServiceTests
{
    private static readonly DateTimeOffset ClockNow = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    // Minimal valid JPEG (FF D8 FF … FF D9).
    private static readonly byte[] TinyJpeg =
    [
        0xFF, 0xD8, 0xFF, 0xD9
    ];

    [Fact]
    public void Validation_accepts_jpeg_and_rejects_unsupported_types()
    {
        Assert.True(FoodPhotoValidation.TryValidate(
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            out _,
            out _,
            out var okReason));
        Assert.Equal(FoodPhotoInvalidReason.None, okReason);

        Assert.False(FoodPhotoValidation.TryValidate(
            "image/gif",
            "meal.gif",
            TinyJpeg,
            out _,
            out _,
            out var badReason));
        Assert.Equal(FoodPhotoInvalidReason.UnsupportedType, badReason);
    }

    [Fact]
    public async Task Free_user_can_analyze_while_usage_limit_allows()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetFoodUsageLimitAsync(2);
        var provider = new FakeProvider();
        var service = database.CreateService(provider);

        Assert.Equal(
            FoodPhotoOutcome.Success,
            (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "a.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(
            FoodPhotoOutcome.Success,
            (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "b.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(
            FoodPhotoOutcome.SubscriptionRequired,
            (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "c.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(2, provider.Calls);
    }

    [Fact]
    public async Task Free_seeded_monthly_limit_allows_exactly_three_analyses()
    {
        var database = await TestDatabase.CreateAsync();
        var provider = new FakeProvider();
        var service = database.CreateService(provider);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(
                FoodPhotoOutcome.Success,
                (await service.AnalyzeAsync(
                    database.UserId,
                    "token",
                    "image/jpeg",
                    $"meal-{i}.jpg",
                    TinyJpeg,
                    CancellationToken.None)).Outcome);
        }

        Assert.Equal(
            FoodPhotoOutcome.SubscriptionRequired,
            (await service.AnalyzeAsync(
                database.UserId,
                "token",
                "image/jpeg",
                "over.jpg",
                TinyJpeg,
                CancellationToken.None)).Outcome);
        Assert.Equal(3, provider.Calls);

        var access = await service.GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(3, access.Value!.UsageLimit);
        Assert.Equal(3, access.Value.UsedCount);
        Assert.Equal(0, access.Value.Remaining);
        Assert.False(access.Value.CanAnalyze);
    }

    [Fact]
    public async Task Free_monthly_food_allowance_resets_in_new_calendar_month()
    {
        var clock = new AdjustableTimeProvider(ClockNow);
        var database = await TestDatabase.CreateAsync();
        await database.SetFoodUsageLimitAsync(1);
        var provider = new FakeProvider();
        var service = database.CreateService(provider, clock);

        Assert.Equal(
            FoodPhotoOutcome.Success,
            (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "a.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(
            FoodPhotoOutcome.SubscriptionRequired,
            (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "b.jpg", TinyJpeg, CancellationToken.None)).Outcome);

        clock.SetUtcNow(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(
            FoodPhotoOutcome.Success,
            (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "c.jpg", TinyJpeg, CancellationToken.None)).Outcome);

        var access = await service.GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(1, access.Value!.UsedCount);
        Assert.False(access.Value.CanAnalyze);
    }

    [Fact]
    public async Task Previous_month_analyses_do_not_count_in_current_month()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetFoodUsageLimitAsync(1);
        await database.SeedAnalysisAsync("PendingConfirmation", ClockNow.UtcDateTime.AddMonths(-1));
        var service = database.CreateService(new FakeProvider());

        var access = await service.GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(0, access.Value!.UsedCount);
        Assert.True(access.Value.CanAnalyze);
    }

    [Fact]
    public async Task Confirmed_and_pending_analyses_both_count_toward_usage()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetFoodUsageLimitAsync(2);
        await database.SeedAnalysisAsync("PendingConfirmation", ClockNow.UtcDateTime);
        await database.SeedAnalysisAsync("Confirmed", ClockNow.UtcDateTime.AddMinutes(1));
        var service = database.CreateService(new FakeProvider());

        var access = await service.GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.Equal(2, access.Value!.UsedCount);
        Assert.False(access.Value.CanAnalyze);
    }

    [Fact]
    public async Task One_users_food_usage_does_not_affect_another_user()
    {
        var first = await TestDatabase.CreateAsync();
        await first.SetFoodUsageLimitAsync(1);
        var secondId = await first.AddUserAsync();
        var service = first.CreateService(new FakeProvider());

        Assert.Equal(
            FoodPhotoOutcome.Success,
            (await service.AnalyzeAsync(first.UserId, "token", "image/jpeg", "a.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(
            FoodPhotoOutcome.SubscriptionRequired,
            (await service.AnalyzeAsync(first.UserId, "token", "image/jpeg", "b.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(
            FoodPhotoOutcome.Success,
            (await service.AnalyzeAsync(secondId, "token", "image/jpeg", "c.jpg", TinyJpeg, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Premium_user_is_not_capped_by_free_usage_limit()
    {
        var database = await TestDatabase.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.SetFoodUsageLimitAsync(1);
        var provider = new FakeProvider();
        var service = database.CreateService(provider);

        Assert.Equal(
            FoodPhotoOutcome.Success,
            (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "a.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(
            FoodPhotoOutcome.Success,
            (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "b.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(2, provider.Calls);
    }

    [Fact]
    public async Task Expired_and_cancelled_premium_fall_back_to_free_limit()
    {
        var database = await TestDatabase.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        await database.SetSubscriptionStatusAsync("Expired", endDate: DateOnly.FromDateTime(ClockNow.UtcDateTime).AddDays(-1));
        await database.SetFoodUsageLimitAsync(1);
        var service = database.CreateService(new FakeProvider());

        Assert.Equal(
            FoodPhotoOutcome.Success,
            (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "a.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(
            FoodPhotoOutcome.SubscriptionRequired,
            (await service.AnalyzeAsync(database.UserId, "token", "image/jpeg", "b.jpg", TinyJpeg, CancellationToken.None)).Outcome);

        var cancelled = await TestDatabase.CreateAsync();
        await cancelled.AddSubscriptionAsync("Premium");
        await cancelled.SetSubscriptionStatusAsync("Cancelled");
        await cancelled.SetFoodUsageLimitAsync(1);
        var cancelledService = cancelled.CreateService(new FakeProvider());
        Assert.Equal(
            FoodPhotoOutcome.Success,
            (await cancelledService.AnalyzeAsync(cancelled.UserId, "token", "image/jpeg", "a.jpg", TinyJpeg, CancellationToken.None)).Outcome);
        Assert.Equal(
            FoodPhotoOutcome.SubscriptionRequired,
            (await cancelledService.AnalyzeAsync(cancelled.UserId, "token", "image/jpeg", "b.jpg", TinyJpeg, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Provider_failure_does_not_persist_or_consume_allowance()
    {
        var database = await TestDatabase.CreateAsync();
        await database.SetFoodUsageLimitAsync(1);
        var service = database.CreateService(new FakeProvider { Fail = true });

        var result = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.ProviderUnavailable, result.Outcome);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.FoodPhotoAnalyses.CountAsync());
        Assert.Equal(0, await db.MediaFiles.CountAsync(item => item.MediaType == "FoodPhoto"));
        var access = await database.CreateService(new FakeProvider()).GetAccessAsync(database.UserId, CancellationToken.None);
        Assert.True(access.Value!.CanAnalyze);
        Assert.Equal(0, access.Value.UsedCount);
    }

    [Fact]
    public async Task Invalid_image_is_rejected_without_provider_call()
    {
        var database = await TestDatabase.CreateAsync();
        var provider = new FakeProvider();
        var service = database.CreateService(provider);

        var result = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/gif",
            "x.gif",
            [1, 2, 3],
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.InvalidRequest, result.Outcome);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task Another_users_analysis_is_not_visible()
    {
        var owner = await TestDatabase.CreateAsync();
        var other = await owner.AddUserAsync();
        var service = owner.CreateService(new FakeProvider());
        var created = await service.AnalyzeAsync(
            owner.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);

        var peek = await service.GetAsync(other, created.Value!.AnalysisId, "token", CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.NotFound, peek.Outcome);

        var listed = await service.ListAsync(other, CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.Success, listed.Outcome);
        Assert.Empty(listed.Value!);
    }

    [Fact]
    public async Task Successful_analysis_persists_items_and_history()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, created.Outcome);
        Assert.Equal("PendingConfirmation", created.Value!.Status);
        Assert.NotEmpty(created.Value.Items);

        var listed = await service.ListAsync(database.UserId, CancellationToken.None);
        Assert.Equal(created.Value.AnalysisId, Assert.Single(listed.Value!).AnalysisId);

        var loaded = await service.GetAsync(database.UserId, created.Value.AnalysisId, "token", CancellationToken.None);
        Assert.Equal(created.Value.Items.Count, loaded.Value!.Items.Count);
        Assert.Equal("Test chicken breast", loaded.Value.Items[0].Description);
    }

    [Fact]
    public async Task Unconfigured_provider_returns_unavailable()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new UnconfiguredFoodPhotoAnalysisProvider());
        var result = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.ProviderUnavailable, result.Outcome);
    }

    [Fact]
    public async Task Confirm_creates_ai_food_log_and_links_items()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.Success, created.Outcome);
        Assert.Equal("PendingConfirmation", created.Value!.Status);
        Assert.Null(created.Value.FoodLogId);

        var confirmed = await service.ConfirmAsync(
            database.UserId,
            created.Value.AnalysisId,
            "token",
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, confirmed.Outcome);
        Assert.Equal("Confirmed", confirmed.Value!.Status);
        Assert.NotNull(confirmed.Value.FoodLogId);
        Assert.NotNull(confirmed.Value.ConfirmedAt);
        Assert.All(confirmed.Value.Items, item => Assert.NotNull(item.FoodLogItemId));

        await using var db = database.CreateContext();
        var log = await db.FoodLogs.SingleAsync(item => item.FoodLogID == confirmed.Value.FoodLogId);
        Assert.Equal(database.UserId, log.UserID);
        Assert.Equal("AI", log.Source);
        Assert.True(log.ConfirmedByUser);
        Assert.Equal(120m, log.QuantityGrams);
        Assert.Equal(200m, log.EstimatedCalories);
        Assert.Equal(35m, log.ProteinG);

        var logItems = await db.FoodLogItems
            .Where(item => item.FoodLogID == log.FoodLogID)
            .OrderBy(item => item.SortOrder)
            .ToListAsync();
        Assert.Equal("Test chicken breast", Assert.Single(logItems).Description);

        var analysis = await db.FoodPhotoAnalyses.SingleAsync(item => item.AnalysisID == created.Value.AnalysisId);
        Assert.Equal("Confirmed", analysis.Status);
        Assert.Equal(log.FoodLogID, analysis.FoodLogID);
        Assert.NotNull(analysis.ConfirmedAt);

        var analysisItem = await db.FoodPhotoAnalysisItems.SingleAsync(item => item.AnalysisID == analysis.AnalysisID);
        Assert.Equal(logItems[0].FoodLogItemID, analysisItem.FoodLogItemID);
    }

    [Fact]
    public async Task Confirm_is_idempotent_and_does_not_duplicate_food_logs()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);

        var first = await service.ConfirmAsync(
            database.UserId,
            created.Value!.AnalysisId,
            "token",
            CancellationToken.None);
        var second = await service.ConfirmAsync(
            database.UserId,
            created.Value.AnalysisId,
            "token",
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, first.Outcome);
        Assert.Equal(FoodPhotoOutcome.Success, second.Outcome);
        Assert.Equal(first.Value!.FoodLogId, second.Value!.FoodLogId);

        await using var db = database.CreateContext();
        Assert.Equal(1, await db.FoodLogs.CountAsync(item => item.UserID == database.UserId));
        Assert.Equal(1, await db.FoodLogItems.CountAsync());
    }

    [Fact]
    public async Task Confirm_rejects_another_users_analysis()
    {
        var owner = await TestDatabase.CreateAsync();
        var other = await owner.AddUserAsync();
        var service = owner.CreateService(new FakeProvider());
        var created = await service.AnalyzeAsync(
            owner.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);

        var result = await service.ConfirmAsync(
            other,
            created.Value!.AnalysisId,
            "token",
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.NotFound, result.Outcome);

        await using var db = owner.CreateContext();
        Assert.Equal(0, await db.FoodLogs.CountAsync());
        var analysis = await db.FoodPhotoAnalyses.SingleAsync(item => item.AnalysisID == created.Value.AnalysisId);
        Assert.Equal("PendingConfirmation", analysis.Status);
        Assert.Null(analysis.FoodLogID);
    }

    [Fact]
    public async Task Confirm_rejects_missing_discarded_and_empty_analyses()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());

        var missing = await service.ConfirmAsync(
            database.UserId,
            Guid.NewGuid(),
            "token",
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.NotFound, missing.Outcome);

        var discardedId = await database.SeedPendingOrDiscardedAsync("Discarded", withItems: true);
        var discarded = await service.ConfirmAsync(
            database.UserId,
            discardedId,
            "token",
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.InvalidRequest, discarded.Outcome);
        Assert.Contains("discarded", discarded.Message, StringComparison.OrdinalIgnoreCase);

        var emptyId = await database.SeedPendingOrDiscardedAsync("PendingConfirmation", withItems: false);
        var empty = await service.ConfirmAsync(
            database.UserId,
            emptyId,
            "token",
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.InvalidRequest, empty.Outcome);
        Assert.Contains("no detected foods", empty.Message, StringComparison.OrdinalIgnoreCase);

        await using var db = database.CreateContext();
        Assert.Equal(0, await db.FoodLogs.CountAsync());
    }

    [Fact]
    public async Task Analyze_alone_does_not_create_a_food_log()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, created.Outcome);
        await using var db = database.CreateContext();
        Assert.Equal(0, await db.FoodLogs.CountAsync());
        Assert.Equal("PendingConfirmation", created.Value!.Status);
    }

    [Fact]
    public async Task Confirm_rejects_missing_zero_and_negative_grams_without_creating_logs()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());

        foreach (var grams in new decimal?[] { null, 0m, -5m })
        {
            var analysisId = await database.SeedPendingWithQuantityAsync(grams);
            var result = await service.ConfirmAsync(
                database.UserId,
                analysisId,
                "token",
                CancellationToken.None);

            Assert.Equal(FoodPhotoOutcome.InvalidRequest, result.Outcome);
            Assert.Contains("portion size", result.Message, StringComparison.OrdinalIgnoreCase);

            await using var db = database.CreateContext();
            var analysis = await db.FoodPhotoAnalyses.SingleAsync(item => item.AnalysisID == analysisId);
            Assert.Equal("PendingConfirmation", analysis.Status);
            Assert.Null(analysis.FoodLogID);
        }

        await using (var db = database.CreateContext())
        {
            Assert.Equal(0, await db.FoodLogs.CountAsync());
            Assert.Equal(0, await db.FoodLogItems.CountAsync());
        }
    }

    [Fact]
    public async Task Confirm_preserves_valid_positive_ai_grams()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider(quantityGrams: 87.5m, calories: 150m));
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);
        var confirmed = await service.ConfirmAsync(
            database.UserId,
            created.Value!.AnalysisId,
            "token",
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, confirmed.Outcome);
        await using var db = database.CreateContext();
        var log = await db.FoodLogs.SingleAsync();
        Assert.Equal(87.5m, log.QuantityGrams);
        Assert.Equal(150m, log.EstimatedCalories);
        Assert.Equal(87.5m, await db.FoodLogItems.Select(item => item.QuantityGrams).SingleAsync());
    }

    [Fact]
    public async Task Analyze_preserves_null_ai_grams_without_inventing_one()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider(quantityGrams: null, calories: 90m));
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, created.Outcome);
        Assert.Null(created.Value!.Items[0].QuantityGrams);
        Assert.Equal("PendingConfirmation", created.Value.Status);

        await using var db = database.CreateContext();
        var stored = await db.FoodPhotoAnalysisItems.SingleAsync();
        Assert.Null(stored.QuantityGrams);
        Assert.Equal(0, await db.FoodLogs.CountAsync());
    }

    [Fact]
    public async Task Correct_scales_portion_and_confirm_uses_corrected_values()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider(quantityGrams: 100m, calories: 200m));
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);
        var itemId = created.Value!.Items[0].ItemId;

        var corrected = await service.CorrectItemsAsync(
            database.UserId,
            created.Value.AnalysisId,
            new FoodPhotoCorrectionRequest
            {
                Items =
                [
                    new FoodPhotoItemCorrectionRequest { ItemId = itemId, QuantityGrams = 50m }
                ]
            },
            "token",
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, corrected.Outcome);
        Assert.True(corrected.Value!.Items[0].IsUserCorrected);
        Assert.Equal(50m, corrected.Value.Items[0].QuantityGrams);
        Assert.Equal(100m, corrected.Value.Items[0].EstimatedCalories);
        Assert.Equal(FoodPhotoNutritionCorrection.SourceScaled, corrected.Value.Items[0].NutritionSource);
        Assert.Equal(0, await CountFoodLogsAsync(database));

        var reloaded = await service.GetAsync(
            database.UserId,
            created.Value.AnalysisId,
            "token",
            CancellationToken.None);
        Assert.Equal(50m, reloaded.Value!.Items[0].QuantityGrams);
        Assert.True(reloaded.Value.Items[0].IsUserCorrected);

        var confirmed = await service.ConfirmAsync(
            database.UserId,
            created.Value.AnalysisId,
            "token",
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.Success, confirmed.Outcome);
        await using var db = database.CreateContext();
        var log = await db.FoodLogs.SingleAsync();
        Assert.Equal(50m, log.QuantityGrams);
        Assert.Equal(100m, log.EstimatedCalories);
        Assert.Equal(50m, await db.FoodLogItems.Select(item => item.QuantityGrams).SingleAsync());
    }

    [Fact]
    public async Task Correct_identity_without_catalog_clears_macros_and_blocks_misleading_scale()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider(quantityGrams: 100m, calories: 200m));
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);

        var corrected = await service.CorrectItemsAsync(
            database.UserId,
            created.Value!.AnalysisId,
            new FoodPhotoCorrectionRequest
            {
                Items =
                [
                    new FoodPhotoItemCorrectionRequest
                    {
                        ItemId = created.Value.Items[0].ItemId,
                        Description = "Definitely not a catalog food xyzzy",
                        QuantityGrams = 100m
                    }
                ]
            },
            "token",
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, corrected.Outcome);
        Assert.Equal("Definitely not a catalog food xyzzy", corrected.Value!.Items[0].Description);
        Assert.Null(corrected.Value.Items[0].EstimatedCalories);
        Assert.Equal(FoodPhotoNutritionCorrection.SourceUnavailable, corrected.Value.Items[0].NutritionSource);
    }

    [Fact]
    public async Task Correct_uses_catalog_per_100g_when_name_matches()
    {
        var database = await TestDatabase.CreateAsync();
        string foodName;
        decimal? caloriesPer100;
        await using (var db = database.CreateContext())
        {
            var food = await db.Foods.AsNoTracking().FirstAsync(item => item.CaloriesPer100g != null);
            foodName = food.Name;
            caloriesPer100 = food.CaloriesPer100g;
        }

        var service = database.CreateService(new FakeProvider(quantityGrams: 100m, calories: 999m));
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);

        var corrected = await service.CorrectItemsAsync(
            database.UserId,
            created.Value!.AnalysisId,
            new FoodPhotoCorrectionRequest
            {
                Items =
                [
                    new FoodPhotoItemCorrectionRequest
                    {
                        ItemId = created.Value.Items[0].ItemId,
                        Description = foodName,
                        QuantityGrams = 100m
                    }
                ]
            },
            "token",
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, corrected.Outcome);
        Assert.Equal(FoodPhotoNutritionCorrection.SourceCatalog, corrected.Value!.Items[0].NutritionSource);
        Assert.Equal(caloriesPer100, corrected.Value.Items[0].EstimatedCalories);
        Assert.True(corrected.Value.Items[0].IsUserCorrected);
    }

    [Fact]
    public async Task Correct_updates_multiple_items_independently()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider(quantityGrams: 100m, calories: 200m));
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);
        var firstId = created.Value!.Items[0].ItemId;
        Guid secondId;
        await using (var db = database.CreateContext())
        {
            secondId = Guid.NewGuid();
            db.FoodPhotoAnalysisItems.Add(new FoodPhotoAnalysisItem
            {
                ItemID = secondId,
                AnalysisID = created.Value.AnalysisId,
                Description = "Test rice bowl",
                QuantityGrams = 200m,
                EstimatedCalories = 300m,
                ProteinG = 6m,
                CarbsG = 60m,
                FatG = 2m,
                IsUserCorrected = false,
                SortOrder = 1
            });
            await db.SaveChangesAsync();
        }

        var corrected = await service.CorrectItemsAsync(
            database.UserId,
            created.Value.AnalysisId,
            new FoodPhotoCorrectionRequest
            {
                Items =
                [
                    new FoodPhotoItemCorrectionRequest { ItemId = firstId, QuantityGrams = 50m },
                    new FoodPhotoItemCorrectionRequest { ItemId = secondId, QuantityGrams = 100m }
                ]
            },
            "token",
            CancellationToken.None);

        Assert.Equal(FoodPhotoOutcome.Success, corrected.Outcome);
        Assert.Equal(2, corrected.Value!.Items.Count);
        var first = corrected.Value.Items.Single(item => item.ItemId == firstId);
        var second = corrected.Value.Items.Single(item => item.ItemId == secondId);
        Assert.Equal(50m, first.QuantityGrams);
        Assert.Equal(100m, first.EstimatedCalories);
        Assert.Equal(100m, second.QuantityGrams);
        Assert.Equal(150m, second.EstimatedCalories);
        Assert.All(corrected.Value.Items, item => Assert.True(item.IsUserCorrected));
    }

    [Fact]
    public async Task Correct_rejects_confirmed_discarded_foreign_and_invalid_quantity()
    {
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);
        var itemId = created.Value!.Items[0].ItemId;

        var invalid = await service.CorrectItemsAsync(
            database.UserId,
            created.Value.AnalysisId,
            new FoodPhotoCorrectionRequest
            {
                Items = [new FoodPhotoItemCorrectionRequest { ItemId = itemId, QuantityGrams = 0m }]
            },
            "token",
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.InvalidRequest, invalid.Outcome);

        var other = await database.AddUserAsync();
        var foreign = await service.CorrectItemsAsync(
            other,
            created.Value.AnalysisId,
            new FoodPhotoCorrectionRequest
            {
                Items = [new FoodPhotoItemCorrectionRequest { ItemId = itemId, QuantityGrams = 80m }]
            },
            "token",
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.NotFound, foreign.Outcome);

        await service.ConfirmAsync(database.UserId, created.Value.AnalysisId, "token", CancellationToken.None);
        var afterConfirm = await service.CorrectItemsAsync(
            database.UserId,
            created.Value.AnalysisId,
            new FoodPhotoCorrectionRequest
            {
                Items = [new FoodPhotoItemCorrectionRequest { ItemId = itemId, QuantityGrams = 80m }]
            },
            "token",
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.InvalidRequest, afterConfirm.Outcome);
        Assert.Contains("Confirmed", afterConfirm.Message, StringComparison.OrdinalIgnoreCase);

        var discardedId = await database.SeedPendingOrDiscardedAsync("Discarded", withItems: true);
        var discarded = await service.CorrectItemsAsync(
            database.UserId,
            discardedId,
            new FoodPhotoCorrectionRequest
            {
                Items =
                [
                    new FoodPhotoItemCorrectionRequest
                    {
                        ItemId = await database.FirstItemIdAsync(discardedId),
                        QuantityGrams = 40m
                    }
                ]
            },
            "token",
            CancellationToken.None);
        Assert.Equal(FoodPhotoOutcome.InvalidRequest, discarded.Outcome);
    }

    private static async Task<int> CountFoodLogsAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        return await db.FoodLogs.CountAsync();
    }

    [Fact]
    public async Task Concurrent_confirm_on_inmemory_provider_stays_idempotent_when_serialized()
    {
        // InMemory skips FOR UPDATE; sequential confirm still proves the idempotent path.
        var database = await TestDatabase.CreateAsync();
        var service = database.CreateService(new FakeProvider());
        var created = await service.AnalyzeAsync(
            database.UserId,
            "token",
            "image/jpeg",
            "meal.jpg",
            TinyJpeg,
            CancellationToken.None);

        var first = await service.ConfirmAsync(
            database.UserId,
            created.Value!.AnalysisId,
            "token",
            CancellationToken.None);
        var secondTask = service.ConfirmAsync(
            database.UserId,
            created.Value.AnalysisId,
            "token",
            CancellationToken.None);
        var thirdTask = service.ConfirmAsync(
            database.UserId,
            created.Value.AnalysisId,
            "token",
            CancellationToken.None);
        var rest = await Task.WhenAll(secondTask, thirdTask);

        Assert.Equal(FoodPhotoOutcome.Success, first.Outcome);
        Assert.All(rest, result => Assert.Equal(FoodPhotoOutcome.Success, result.Outcome));
        Assert.All(rest, result => Assert.Equal(first.Value!.FoodLogId, result.Value!.FoodLogId));

        await using var db = database.CreateContext();
        Assert.Equal(1, await db.FoodLogs.CountAsync());
        Assert.Equal(1, await db.FoodLogItems.CountAsync());
    }

    [Fact]
    public void Quantity_validation_rejects_invalid_grams_without_inventing_one()
    {
        Assert.False(FoodPhotoAnalysisService.IsValidPositiveGrams(null));
        Assert.False(FoodPhotoAnalysisService.IsValidPositiveGrams(0m));
        Assert.False(FoodPhotoAnalysisService.IsValidPositiveGrams(-1m));
        Assert.True(FoodPhotoAnalysisService.IsValidPositiveGrams(1m));
        Assert.True(FoodPhotoAnalysisService.IsValidPositiveGrams(120.25m));

        var items = new List<FoodPhotoAnalysisItem>
        {
            new()
            {
                ItemID = Guid.NewGuid(),
                AnalysisID = Guid.NewGuid(),
                Description = "Rice",
                QuantityGrams = null,
                SortOrder = 0
            }
        };
        Assert.False(FoodPhotoAnalysisService.TryValidateConfirmableQuantities(items, out var message));
        Assert.Contains("portion size", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("1 g", message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeProvider : IFoodPhotoAnalysisProvider
    {
        private readonly decimal? _quantityGrams;
        private readonly decimal? _calories;

        public FakeProvider(decimal? quantityGrams = 120m, decimal? calories = 200m)
        {
            _quantityGrams = quantityGrams;
            _calories = calories;
        }

        public int Calls { get; private set; }
        public bool Fail { get; set; }
        // FR-024: when set, the provider finds no food in the photo (an empty item list).
        public bool NoFood { get; set; }
        public bool IsConfigured => true;

        public Task<FoodPhotoAnalysisProviderResult> AnalyzeAsync(
            FoodPhotoAnalysisProviderRequest request,
            CancellationToken cancellationToken)
        {
            Calls++;
            if (Fail)
            {
                throw new FoodPhotoAnalysisUnavailableException("Provider failed for tests.");
            }

            if (NoFood)
            {
                return Task.FromResult(new FoodPhotoAnalysisProviderResult([], IsLiveProvider: false, ProviderName: "Test"));
            }

            return Task.FromResult(new FoodPhotoAnalysisProviderResult(
                [
                    new FoodPhotoDetectedItem("Test chicken breast", _quantityGrams, _calories, 35m, 0m, 5m)
                ],
                IsLiveProvider: true,
                ProviderName: "Fake"));
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public void SetUtcNow(DateTimeOffset value) => _now = value;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class RecordingStorage : IBodyPhotoStorage
    {
        public int Uploads { get; private set; }

        public Task<BodyPhotoStorageResult> UploadAsync(
            Guid userId,
            string accessToken,
            string safeFileName,
            string contentType,
            Stream content,
            CancellationToken cancellationToken)
        {
            Uploads++;
            return Task.FromResult(new BodyPhotoStorageResult(
                BodyPhotoStorageStatus.Success,
                StoragePath: $"{userId:D}/{safeFileName}"));
        }

        public Task<BodyPhotoStorageResult> DeleteAsync(
            Guid userId,
            string accessToken,
            string storagePath,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success));

        public Task<BodyPhotoSignedUrlResult> CreateSignedUrlAsync(
            Guid userId,
            string accessToken,
            string storagePath,
            int expiresInSeconds,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Success,
                SignedUrl: $"https://example.test/{storagePath}",
                ExpiresAt: ClockNow.AddMinutes(15)));
    }

    private sealed class TestDatabase : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<TestDatabase> CreateAsync()
        {
            var database = new TestDatabase();
            await using var db = database.CreateContext();
            await db.Database.EnsureCreatedAsync();
            await AddUserRowsAsync(db, database.UserId);
            await db.SaveChangesAsync();
            return database;
        }

        public async Task<Guid> AddUserAsync()
        {
            var userId = Guid.NewGuid();
            await using var db = CreateContext();
            await AddUserRowsAsync(db, userId);
            await db.SaveChangesAsync();
            return userId;
        }

        public FoodPhotoAnalysisService CreateService(IFoodPhotoAnalysisProvider provider) =>
            CreateService(provider, new FixedTimeProvider(ClockNow));

        public FoodPhotoAnalysisService CreateService(IFoodPhotoAnalysisProvider provider, TimeProvider clock) =>
            new(this, Storage, provider, clock, PassthroughPlanAccessLoader.Instance);

        // FR-024: shared by every service this test database creates, so tests can see uploads.
        public RecordingStorage Storage { get; } = new();

        public async Task AddSubscriptionAsync(string planCode)
        {
            await using var db = CreateContext();
            var plan = await db.SubscriptionPlans.SingleAsync(item => item.Code == planCode);
            db.Subscriptions.Add(new Subscription
            {
                SubscriptionID = Guid.NewGuid(),
                UserID = UserId,
                SubscriptionPlanID = plan.SubscriptionPlanID,
                StartDate = DateOnly.FromDateTime(ClockNow.UtcDateTime).AddDays(-5),
                EndDate = DateOnly.FromDateTime(ClockNow.UtcDateTime).AddDays(20),
                Status = "Active"
            });
            await db.SaveChangesAsync();
        }

        public async Task SetSubscriptionStatusAsync(string status, DateOnly? endDate = null)
        {
            await using var db = CreateContext();
            var subscription = await db.Subscriptions.SingleAsync(item => item.UserID == UserId);
            subscription.Status = status;
            if (endDate is not null)
            {
                subscription.EndDate = endDate.Value;
            }

            await db.SaveChangesAsync();
        }

        public async Task SetFoodUsageLimitAsync(int limit)
        {
            await using var db = CreateContext();
            var free = await db.SubscriptionPlans.SingleAsync(item => item.Code == "Free");
            var entitlement = await db.PlanEntitlements.SingleAsync(item =>
                item.SubscriptionPlanID == free.SubscriptionPlanID
                && item.FeatureCode == "FoodPhotoAnalysis");
            entitlement.UsageLimit = limit;
            await db.SaveChangesAsync();
        }

        public async Task SeedAnalysisAsync(string status, DateTime createdAtUtc)
        {
            await using var db = CreateContext();
            var mediaId = Guid.NewGuid();
            db.MediaFiles.Add(new MediaFile
            {
                MediaID = mediaId,
                UserID = UserId,
                StoragePath = $"{UserId:D}/seed-{mediaId:N}.jpg",
                MediaType = "FoodPhoto",
                BodyView = null,
                CreatedAt = createdAtUtc
            });
            db.FoodPhotoAnalyses.Add(new FoodPhotoAnalysis
            {
                AnalysisID = Guid.NewGuid(),
                UserID = UserId,
                MediaID = mediaId,
                CreatedAt = createdAtUtc,
                Status = status
            });
            // Confirmed normally requires FoodLogID on PostgreSQL; InMemory skips that check,
            // which is enough for monthly usage counting tests.
            await db.SaveChangesAsync();
        }

        public async Task<Guid> SeedPendingOrDiscardedAsync(string status, bool withItems)
        {
            await using var db = CreateContext();
            var mediaId = Guid.NewGuid();
            var analysisId = Guid.NewGuid();
            db.MediaFiles.Add(new MediaFile
            {
                MediaID = mediaId,
                UserID = UserId,
                StoragePath = $"{UserId:D}/seed-{mediaId:N}.jpg",
                MediaType = "FoodPhoto",
                BodyView = null,
                CreatedAt = ClockNow.UtcDateTime
            });
            db.FoodPhotoAnalyses.Add(new FoodPhotoAnalysis
            {
                AnalysisID = analysisId,
                UserID = UserId,
                MediaID = mediaId,
                CreatedAt = ClockNow.UtcDateTime,
                Status = status
            });
            if (withItems)
            {
                db.FoodPhotoAnalysisItems.Add(new FoodPhotoAnalysisItem
                {
                    ItemID = Guid.NewGuid(),
                    AnalysisID = analysisId,
                    Description = "Seeded item",
                    QuantityGrams = 50m,
                    EstimatedCalories = 80m,
                    ProteinG = 10m,
                    CarbsG = 2m,
                    FatG = 1m,
                    IsUserCorrected = false,
                    SortOrder = 0
                });
            }

            await db.SaveChangesAsync();
            return analysisId;
        }

        public async Task<Guid> FirstItemIdAsync(Guid analysisId)
        {
            await using var db = CreateContext();
            return await db.FoodPhotoAnalysisItems
                .Where(item => item.AnalysisID == analysisId)
                .Select(item => item.ItemID)
                .SingleAsync();
        }

        public async Task<Guid> SeedPendingWithQuantityAsync(decimal? quantityGrams)
        {
            await using var db = CreateContext();
            var mediaId = Guid.NewGuid();
            var analysisId = Guid.NewGuid();
            db.MediaFiles.Add(new MediaFile
            {
                MediaID = mediaId,
                UserID = UserId,
                StoragePath = $"{UserId:D}/qty-{mediaId:N}.jpg",
                MediaType = "FoodPhoto",
                BodyView = null,
                CreatedAt = ClockNow.UtcDateTime
            });
            db.FoodPhotoAnalyses.Add(new FoodPhotoAnalysis
            {
                AnalysisID = analysisId,
                UserID = UserId,
                MediaID = mediaId,
                CreatedAt = ClockNow.UtcDateTime,
                Status = "PendingConfirmation"
            });
            db.FoodPhotoAnalysisItems.Add(new FoodPhotoAnalysisItem
            {
                ItemID = Guid.NewGuid(),
                AnalysisID = analysisId,
                Description = "Quantity probe",
                QuantityGrams = quantityGrams,
                EstimatedCalories = 90m,
                ProteinG = 8m,
                CarbsG = 4m,
                FatG = 2m,
                IsUserCorrected = false,
                SortOrder = 0
            });
            await db.SaveChangesAsync();
            return analysisId;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        private static Task AddUserRowsAsync(ApplicationDbContext db, Guid userId)
        {
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "Food Photo Tester",
                Email = $"{userId:N}@example.test",
                Role = "User",
                CreatedAt = ClockNow.UtcDateTime
            });
            db.UserProfiles.Add(new UserProfile
            {
                UserID = userId,
                DateOfBirth = new DateOnly(1996, 5, 1),
                Gender = "Female",
                HeightCm = 165m,
                WeightKg = 65m,
                ActivityLevel = "ModeratelyActive",
                WorkoutType = "Mixed",
                Goal = "LoseWeight",
                PreferredMealsPerDay = 3,
                TimeZone = "Asia/Beirut"
            });
            return Task.CompletedTask;
        }
    }
}
