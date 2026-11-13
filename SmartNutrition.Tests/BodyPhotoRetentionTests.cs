using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Assessments;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

public class BodyPhotoRetentionTests
{
    private static readonly byte[] Jpeg =
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];

    [Fact]
    public void Retention_status_resolution_matches_fr007_states()
    {
        Assert.Equal(
            BodyPhotoRetentionStatuses.NotApplicable,
            BodyPhotoRetentionStatuses.Resolve(
                new BodyAssessment { EstimateSummary = null, PhotoRetentionChoice = false, PhotoRetentionDecidedAt = null },
                mediaCount: 1,
                pendingCleanupCount: 0));

        Assert.Equal(
            BodyPhotoRetentionStatuses.DecisionRequired,
            BodyPhotoRetentionStatuses.Resolve(
                new BodyAssessment { EstimateSummary = "SIMULATED", PhotoRetentionChoice = false, PhotoRetentionDecidedAt = null },
                mediaCount: 1,
                pendingCleanupCount: 0));

        Assert.Equal(
            BodyPhotoRetentionStatuses.Retained,
            BodyPhotoRetentionStatuses.Resolve(
                new BodyAssessment { EstimateSummary = "SIMULATED", PhotoRetentionChoice = true, PhotoRetentionDecidedAt = DateTime.UtcNow },
                mediaCount: 1,
                pendingCleanupCount: 0));

        Assert.Equal(
            BodyPhotoRetentionStatuses.DeletionPending,
            BodyPhotoRetentionStatuses.Resolve(
                new BodyAssessment { EstimateSummary = "SIMULATED", PhotoRetentionChoice = false, PhotoRetentionDecidedAt = DateTime.UtcNow },
                mediaCount: 0,
                pendingCleanupCount: 1));

        Assert.Equal(
            BodyPhotoRetentionStatuses.Deleted,
            BodyPhotoRetentionStatuses.Resolve(
                new BodyAssessment { EstimateSummary = "SIMULATED", PhotoRetentionChoice = false, PhotoRetentionDecidedAt = DateTime.UtcNow },
                mediaCount: 0,
                pendingCleanupCount: 0));
    }

    [Fact]
    public async Task Save_decision_records_retained_without_deleting_photos()
    {
        var database = await FakeRetentionDatabase.CreateWithAnalyzedAssessmentAsync();
        var storage = new RecordingStorage();
        var service = CreateService(database, storage);

        var result = await service.SetPhotoRetentionAsync(
            database.UserId,
            "token",
            database.AssessmentId,
            retainPhotos: true,
            CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.Success, result.Outcome);
        Assert.Equal(BodyPhotoRetentionStatuses.Retained, result.Value!.PhotoRetentionStatus);
        Assert.True(result.Value.PhotoRetentionChoice);
        Assert.NotNull(result.Value.PhotoRetentionDecidedAt);
        Assert.False(result.Value.PhotoRetentionDecisionRequired);
        Assert.Equal(3, (await database.ListMediaAsync(database.AssessmentId)).Count);
        Assert.Empty(storage.Deleted);
    }

    [Fact]
    public async Task Delete_decision_queues_cleanup_and_keeps_assessment_summary()
    {
        var database = await FakeRetentionDatabase.CreateWithAnalyzedAssessmentAsync();
        var storage = new RecordingStorage();
        var service = CreateService(database, storage);

        var result = await service.SetPhotoRetentionAsync(
            database.UserId,
            "token",
            database.AssessmentId,
            retainPhotos: false,
            CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.Success, result.Outcome);
        Assert.Equal(BodyPhotoRetentionStatuses.Deleted, result.Value!.PhotoRetentionStatus);
        Assert.False(result.Value.PhotoRetentionChoice);
        Assert.NotNull(result.Value.PhotoRetentionDecidedAt);
        Assert.Contains("SIMULATED", result.Value.EstimateSummary, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await database.ListMediaAsync(database.AssessmentId));
        Assert.Equal(3, storage.Deleted.Count);
        Assert.Empty(await database.ListPendingCleanupsAsync(database.AssessmentId));
    }

    [Fact]
    public async Task Delete_with_storage_failure_returns_pending_cleanup()
    {
        var database = await FakeRetentionDatabase.CreateWithAnalyzedAssessmentAsync();
        var storage = new RecordingStorage { FailNextDeletes = 2 };
        var service = CreateService(database, storage);

        var result = await service.SetPhotoRetentionAsync(
            database.UserId,
            "token",
            database.AssessmentId,
            retainPhotos: false,
            CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.StorageCleanupPending, result.Outcome);
        Assert.Equal(BodyPhotoRetentionStatuses.DeletionPending, result.Value!.PhotoRetentionStatus);
        Assert.True(result.Value.PendingCleanups.Count >= 1);
        Assert.Empty(await database.ListMediaAsync(database.AssessmentId));
    }

    [Fact]
    public async Task Retry_after_pending_delete_completes_idempotently()
    {
        var database = await FakeRetentionDatabase.CreateWithAnalyzedAssessmentAsync();
        var storage = new RecordingStorage { FailNextDeletes = 3 };
        var service = CreateService(database, storage);

        var pending = await service.SetPhotoRetentionAsync(
            database.UserId,
            "token",
            database.AssessmentId,
            retainPhotos: false,
            CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.StorageCleanupPending, pending.Outcome);
        var cleanupId = pending.Value!.PendingCleanups[0].CleanupId;

        storage.FailNextDeletes = 0;
        var retry = await service.RetryPhotoCleanupAsync(
            database.UserId,
            "token",
            database.AssessmentId,
            cleanupId,
            CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, retry.Outcome);

        var again = await service.RetryPhotoCleanupAsync(
            database.UserId,
            "token",
            database.AssessmentId,
            cleanupId,
            CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, again.Outcome);
    }

    [Fact]
    public async Task Decisions_are_scoped_per_assessment_and_cross_user_denied()
    {
        var owner = await FakeRetentionDatabase.CreateWithAnalyzedAssessmentAsync();
        var other = await FakeRetentionDatabase.CreateWithAnalyzedAssessmentAsync(
            sharedName: owner.DatabaseName,
            userId: Guid.NewGuid());
        var service = CreateService(owner, new RecordingStorage());

        var saved = await service.SetPhotoRetentionAsync(
            owner.UserId, "token", owner.AssessmentId, true, CancellationToken.None);
        Assert.Equal(BodyPhotoRetentionStatuses.Retained, saved.Value!.PhotoRetentionStatus);

        var otherLatest = await service.GetAsync(
            other.UserId, "token", other.AssessmentId, CancellationToken.None);
        Assert.Equal(BodyPhotoRetentionStatuses.DecisionRequired, otherLatest.Value!.PhotoRetentionStatus);

        var cross = await service.SetPhotoRetentionAsync(
            other.UserId, "token", owner.AssessmentId, false, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, cross.Outcome);
        Assert.Equal(3, (await owner.ListMediaAsync(owner.AssessmentId)).Count);
    }

    [Fact]
    public async Task Retention_before_analyze_is_rejected_and_unanswered_stays_required()
    {
        var database = await FakeRetentionDatabase.CreateWithPhotosOnlyAsync();
        var service = CreateService(database, new RecordingStorage());

        var tooEarly = await service.SetPhotoRetentionAsync(
            database.UserId, "token", database.AssessmentId, true, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.RetentionDecisionNotReady, tooEarly.Outcome);

        await service.AnalyzeAsync(database.UserId, database.AssessmentId, CancellationToken.None);
        var ready = await service.GetAsync(
            database.UserId, "token", database.AssessmentId, CancellationToken.None);
        Assert.True(ready.Value!.PhotoRetentionDecisionRequired);
        Assert.Equal(BodyPhotoRetentionStatuses.DecisionRequired, ready.Value.PhotoRetentionStatus);
    }

    [Fact]
    public async Task Repeated_save_is_safe_and_save_after_delete_does_not_revive_photos()
    {
        var database = await FakeRetentionDatabase.CreateWithAnalyzedAssessmentAsync();
        var service = CreateService(database, new RecordingStorage());

        var first = await service.SetPhotoRetentionAsync(
            database.UserId, "token", database.AssessmentId, true, CancellationToken.None);
        var second = await service.SetPhotoRetentionAsync(
            database.UserId, "token", database.AssessmentId, true, CancellationToken.None);
        Assert.Equal(BodyPhotoRetentionStatuses.Retained, second.Value!.PhotoRetentionStatus);

        await service.SetPhotoRetentionAsync(
            database.UserId, "token", database.AssessmentId, false, CancellationToken.None);
        var revive = await service.SetPhotoRetentionAsync(
            database.UserId, "token", database.AssessmentId, true, CancellationToken.None);
        Assert.Equal(BodyPhotoRetentionStatuses.Deleted, revive.Value!.PhotoRetentionStatus);
        Assert.Empty(await database.ListMediaAsync(database.AssessmentId));
    }

    private static BodyAssessmentService CreateService(FakeRetentionDatabase database, RecordingStorage storage) =>
        new(
            database,
            storage,
            new SimulatedBodyAssessmentAiProvider(),
            TimeProvider.System,
            NullLogger<BodyAssessmentService>.Instance);

    private sealed class FakeRetentionDatabase : IUserDatabase
    {
        private readonly string _databaseName;

        private FakeRetentionDatabase(string databaseName) => _databaseName = databaseName;

        public string DatabaseName => _databaseName;
        public Guid UserId { get; private set; }
        public Guid AssessmentId { get; private set; }
        public bool IsConfigured => true;

        public static Task<FakeRetentionDatabase> CreateWithAnalyzedAssessmentAsync(
            string? sharedName = null,
            Guid? userId = null) =>
            CreateAsync(includePhotos: true, analyzed: true, sharedName, userId);

        public static Task<FakeRetentionDatabase> CreateWithPhotosOnlyAsync() =>
            CreateAsync(includePhotos: true, analyzed: false);

        private static async Task<FakeRetentionDatabase> CreateAsync(
            bool includePhotos,
            bool analyzed,
            string? sharedName = null,
            Guid? userId = null)
        {
            var database = new FakeRetentionDatabase(sharedName ?? Guid.NewGuid().ToString("N"))
            {
                UserId = userId ?? Guid.NewGuid(),
                AssessmentId = Guid.NewGuid()
            };

            await using var db = database.CreateContext();
            db.Users.Add(new User
            {
                UserID = database.UserId,
                FullName = "Retention Tester",
                Email = $"{database.UserId:N}@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            db.BodyAssessments.Add(new BodyAssessment
            {
                BodyAssessmentID = database.AssessmentId,
                UserID = database.UserId,
                CreatedAt = DateTime.UtcNow,
                PhotoRetentionChoice = false,
                PhotoRetentionDecidedAt = null,
                EstimateSummary = analyzed ? "SIMULATED demonstration for Front, Side, Back. Not a genuine AI body assessment." : null
            });

            if (includePhotos)
            {
                foreach (var view in new[] { "Front", "Side", "Back" })
                {
                    db.MediaFiles.Add(new MediaFile
                    {
                        MediaID = Guid.NewGuid(),
                        UserID = database.UserId,
                        BodyAssessmentID = database.AssessmentId,
                        StoragePath = MediaPathGuard.BuildOwnedPath(
                            database.UserId,
                            $"{view.ToLowerInvariant()}.jpg"),
                        MediaType = "BodyPhoto",
                        BodyView = view,
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }

            await db.SaveChangesAsync();
            return database;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public async Task<List<MediaFile>> ListMediaAsync(Guid assessmentId)
        {
            await using var db = CreateContext();
            return await db.MediaFiles.AsNoTracking()
                .Where(item => item.BodyAssessmentID == assessmentId)
                .ToListAsync();
        }

        public async Task<List<BodyPhotoStorageCleanup>> ListPendingCleanupsAsync(Guid assessmentId)
        {
            await using var db = CreateContext();
            return await db.BodyPhotoStorageCleanups.AsNoTracking()
                .Where(item => item.BodyAssessmentID == assessmentId
                    && item.Status == BodyPhotoCleanupStatuses.Pending)
                .ToListAsync();
        }

        private ApplicationDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_databaseName)
                .Options;
            return new ApplicationDbContext(options);
        }
    }

    private sealed class RecordingStorage : IBodyPhotoStorage
    {
        public int FailNextDeletes { get; set; }
        public List<string> Deleted { get; } = [];

        public Task<BodyPhotoStorageResult> UploadAsync(
            Guid userId,
            string accessToken,
            string safeFileName,
            string contentType,
            Stream content,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoStorageResult(
                BodyPhotoStorageStatus.Success,
                MediaPathGuard.BuildOwnedPath(userId, safeFileName)));

        public Task<BodyPhotoStorageResult> DeleteAsync(
            Guid userId,
            string accessToken,
            string storagePath,
            CancellationToken cancellationToken)
        {
            MediaPathGuard.RequireOwnedPath(userId, storagePath);
            if (FailNextDeletes > 0)
            {
                FailNextDeletes--;
                return Task.FromResult(new BodyPhotoStorageResult(
                    BodyPhotoStorageStatus.Unavailable,
                    FailureCode: "storage_unavailable"));
            }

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
                SignedUrl: "https://example.test/sign/" + storagePath + "?token=test",
                ExpiresAt: DateTimeOffset.UtcNow.AddSeconds(expiresInSeconds)));
        }
    }
}
