using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Assessments;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

public class BodyAssessmentComparisonTests
{
    [Fact]
    public async Task List_returns_only_completed_summaries_without_photos()
    {
        var database = await FakeComparisonDatabase.CreateAsync();
        await database.SeedAssessmentAsync(analyzed: true, summary: "SIMULATED earlier");
        await database.SeedAssessmentAsync(analyzed: false, summary: null);
        await database.SeedAssessmentAsync(analyzed: true, summary: "SIMULATED later");
        var service = CreateService(database);

        var result = await service.ListComparableAsync(database.UserId, CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.Success, result.Outcome);
        Assert.Equal(3, result.Value!.TotalAssessmentCount);
        Assert.Equal(2, result.Value.ComparableCount);
        Assert.Equal(2, result.Value.Items.Count);
        Assert.All(result.Value.Items, item =>
        {
            Assert.False(string.IsNullOrWhiteSpace(item.EstimateSummary));
            Assert.DoesNotContain("http", item.EstimateSummary, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task Compare_returns_side_by_side_summaries_and_orders_chronologically()
    {
        var database = await FakeComparisonDatabase.CreateAsync();
        var newerId = await database.SeedAssessmentAsync(
            analyzed: true,
            summary: "SIMULATED newer",
            createdAt: DateTime.UtcNow);
        var earlierId = await database.SeedAssessmentAsync(
            analyzed: true,
            summary: "SIMULATED earlier",
            createdAt: DateTime.UtcNow.AddDays(-10));
        var service = CreateService(database);

        // Pass ids in reverse chronological order; service should normalize.
        var result = await service.CompareAsync(
            database.UserId,
            earlierId: newerId,
            newerId: earlierId,
            CancellationToken.None);

        Assert.Equal(BodyAssessmentOutcome.Success, result.Outcome);
        Assert.Equal(earlierId, result.Value!.Earlier.BodyAssessmentId);
        Assert.Equal(newerId, result.Value.Newer.BodyAssessmentId);
        Assert.Single(result.Value.Rows);
        Assert.Equal("SIMULATED earlier", result.Value.Rows[0].Earlier);
        Assert.Equal("SIMULATED newer", result.Value.Rows[0].Newer);
        Assert.Contains("No numerical measurements", result.Value.Rows[0].Change, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Photographs are never included", result.Value.LimitationNotice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Compare_allows_assessments_after_photo_deletion()
    {
        var database = await FakeComparisonDatabase.CreateAsync();
        var first = await database.SeedAssessmentAsync(
            analyzed: true,
            summary: "SIMULATED first",
            createdAt: DateTime.UtcNow.AddDays(-5),
            withPhotos: false);
        var second = await database.SeedAssessmentAsync(
            analyzed: true,
            summary: "SIMULATED second",
            createdAt: DateTime.UtcNow,
            withPhotos: false);
        // Mark photo retention as deleted decision without media rows.
        await database.MarkDeletedPhotosAsync(first);
        await database.MarkDeletedPhotosAsync(second);
        var service = CreateService(database);

        var list = await service.ListComparableAsync(database.UserId, CancellationToken.None);
        Assert.Equal(2, list.Value!.ComparableCount);
        Assert.All(list.Value.Items, item => Assert.False(item.HasBodyPhotos));

        var compare = await service.CompareAsync(database.UserId, first, second, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, compare.Outcome);
    }

    [Fact]
    public async Task Cross_user_compare_is_denied()
    {
        var owner = await FakeComparisonDatabase.CreateAsync();
        var other = await FakeComparisonDatabase.CreateAsync(sharedName: owner.DatabaseName);
        var a = await owner.SeedAssessmentAsync(true, "owner A", DateTime.UtcNow.AddDays(-2));
        var b = await owner.SeedAssessmentAsync(true, "owner B", DateTime.UtcNow);
        var service = CreateService(owner);

        var cross = await service.CompareAsync(other.UserId, a, b, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, cross.Outcome);

        var otherList = await service.ListComparableAsync(other.UserId, CancellationToken.None);
        Assert.Equal(0, otherList.Value!.ComparableCount);
    }

    [Fact]
    public async Task Same_id_and_incomplete_assessments_are_rejected()
    {
        var database = await FakeComparisonDatabase.CreateAsync();
        var incomplete = await database.SeedAssessmentAsync(false, null);
        var complete = await database.SeedAssessmentAsync(true, "SIMULATED");
        var service = CreateService(database);

        var same = await service.CompareAsync(database.UserId, complete, complete, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.ComparisonInvalidPair, same.Outcome);

        var notReady = await service.CompareAsync(database.UserId, incomplete, complete, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.ComparisonNotReady, notReady.Outcome);
    }

    private static BodyAssessmentService CreateService(FakeComparisonDatabase database) =>
        new(
            database,
            new NoopStorage(),
            new SimulatedBodyAssessmentAiProvider(),
            TimeProvider.System,
            NullLogger<BodyAssessmentService>.Instance);

    private sealed class FakeComparisonDatabase : IUserDatabase
    {
        private readonly string _databaseName;

        private FakeComparisonDatabase(string databaseName) => _databaseName = databaseName;

        public string DatabaseName => _databaseName;
        public Guid UserId { get; private set; }
        public bool IsConfigured => true;

        public static async Task<FakeComparisonDatabase> CreateAsync(
            string? sharedName = null,
            Guid? userId = null)
        {
            var database = new FakeComparisonDatabase(sharedName ?? Guid.NewGuid().ToString("N"))
            {
                UserId = userId ?? Guid.NewGuid()
            };
            await using var db = database.CreateContext();
            if (!await db.Users.AnyAsync(item => item.UserID == database.UserId))
            {
                db.Users.Add(new User
                {
                    UserID = database.UserId,
                    FullName = "Comparison Tester",
                    Email = $"{database.UserId:N}@example.test",
                    Role = "User",
                    CreatedAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }

            return database;
        }

        public async Task<Guid> SeedAssessmentAsync(
            bool analyzed,
            string? summary,
            DateTime? createdAt = null,
            bool withPhotos = true)
        {
            var id = Guid.NewGuid();
            await using var db = CreateContext();
            db.BodyAssessments.Add(new BodyAssessment
            {
                BodyAssessmentID = id,
                UserID = UserId,
                CreatedAt = createdAt ?? DateTime.UtcNow,
                EstimateSummary = analyzed ? summary : null,
                PhotoRetentionChoice = false,
                PhotoRetentionDecidedAt = null
            });
            if (withPhotos)
            {
                db.MediaFiles.Add(new MediaFile
                {
                    MediaID = Guid.NewGuid(),
                    UserID = UserId,
                    BodyAssessmentID = id,
                    StoragePath = MediaPathGuard.BuildOwnedPath(UserId, $"{id:N}.jpg"),
                    MediaType = "BodyPhoto",
                    BodyView = "Front",
                    CreatedAt = DateTime.UtcNow
                });
            }

            await db.SaveChangesAsync();
            return id;
        }

        public async Task MarkDeletedPhotosAsync(Guid assessmentId)
        {
            await using var db = CreateContext();
            var row = await db.BodyAssessments.SingleAsync(item => item.BodyAssessmentID == assessmentId);
            row.PhotoRetentionChoice = false;
            row.PhotoRetentionDecidedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        private ApplicationDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_databaseName)
                .Options;
            return new ApplicationDbContext(options);
        }
    }

    private sealed class NoopStorage : IBodyPhotoStorage
    {
        public Task<BodyPhotoStorageResult> UploadAsync(
            Guid userId, string accessToken, string safeFileName, string contentType, Stream content, CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, MediaPathGuard.BuildOwnedPath(userId, safeFileName)));

        public Task<BodyPhotoStorageResult> DeleteAsync(
            Guid userId, string accessToken, string storagePath, CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, storagePath));

        public Task<BodyPhotoSignedUrlResult> CreateSignedUrlAsync(
            Guid userId, string accessToken, string storagePath, int expiresInSeconds, CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoSignedUrlResult(BodyPhotoStorageStatus.Success, SignedUrl: null));
    }
}
