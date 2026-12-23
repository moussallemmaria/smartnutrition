using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Assessments;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

public class BodyAssessmentTests
{
    private static readonly byte[] Jpeg =
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];

    private static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52
    ];

    private static readonly byte[] Webp =
    [
        (byte)'R', (byte)'I', (byte)'F', (byte)'F',
        0x10, 0x00, 0x00, 0x00,
        (byte)'W', (byte)'E', (byte)'B', (byte)'P',
        (byte)'V', (byte)'P', (byte)'8', (byte)' '
    ];

    [Fact]
    public async Task Simulated_provider_never_takes_image_bytes_and_labels_results()
    {
        var method = typeof(IBodyAssessmentAiProvider).GetMethod(nameof(IBodyAssessmentAiProvider.AnalyzeAsync));
        Assert.NotNull(method);
        Assert.DoesNotContain(
            method!.GetParameters(),
            parameter => parameter.ParameterType == typeof(byte[])
                || parameter.ParameterType == typeof(Stream)
                || parameter.ParameterType == typeof(ReadOnlyMemory<byte>));

        var provider = new SimulatedBodyAssessmentAiProvider();
        var result = await provider.AnalyzeAsync(
            new BodyAssessmentAiRequest(Guid.NewGuid(), Guid.NewGuid(), ["Front", "Back"]),
            CancellationToken.None);

        Assert.True(result.IsSimulated);
        Assert.Contains("SIMULATED", result.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Front", result.Summary, StringComparison.Ordinal);
        Assert.Contains("Back", result.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("body fat", result.Summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("%", result.Summary, StringComparison.Ordinal);
        Assert.Contains("not a genuine AI body assessment", result.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Top")]
    [InlineData("")]
    [InlineData(null)]
    public void Validation_rejects_invalid_views(string? view)
    {
        Assert.False(BodyPhotoValidation.TryValidate(
            view, "image/jpeg", "a.jpg", Jpeg,
            out _, out _, out _, out var reason));
        Assert.Equal(BodyPhotoInvalidReason.InvalidView, reason);
    }

    [Fact]
    public void Validation_rejects_empty_oversized_and_wrong_extension()
    {
        Assert.False(BodyPhotoValidation.TryValidate(
            "Front", "image/jpeg", "a.jpg", ReadOnlySpan<byte>.Empty,
            out _, out _, out _, out var emptyReason));
        Assert.Equal(BodyPhotoInvalidReason.EmptyFile, emptyReason);

        var huge = new byte[BodyPhotoValidation.MaxBytes + 1];
        huge[0] = 0xFF;
        huge[1] = 0xD8;
        huge[2] = 0xFF;
        Assert.False(BodyPhotoValidation.TryValidate(
            "Front", "image/jpeg", "a.jpg", huge,
            out _, out _, out _, out var largeReason));
        Assert.Equal(BodyPhotoInvalidReason.TooLarge, largeReason);

        Assert.False(BodyPhotoValidation.TryValidate(
            "Front", "image/gif", "a.gif", Jpeg,
            out _, out _, out _, out var typeReason));
        Assert.Equal(BodyPhotoInvalidReason.UnsupportedType, typeReason);

        Assert.False(BodyPhotoValidation.TryValidate(
            "Front", "image/jpeg", "a.gif", Jpeg,
            out _, out _, out _, out var extensionReason));
        Assert.Equal(BodyPhotoInvalidReason.UnsupportedType, extensionReason);
    }

    [Fact]
    public void Validation_rejects_content_mismatch_and_accepts_known_types()
    {
        Assert.False(BodyPhotoValidation.TryValidate(
            "Side", "image/png", "a.png", Jpeg,
            out _, out _, out _, out var mismatch));
        Assert.Equal(BodyPhotoInvalidReason.ContentMismatch, mismatch);

        Assert.True(BodyPhotoValidation.TryValidate(
            "Front", "image/jpeg", "front.jpg", Jpeg,
            out var view, out var type, out var name, out _));
        Assert.Equal("Front", view);
        Assert.Equal("image/jpeg", type);
        Assert.StartsWith("front-", name, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(".jpg", name, StringComparison.OrdinalIgnoreCase);

        Assert.True(BodyPhotoValidation.TryValidate("Side", "image/png", "s.png", Png, out _, out _, out _, out _));
        Assert.True(BodyPhotoValidation.TryValidate("Back", "image/webp", "b.webp", Webp, out _, out _, out _, out _));
    }

    [Fact]
    public async Task Unconfigured_storage_fails_closed()
    {
        var storage = new UnconfiguredBodyPhotoStorage();
        var upload = await storage.UploadAsync(
            Guid.NewGuid(), "token", "front.jpg", "image/jpeg", new MemoryStream(Jpeg), CancellationToken.None);
        Assert.Equal(BodyPhotoStorageStatus.Unavailable, upload.Status);
        Assert.Equal("storage_unavailable", upload.FailureCode);

        var delete = await storage.DeleteAsync(
            Guid.NewGuid(), "token", Guid.NewGuid() + "/front.jpg", CancellationToken.None);
        Assert.Equal(BodyPhotoStorageStatus.Unavailable, delete.Status);
    }

    [Fact]
    public async Task Supabase_storage_rejects_non_owned_delete_paths()
    {
        var storage = new SupabaseBodyPhotoStorage(new HttpClientHandler(), new Uri("https://example.test/"));
        var otherUser = Guid.NewGuid();
        var result = await storage.DeleteAsync(
            Guid.NewGuid(),
            "token",
            otherUser + "/photo.jpg",
            CancellationToken.None);
        Assert.Equal(BodyPhotoStorageStatus.Rejected, result.Status);
        Assert.Equal("invalid_storage_path", result.FailureCode);
    }

    [Fact]
    public void Owned_paths_use_media_path_guard()
    {
        var userId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var path = MediaPathGuard.BuildOwnedPath(userId, "front-abc.jpg");
        Assert.Equal(userId.ToString("D") + "/front-abc.jpg", path);
        Assert.Equal(path, MediaPathGuard.RequireOwnedPath(userId, path));
        Assert.Throws<InvalidOperationException>(() =>
            MediaPathGuard.RequireOwnedPath(userId, Guid.NewGuid() + "/front-abc.jpg"));
    }

    [Fact]
    public async Task Invalid_photo_never_calls_storage()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);

        var result = await service.UploadPhotoAsync(
            db.UserId,
            "token",
            db.AssessmentId,
            "Top",
            "image/jpeg",
            "a.jpg",
            Jpeg,
            CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.InvalidPhoto, result.Outcome);
        Assert.Empty(storage.Uploads);
        Assert.Empty(storage.Objects);
    }

    [Fact]
    public async Task Storage_failure_leaves_database_unchanged()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage { FailNextUpload = true };
        var service = CreateService(db, storage);

        var result = await service.UploadPhotoAsync(
            db.UserId,
            "token",
            db.AssessmentId,
            "Front",
            "image/jpeg",
            "a.jpg",
            Jpeg,
            CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.StorageUnavailable, result.Outcome);
        Assert.Empty(await db.ListMediaAsync());
        Assert.Empty(storage.Deleted);
    }

    [Fact]
    public async Task Database_failure_after_upload_deletes_new_object_and_keeps_old_photo()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);
        var logger = new ListLogger();

        var first = await service.UploadPhotoAsync(
            db.UserId,
            "token",
            db.AssessmentId,
            "Front",
            "image/jpeg",
            "a.jpg",
            Jpeg,
            CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, first.Outcome);
        var oldPath = first.Value!.StoragePath;
        Assert.Contains(oldPath, storage.Objects);

        db.ThrowOnSave = true;
        var failingService = CreateService(db, storage, logger);
        var failed = await failingService.UploadPhotoAsync(
            db.UserId,
            "token",
            db.AssessmentId,
            "Front",
            "image/jpeg",
            "b.jpg",
            Jpeg,
            CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.DatabaseFailed, failed.Outcome);
        Assert.Single(storage.Deleted);
        Assert.DoesNotContain(oldPath, storage.Deleted);
        var media = Assert.Single(await db.ListMediaAsync());
        Assert.Equal(oldPath, media.StoragePath);
        Assert.Contains(logger.Messages, message => message.Contains("removing new storage object", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Replacement_upload_failure_preserves_existing_photo()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);

        var first = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Side", "image/png", "a.png", Png, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, first.Outcome);
        var oldPath = first.Value!.StoragePath;

        storage.FailNextUpload = true;
        var failed = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Side", "image/png", "b.png", Png, CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.StorageUnavailable, failed.Outcome);
        Assert.Empty(storage.Deleted);
        var media = Assert.Single(await db.ListMediaAsync());
        Assert.Equal(oldPath, media.StoragePath);
        Assert.Contains(oldPath, storage.Objects);
    }

    [Fact]
    public async Task Replacement_success_updates_db_then_deletes_old_object()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);

        var first = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Back", "image/webp", "a.webp", Webp, CancellationToken.None);
        var oldPath = first.Value!.StoragePath;

        var second = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Back", "image/webp", "b.webp", Webp, CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.Success, second.Outcome);
        Assert.NotEqual(oldPath, second.Value!.StoragePath);
        Assert.Contains(oldPath, storage.Deleted);
        Assert.DoesNotContain(second.Value.StoragePath, storage.Deleted);
        var media = Assert.Single(await db.ListMediaAsync());
        Assert.Equal(second.Value.StoragePath, media.StoragePath);
    }

    [Fact]
    public async Task Replacement_old_object_delete_failure_enqueues_pending_cleanup()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);

        var first = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Side", "image/png", "a.png", Png, CancellationToken.None);
        var oldPath = first.Value!.StoragePath;

        storage.FailNextDelete = true;
        var replaced = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Side", "image/png", "b.png", Png, CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.StorageCleanupPending, replaced.Outcome);
        Assert.True(replaced.Value!.StorageCleanupPending);
        Assert.NotEqual(oldPath, replaced.Value.StoragePath);
        Assert.Equal(BodyPhotoCleanupStatuses.Pending, replaced.Value.CleanupStatus);
        Assert.Contains(replaced.Value.PendingCleanups, item => item.View == "Side" && item.StoragePath == oldPath);

        var media = Assert.Single(await db.ListMediaAsync());
        Assert.Equal(replaced.Value.StoragePath, media.StoragePath);
        var cleanup = Assert.Single(await db.ListCleanupsAsync());
        Assert.Equal(oldPath, cleanup.StoragePath);
        Assert.Equal(BodyPhotoCleanupStatuses.Pending, cleanup.Status);
        Assert.Equal(1, cleanup.AttemptCount);

        storage.FailNextDelete = false;
        var retried = await service.RetryPhotoCleanupAsync(
            db.UserId, "token", db.AssessmentId, cleanup.CleanupID, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, retried.Outcome);
        Assert.False(retried.Value!.StorageCleanupPending);
        Assert.Contains(oldPath, storage.Deleted);
        Assert.Equal(BodyPhotoCleanupStatuses.Completed, (await db.ListCleanupsAsync()).Single().Status);
    }

    [Fact]
    public async Task Orphan_cleanup_failure_is_logged_and_returns_database_failed()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage { FailNextDelete = true };
        var logger = new ListLogger();
        var service = CreateService(db, storage, logger);

        db.ThrowOnSave = true;
        var failed = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.DatabaseFailed, failed.Outcome);
        Assert.Contains(
            logger.Messages,
            message => message.Contains("Orphan cleanup failed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Removal_whose_follow_up_read_fails_still_reports_success_and_asks_for_refresh()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var logger = new ListLogger();
        var service = CreateService(db, storage, logger);
        var uploaded = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None);
        var path = uploaded.Value!.StoragePath;

        // Removal: 1 = remove row and queue cleanup, 2 = mark cleanup completed, 3 = read the assessment back.
        db.BeginCalls = 0;
        db.FailBeginAtCall = 3;
        var removed = await service.RemovePhotoAsync(db.UserId, "token", db.AssessmentId, "Front", CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.Success, removed.Outcome);
        Assert.True(removed.Value!.RefreshNeeded);
        Assert.False(removed.Value.StorageCleanupPending);
        Assert.Equal(BodyPhotoCleanupStatuses.Completed, removed.Value.CleanupStatus);
        Assert.Empty(removed.Value.UploadedViews);

        // The real state: row gone, Storage object deleted once, cleanup completed.
        db.FailBeginAtCall = null;
        Assert.Empty(await db.ListMediaAsync());
        Assert.Equal([path], storage.Deleted);
        Assert.Equal(BodyPhotoCleanupStatuses.Completed, Assert.Single(await db.ListCleanupsAsync()).Status);
        Assert.Contains(logger.Messages, m => m.Contains("follow-up read failed; returning success with refresh needed", StringComparison.Ordinal));
        Assert.All(logger.Messages, m => Assert.DoesNotContain(db.UserId.ToString(), m, StringComparison.OrdinalIgnoreCase));

        // A repeat (what the old client retry did) changes nothing and reports NotFound.
        var repeated = await service.RemovePhotoAsync(db.UserId, "token", db.AssessmentId, "Front", CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, repeated.Outcome);
        Assert.Single(storage.Deleted);
        Assert.Single(await db.ListCleanupsAsync());

        // The controller answers 200 with the refresh flag, not 503.
        var controllerDb = await FakeUserDatabase.CreateWithUserAsync();
        var controllerService = CreateService(controllerDb, new RecordingStorage());
        await controllerService.UploadPhotoAsync(
            controllerDb.UserId, "token", controllerDb.AssessmentId, "Side", "image/png", "b.png", Png, CancellationToken.None);
        controllerDb.BeginCalls = 0;
        controllerDb.FailBeginAtCall = 3;
        var controller = CreateController(controllerService, controllerDb.UserId);
        var ok = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(await controller.RemovePhoto(controllerDb.AssessmentId, "Side", CancellationToken.None));
        Assert.True(Assert.IsType<SmartNutrition.Models.Account.BodyAssessmentPhotoResponse>(ok.Value).RefreshNeeded);
    }

    [Fact]
    public async Task Removal_failures_before_the_change_is_saved_still_fail()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);
        await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None);

        // The first scope cannot open: nothing is removed and the error is reported as before.
        db.BeginCalls = 0;
        db.FailBeginAtCall = 1;
        await Assert.ThrowsAsync<UserDatabaseUnavailableException>(() =>
            service.RemovePhotoAsync(db.UserId, "token", db.AssessmentId, "Front", CancellationToken.None));

        db.FailBeginAtCall = null;
        Assert.Single(await db.ListMediaAsync());
        Assert.Empty(storage.Deleted);
        Assert.Empty(await db.ListCleanupsAsync());

        // A normal removal still returns the real state without the refresh flag.
        var removed = await service.RemovePhotoAsync(db.UserId, "token", db.AssessmentId, "Front", CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, removed.Outcome);
        Assert.False(removed.Value!.RefreshNeeded);
    }

    [Fact]
    public async Task Completed_cleanup_log_has_no_user_id_or_storage_path()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var logger = new ListLogger();
        var service = CreateService(db, new RecordingStorage(), logger);
        var uploaded = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None);
        var path = uploaded.Value!.StoragePath;

        var removed = await service.RemovePhotoAsync(db.UserId, "token", db.AssessmentId, "Front", CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, removed.Outcome);

        var completed = Assert.Single(logger.Messages, m => m.Contains("storage cleanup completed", StringComparison.Ordinal));
        Assert.Contains($"AssessmentId={db.AssessmentId}", completed, StringComparison.Ordinal);
        Assert.Contains($"CleanupId={removed.Value!.CleanupId}", completed, StringComparison.Ordinal);
        Assert.Contains("AttemptCount=1", completed, StringComparison.Ordinal);
        Assert.DoesNotContain(db.UserId.ToString(), completed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(path, completed, StringComparison.Ordinal);
        Assert.DoesNotContain("StoragePath=", completed, StringComparison.Ordinal);
        Assert.DoesNotContain("UserId=", completed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cleanup_warnings_log_no_user_id_or_full_storage_path()
    {
        // Orphan cleanup after a DB failure (no cleanup row).
        var orphanDb = await FakeUserDatabase.CreateWithUserAsync();
        var orphanLogger = new ListLogger();
        var orphanService = CreateService(orphanDb, new RecordingStorage { FailNextDelete = true }, orphanLogger);
        orphanDb.ThrowOnSave = true;
        Assert.Equal(
            BodyAssessmentOutcome.DatabaseFailed,
            (await orphanService.UploadPhotoAsync(
                orphanDb.UserId, "token", orphanDb.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None)).Outcome);
        var orphan = Assert.Single(orphanLogger.Messages, m => m.Contains("Orphan cleanup failed", StringComparison.Ordinal));
        Assert.Contains($"AssessmentId={orphanDb.AssessmentId}", orphan, StringComparison.Ordinal);
        Assert.Matches(@"ObjectName=front-[0-9a-f]{32}\.jpg", orphan);
        AssertNoUserPath(orphanLogger.Messages, orphanDb.UserId);

        // Replacement whose old object cannot be deleted (queued cleanup), then a remove that stays pending.
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var logger = new ListLogger();
        var service = CreateService(db, storage, logger);
        Assert.Equal(
            BodyAssessmentOutcome.Success,
            (await service.UploadPhotoAsync(
                db.UserId, "token", db.AssessmentId, "Side", "image/png", "a.png", Png, CancellationToken.None)).Outcome);
        storage.FailNextDelete = true;
        Assert.Equal(
            BodyAssessmentOutcome.StorageCleanupPending,
            (await service.UploadPhotoAsync(
                db.UserId, "token", db.AssessmentId, "Side", "image/png", "b.png", Png, CancellationToken.None)).Outcome);
        storage.FailNextDelete = true;
        Assert.Equal(
            BodyAssessmentOutcome.StorageCleanupPending,
            (await service.RemovePhotoAsync(db.UserId, "token", db.AssessmentId, "Side", CancellationToken.None)).Outcome);

        var cleanupIds = (await db.ListCleanupsAsync()).Select(c => c.CleanupID.ToString()).ToList();
        Assert.Contains(logger.Messages, m => m.Contains("cleanup pending after successful replacement", StringComparison.Ordinal)
            && cleanupIds.Any(id => m.Contains($"CleanupId={id}", StringComparison.Ordinal)));
        Assert.Contains(logger.Messages, m => m.Contains("storage cleanup still pending", StringComparison.Ordinal)
            && m.Contains($"AssessmentId={db.AssessmentId}", StringComparison.Ordinal));
        AssertNoUserPath(logger.Messages, db.UserId);

        static void AssertNoUserPath(IEnumerable<string> messages, Guid userId)
        {
            foreach (var message in messages)
            {
                Assert.DoesNotContain(userId.ToString(), message, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(userId.ToString("N"), message, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("StoragePath=", message, StringComparison.Ordinal);
                Assert.DoesNotContain("UserId=", message, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task Analyze_requires_uploaded_views_and_returns_simulated_summary()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);

        var empty = await service.AnalyzeAsync(db.UserId, db.AssessmentId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NoPhotosForAnalyze, empty.Outcome);

        Assert.Equal(
            BodyAssessmentOutcome.Success,
            (await service.UploadPhotoAsync(
                db.UserId, "token", db.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None))
            .Outcome);

        var analyzed = await service.AnalyzeAsync(db.UserId, db.AssessmentId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, analyzed.Outcome);
        Assert.True(analyzed.Value!.IsSimulated);
        Assert.Contains("SIMULATED", analyzed.Value.EstimateSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Front", analyzed.Value.EstimateSummary, StringComparison.Ordinal);
        Assert.DoesNotContain("body fat", analyzed.Value.EstimateSummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cross_user_assessment_access_returns_not_found()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);
        var stranger = Guid.NewGuid();

        var get = await service.GetAsync(stranger, "token", db.AssessmentId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, get.Outcome);

        var upload = await service.UploadPhotoAsync(
            stranger, "token", db.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, upload.Outcome);
        Assert.Empty(storage.Uploads);

        var remove = await service.RemovePhotoAsync(
            stranger, "token", db.AssessmentId, "Front", CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, remove.Outcome);

        var analyze = await service.AnalyzeAsync(stranger, db.AssessmentId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, analyze.Outcome);
    }

    [Fact]
    public async Task Upload_and_get_include_signed_preview_urls_for_own_photos_only()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);

        var uploaded = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, uploaded.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(uploaded.Value!.PreviewUrl));
        Assert.Contains(uploaded.Value.Photos, photo => photo.View == "Front" && photo.PreviewUrl.Contains("token=", StringComparison.Ordinal));

        var latest = await service.GetLatestAsync(db.UserId, "token", CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, latest.Outcome);
        Assert.Contains("Front", latest.Value!.UploadedViews);
        Assert.Single(latest.Value.Photos);
        Assert.Equal("Front", latest.Value.Photos[0].View);
        Assert.StartsWith("https://", latest.Value.Photos[0].PreviewUrl, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Remove_photo_deletes_only_that_view_and_clears_preview()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);

        Assert.Equal(
            BodyAssessmentOutcome.Success,
            (await service.UploadPhotoAsync(
                db.UserId, "token", db.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None))
            .Outcome);
        Assert.Equal(
            BodyAssessmentOutcome.Success,
            (await service.UploadPhotoAsync(
                db.UserId, "token", db.AssessmentId, "Side", "image/png", "b.png", Png, CancellationToken.None))
            .Outcome);

        var removed = await service.RemovePhotoAsync(
            db.UserId, "token", db.AssessmentId, "Front", CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, removed.Outcome);
        Assert.False(removed.Value!.StorageCleanupPending);
        Assert.Equal(BodyPhotoCleanupStatuses.Completed, removed.Value.CleanupStatus);
        Assert.DoesNotContain("Front", removed.Value.UploadedViews);
        Assert.Contains("Side", removed.Value.UploadedViews);
        Assert.DoesNotContain(removed.Value.Photos, photo => photo.View == "Front");
        Assert.Contains(removed.Value.Photos, photo => photo.View == "Side");
        Assert.Empty(removed.Value.PendingCleanups);

        var media = await db.ListMediaAsync();
        Assert.Single(media);
        Assert.Equal("Side", media[0].BodyView);
        Assert.Contains(storage.Deleted, path => path.Contains("/front-", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase));
        var cleanup = Assert.Single(await db.ListCleanupsAsync());
        Assert.Equal(BodyPhotoCleanupStatuses.Completed, cleanup.Status);
        Assert.Equal(MediaPathGuard.BucketName, cleanup.Bucket);
    }

    [Fact]
    public async Task Storage_failure_after_db_remove_returns_pending_and_keeps_cleanup_record()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage { FailNextDelete = true };
        var service = CreateService(db, storage);

        Assert.Equal(
            BodyAssessmentOutcome.Success,
            (await service.UploadPhotoAsync(
                db.UserId, "token", db.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None))
            .Outcome);
        Assert.Equal(
            BodyAssessmentOutcome.Success,
            (await service.UploadPhotoAsync(
                db.UserId, "token", db.AssessmentId, "Side", "image/png", "b.png", Png, CancellationToken.None))
            .Outcome);

        var removed = await service.RemovePhotoAsync(
            db.UserId, "token", db.AssessmentId, "Front", CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.StorageCleanupPending, removed.Outcome);
        Assert.True(removed.Value!.StorageCleanupPending);
        Assert.Equal(BodyPhotoCleanupStatuses.Pending, removed.Value.CleanupStatus);
        Assert.NotNull(removed.Value.CleanupId);
        Assert.False(string.IsNullOrWhiteSpace(removed.Value.CleanupFailureCode));
        Assert.DoesNotContain("Front", removed.Value.UploadedViews);
        Assert.Contains("Side", removed.Value.UploadedViews);
        Assert.Contains(removed.Value.PendingCleanups, item => item.View == "Front");

        var cleanup = Assert.Single(await db.ListCleanupsAsync());
        Assert.Equal(BodyPhotoCleanupStatuses.Pending, cleanup.Status);
        Assert.Equal(1, cleanup.AttemptCount);
        Assert.Equal(db.UserId, cleanup.UserID);
        Assert.Equal(db.AssessmentId, cleanup.BodyAssessmentID);
        Assert.Equal(MediaPathGuard.BucketName, cleanup.Bucket);
        Assert.False(string.IsNullOrWhiteSpace(cleanup.StoragePath));
        Assert.NotNull(cleanup.LastAttemptAt);
        Assert.Null(cleanup.CompletedAt);
        Assert.Single(await db.ListMediaAsync());
    }

    [Fact]
    public async Task Pending_cleanup_retry_succeeds_and_repeated_retry_is_idempotent()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage { FailNextDelete = true };
        var service = CreateService(db, storage);

        Assert.Equal(
            BodyAssessmentOutcome.Success,
            (await service.UploadPhotoAsync(
                db.UserId, "token", db.AssessmentId, "Back", "image/webp", "a.webp", Webp, CancellationToken.None))
            .Outcome);

        var pending = await service.RemovePhotoAsync(
            db.UserId, "token", db.AssessmentId, "Back", CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.StorageCleanupPending, pending.Outcome);
        var cleanupId = pending.Value!.CleanupId!.Value;

        storage.FailNextDelete = false;
        var retried = await service.RetryPhotoCleanupAsync(
            db.UserId, "token", db.AssessmentId, cleanupId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, retried.Outcome);
        Assert.False(retried.Value!.StorageCleanupPending);
        Assert.Equal(BodyPhotoCleanupStatuses.Completed, retried.Value.CleanupStatus);
        Assert.Empty(retried.Value.PendingCleanups);

        var again = await service.RetryPhotoCleanupAsync(
            db.UserId, "token", db.AssessmentId, cleanupId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, again.Outcome);
        Assert.Equal(BodyPhotoCleanupStatuses.Completed, again.Value!.CleanupStatus);

        storage.Objects.Clear();
        storage.FailNextDelete = false;
        var alreadyGone = await service.RetryPhotoCleanupAsync(
            db.UserId, "token", db.AssessmentId, cleanupId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, alreadyGone.Outcome);
    }

    [Fact]
    public async Task Cross_user_cleanup_retry_is_rejected()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage { FailNextDelete = true };
        var service = CreateService(db, storage);

        Assert.Equal(
            BodyAssessmentOutcome.Success,
            (await service.UploadPhotoAsync(
                db.UserId, "token", db.AssessmentId, "Front", "image/jpeg", "a.jpg", Jpeg, CancellationToken.None))
            .Outcome);
        var pending = await service.RemovePhotoAsync(
            db.UserId, "token", db.AssessmentId, "Front", CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.StorageCleanupPending, pending.Outcome);

        var stranger = Guid.NewGuid();
        var rejected = await service.RetryPhotoCleanupAsync(
            stranger, "token", db.AssessmentId, pending.Value!.CleanupId!.Value, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, rejected.Outcome);
        Assert.Equal(BodyPhotoCleanupStatuses.Pending, Assert.Single(await db.ListCleanupsAsync()).Status);
    }

    [Fact]
    public async Task Remove_database_failure_preserves_photo_and_skips_storage_delete()
    {
        var db = await FakeUserDatabase.CreateWithUserAsync();
        var storage = new RecordingStorage();
        var service = CreateService(db, storage);

        var uploaded = await service.UploadPhotoAsync(
            db.UserId, "token", db.AssessmentId, "Back", "image/webp", "a.webp", Webp, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, uploaded.Outcome);
        storage.Deleted.Clear();

        db.ThrowOnSave = true;
        var failed = await CreateService(db, storage).RemovePhotoAsync(
            db.UserId, "token", db.AssessmentId, "Back", CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.DatabaseFailed, failed.Outcome);
        Assert.Empty(storage.Deleted);
        Assert.Single(await db.ListMediaAsync());
        Assert.Empty(await db.ListCleanupsAsync());
    }

    [Fact]
    public async Task Signed_url_rejects_non_owned_paths()
    {
        var storage = new SupabaseBodyPhotoStorage(new HttpClientHandler(), new Uri("https://example.test/"));
        var result = await storage.CreateSignedUrlAsync(
            Guid.NewGuid(),
            "token",
            Guid.NewGuid() + "/photo.jpg",
            900,
            CancellationToken.None);
        Assert.Equal(BodyPhotoStorageStatus.Rejected, result.Status);
        Assert.Equal("invalid_storage_path", result.FailureCode);
    }

    [Fact]
    public async Task Signed_url_parses_supabase_signedURL_without_property_collision()
    {
        var userId = Guid.NewGuid();
        var path = MediaPathGuard.BuildOwnedPath(userId, "front-test.png");
        var handler = new ScriptedHandler((request) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Contains($"/storage/v1/object/sign/{MediaPathGuard.BucketName}/{path}", request.RequestUri!.AbsoluteUri, StringComparison.Ordinal);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"signedURL":"/storage/v1/object/sign/nutrition-photos/demo?token=abc"}""",
                    Encoding.UTF8,
                    "application/json")
            };
        });

        var storage = new SupabaseBodyPhotoStorage(handler, new Uri("https://example.test/"));
        var result = await storage.CreateSignedUrlAsync(userId, "token", path, 900, CancellationToken.None);

        Assert.Equal(BodyPhotoStorageStatus.Success, result.Status);
        Assert.Equal(
            "https://example.test/storage/v1/object/sign/nutrition-photos/demo?token=abc",
            result.SignedUrl);
        Assert.NotNull(result.ExpiresAt);
    }

    private static SmartNutrition.Controllers.BodyAssessmentController CreateController(BodyAssessmentService service, Guid userId)
    {
        var identity = new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim("sub", userId.ToString("D"))],
            SmartNutrition.Auth.SupabaseAccessTokenValidator.AuthenticationType);
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = new System.Security.Claims.ClaimsPrincipal(identity) };
        context.Request.Headers.Authorization = "Bearer token";
        return new SmartNutrition.Controllers.BodyAssessmentController(
            service, NullLogger<SmartNutrition.Controllers.BodyAssessmentController>.Instance)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = context }
        };
    }

    private static BodyAssessmentService CreateService(
        FakeUserDatabase database,
        RecordingStorage storage,
        ILogger<BodyAssessmentService>? logger = null) =>
        new(
            database,
            storage,
            new SimulatedBodyAssessmentAiProvider(),
            TimeProvider.System,
            logger ?? NullLogger<BodyAssessmentService>.Instance);

    private sealed class FakeUserDatabase : IUserDatabase
    {
        private readonly string _databaseName = Guid.NewGuid().ToString("N");

        public Guid UserId { get; private set; }
        public Guid AssessmentId { get; private set; }
        public bool ThrowOnSave { get; set; }
        public bool IsConfigured => true;

        public static async Task<FakeUserDatabase> CreateWithUserAsync()
        {
            var database = new FakeUserDatabase
            {
                UserId = Guid.NewGuid(),
                AssessmentId = Guid.NewGuid()
            };
            await using var db = database.CreateContext();
            db.Users.Add(new User
            {
                UserID = database.UserId,
                FullName = "Assessment Tester",
                Email = "assessment@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            db.BodyAssessments.Add(new BodyAssessment
            {
                BodyAssessmentID = database.AssessmentId,
                UserID = database.UserId,
                CreatedAt = DateTime.UtcNow,
                PhotoRetentionChoice = false
            });
            await db.SaveChangesAsync();
            return database;
        }

        // Counts BeginAsync calls; when FailBeginAtCall is set, that call (1-based, counted from the last
        // reset of BeginCalls) throws as the real database does when it cannot be reached.
        public int BeginCalls { get; set; }
        public int? FailBeginAtCall { get; set; }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            BeginCalls += 1;
            if (FailBeginAtCall == BeginCalls)
            {
                throw new UserDatabaseUnavailableException(
                    "Test database unavailable.",
                    new TimeoutException("Timeout during reading attempt"));
            }

            var db = CreateContext();
            return Task.FromResult(UserDatabaseScope.ForTests(db));
        }

        public async Task<List<MediaFile>> ListMediaAsync()
        {
            await using var db = CreateContext();
            return await db.MediaFiles.AsNoTracking().ToListAsync();
        }

        public async Task<List<BodyPhotoStorageCleanup>> ListCleanupsAsync()
        {
            await using var db = CreateContext();
            return await db.BodyPhotoStorageCleanups.AsNoTracking().ToListAsync();
        }

        private TestApplicationDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_databaseName)
                .Options;
            return new TestApplicationDbContext(options) { ThrowOnSave = ThrowOnSave };
        }
    }

    private sealed class TestApplicationDbContext : ApplicationDbContext
    {
        public TestApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public bool ThrowOnSave { get; set; }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (ThrowOnSave)
            {
                throw new InvalidOperationException("simulated database failure");
            }

            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed class RecordingStorage : IBodyPhotoStorage
    {
        public bool FailNextUpload { get; set; }
        public bool FailNextDelete { get; set; }
        public List<string> Objects { get; } = [];
        public List<string> Deleted { get; } = [];
        public List<string> Uploads { get; } = [];

        public Task<BodyPhotoStorageResult> UploadAsync(
            Guid userId,
            string accessToken,
            string safeFileName,
            string contentType,
            Stream content,
            CancellationToken cancellationToken)
        {
            Uploads.Add(safeFileName);
            if (FailNextUpload)
            {
                FailNextUpload = false;
                return Task.FromResult(new BodyPhotoStorageResult(
                    BodyPhotoStorageStatus.Unavailable,
                    FailureCode: "storage_unavailable"));
            }

            var path = MediaPathGuard.BuildOwnedPath(userId, safeFileName);
            Objects.Add(path);
            return Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, path));
        }

        public Task<BodyPhotoStorageResult> DeleteAsync(
            Guid userId,
            string accessToken,
            string storagePath,
            CancellationToken cancellationToken)
        {
            MediaPathGuard.RequireOwnedPath(userId, storagePath);
            if (FailNextDelete)
            {
                FailNextDelete = false;
                return Task.FromResult(new BodyPhotoStorageResult(
                    BodyPhotoStorageStatus.Unavailable,
                    FailureCode: "storage_unavailable"));
            }

            Objects.Remove(storagePath);
            Deleted.Add(storagePath);
            return Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, storagePath));
        }

        public Task<BodyPhotoSignedUrlResult> CreateSignedUrlAsync(
            Guid userId,
            string accessToken,
            string storagePath,
            int expiresInSeconds,
            CancellationToken cancellationToken)
        {
            MediaPathGuard.RequireOwnedPath(userId, storagePath);
            return Task.FromResult(new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Success,
                SignedUrl: "https://example.test/storage/v1/object/sign/" + storagePath + "?token=test",
                ExpiresAt: DateTimeOffset.UtcNow.AddSeconds(expiresInSeconds)));
        }
    }

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public ScriptedHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(_respond(request));
    }

    private sealed class ListLogger : ILogger<BodyAssessmentService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose()
            {
            }
        }
    }
}
