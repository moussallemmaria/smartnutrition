using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SmartNutrition.Assessments;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Progress;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-080 progress photos. In-memory database and a fake private storage; no network.</summary>
public class ProgressPhotoServiceTests
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9];
    private const string Token = "user-jwt";

    [Fact]
    public async Task A_valid_photo_is_stored_privately_under_the_owner_and_saved_as_a_ProgressPhoto()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().UploadAsync(world.UserId, Token, "image/jpeg", "me.jpg", Jpeg, CancellationToken.None);

        Assert.Equal(ProgressPhotoOutcome.Success, result.Outcome);
        Assert.StartsWith("https://signed.example/", result.Value!.Url);
        var stored = Assert.Single(world.Storage.Objects);
        Assert.Matches($"^{world.UserId:D}/progress-[0-9a-f]{{32}}\\.jpg$", stored.Key);
        Assert.Equal("image/jpeg", world.Storage.ContentTypes[stored.Key]);
        Assert.All(world.Storage.Tokens, token => Assert.Equal(Token, token));

        await using var db = world.Context();
        var row = await db.MediaFiles.SingleAsync();
        Assert.Equal(result.Value.PhotoId, row.MediaID);
        Assert.Equal(world.UserId, row.UserID);
        Assert.Equal("ProgressPhoto", row.MediaType);
        Assert.Null(row.BodyAssessmentID);
        Assert.Null(row.BodyView);
        Assert.Equal(stored.Key, row.StoragePath);
        // The response never carries the storage path.
        Assert.DoesNotContain(stored.Key, JsonSerializer.Serialize(result.Value));
    }

    [Theory]
    [InlineData("image/gif", "a.gif", new byte[] { 0x47, 0x49, 0x46, 0x38 }, ProgressPhotoService.Messages.UnsupportedType)]
    [InlineData("image/jpeg", "a.jpg", new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 }, ProgressPhotoService.Messages.ContentMismatch)]
    [InlineData("image/jpeg", "a.jpg", new byte[0], ProgressPhotoService.Messages.Empty)]
    public async Task Unsupported_mismatched_and_empty_files_are_refused_and_nothing_is_stored(string type, string name, byte[] bytes, string message)
    {
        var world = await World.CreateAsync();

        var result = await world.Service().UploadAsync(world.UserId, Token, type, name, bytes, CancellationToken.None);

        Assert.Equal(ProgressPhotoOutcome.InvalidPhoto, result.Outcome);
        Assert.Equal(message, result.Message);
        await world.AssertNothingStoredAsync();
    }

    [Fact]
    public async Task A_photo_over_5_MB_is_refused()
    {
        var world = await World.CreateAsync();
        var big = new byte[(5 * 1024 * 1024) + 1];
        Jpeg.CopyTo(big, 0);

        var result = await world.Service().UploadAsync(world.UserId, Token, "image/jpeg", "big.jpg", big, CancellationToken.None);

        Assert.Equal((ProgressPhotoOutcome.InvalidPhoto, ProgressPhotoService.Messages.TooLarge), (result.Outcome, result.Message));
        await world.AssertNothingStoredAsync();
    }

    [Fact]
    public async Task A_storage_failure_stores_nothing_and_a_failed_row_removes_the_uploaded_object()
    {
        var world = await World.CreateAsync();
        world.Storage.FailUpload = true;
        var failed = await world.Service().UploadAsync(world.UserId, Token, "image/jpeg", "a.jpg", Jpeg, CancellationToken.None);
        Assert.Equal(ProgressPhotoOutcome.StorageUnavailable, failed.Outcome);
        await world.AssertNothingStoredAsync();

        world.Storage.FailUpload = false;
        world.FailSave = true;
        var rowFailed = await world.Service().UploadAsync(world.UserId, Token, "image/jpeg", "a.jpg", Jpeg, CancellationToken.None);
        Assert.Equal(ProgressPhotoOutcome.StorageUnavailable, rowFailed.Outcome);
        Assert.Single(world.Storage.Deleted);
        await world.AssertNothingStoredAsync();
    }

    [Fact]
    public async Task The_list_holds_only_the_users_own_progress_photos_newest_first()
    {
        var world = await World.CreateAsync();
        var older = await world.SeedAsync(world.UserId, "ProgressPhoto", new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc));
        var newer = await world.SeedAsync(world.UserId, "ProgressPhoto", new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc));
        var middle = await world.SeedAsync(world.UserId, "ProgressPhoto", new DateTime(2026, 11, 15, 8, 0, 0, DateTimeKind.Utc));
        await world.SeedAsync(world.UserId, "BodyPhoto", new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc), bodyView: "Front");
        await world.SeedAsync(world.UserId, "FoodPhoto", new DateTime(2026, 12, 3, 8, 0, 0, DateTimeKind.Utc));
        await world.SeedAsync(world.OtherUserId, "ProgressPhoto", new DateTime(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc));

        var list = (await world.Service().ListAsync(world.UserId, Token, CancellationToken.None)).Value!;

        Assert.Equal([newer, middle, older], list.Photos.Select(photo => photo.PhotoId));
        Assert.All(list.Photos, photo => Assert.NotNull(photo.Url));
        Assert.Equal(DateTimeKind.Utc, list.Photos[0].CreatedAt.Kind);
        Assert.Equal(100, list.MaxPhotos);
    }

    [Fact]
    public async Task A_photo_whose_signed_url_fails_is_listed_without_a_url()
    {
        var world = await World.CreateAsync();
        await world.SeedAsync(world.UserId, "ProgressPhoto", DateTime.UtcNow);
        world.Storage.FailSign = true;

        var photo = Assert.Single((await world.Service().ListAsync(world.UserId, Token, CancellationToken.None)).Value!.Photos);

        Assert.Null(photo.Url);
        Assert.Null(photo.UrlExpiresAt);
    }

    [Fact]
    public async Task Delete_removes_the_private_object_and_then_the_row()
    {
        var world = await World.CreateAsync();
        var created = (await world.Service().UploadAsync(world.UserId, Token, "image/png", "a.png", Png, CancellationToken.None)).Value!;
        var path = Assert.Single(world.Storage.Objects).Key;

        var result = await world.Service().DeleteAsync(world.UserId, Token, created.PhotoId, CancellationToken.None);

        Assert.Equal(ProgressPhotoOutcome.Success, result.Outcome);
        Assert.Equal([path], world.Storage.Deleted);
        await world.AssertNothingStoredAsync();
    }

    [Fact]
    public async Task If_storage_cannot_delete_the_row_is_kept_for_a_retry()
    {
        var world = await World.CreateAsync();
        var id = await world.SeedAsync(world.UserId, "ProgressPhoto", DateTime.UtcNow);
        world.Storage.FailDelete = true;

        var result = await world.Service().DeleteAsync(world.UserId, Token, id, CancellationToken.None);

        Assert.Equal((ProgressPhotoOutcome.StorageUnavailable, ProgressPhotoService.Messages.DeleteUnavailable), (result.Outcome, result.Message));
        await using var db = world.Context();
        Assert.Equal(1, await db.MediaFiles.CountAsync());
    }

    [Fact]
    public async Task Another_users_photo_cannot_be_deleted_and_body_or_food_photos_are_not_progress_photos()
    {
        var world = await World.CreateAsync();
        var theirs = await world.SeedAsync(world.OtherUserId, "ProgressPhoto", DateTime.UtcNow);
        var body = await world.SeedAsync(world.UserId, "BodyPhoto", DateTime.UtcNow, bodyView: "Front");
        var food = await world.SeedAsync(world.UserId, "FoodPhoto", DateTime.UtcNow);

        foreach (var id in new[] { theirs, body, food, Guid.NewGuid() })
        {
            var result = await world.Service().DeleteAsync(world.UserId, Token, id, CancellationToken.None);
            Assert.Equal(ProgressPhotoOutcome.NotFound, result.Outcome);
        }

        Assert.Empty(world.Storage.Deleted);
        await using var db = world.Context();
        Assert.Equal(3, await db.MediaFiles.CountAsync());
    }

    [Theory]
    [InlineData("Dietitian")]
    [InlineData("ClinicAdmin")]
    [InlineData("Admin")]
    public async Task Only_regular_users_have_progress_photos(string role)
    {
        var world = await World.CreateAsync();
        var userId = await world.AddUserAsync(role);
        var service = world.Service();

        Assert.Equal(ProgressPhotoOutcome.UnsupportedRole, (await service.ListAsync(userId, Token, CancellationToken.None)).Outcome);
        Assert.Equal(ProgressPhotoOutcome.UnsupportedRole, (await service.UploadAsync(userId, Token, "image/jpeg", "a.jpg", Jpeg, CancellationToken.None)).Outcome);
        Assert.Equal(ProgressPhotoOutcome.UnsupportedRole, (await service.DeleteAsync(userId, Token, Guid.NewGuid(), CancellationToken.None)).Outcome);
        await world.AssertNothingStoredAsync();
    }

    [Fact]
    public async Task The_photo_limit_is_enforced()
    {
        var world = await World.CreateAsync();
        for (var i = 0; i < ProgressPhotoService.MaxPhotos; i++)
        {
            await world.SeedAsync(world.UserId, "ProgressPhoto", DateTime.UtcNow.AddMinutes(-i));
        }

        var result = await world.Service().UploadAsync(world.UserId, Token, "image/jpeg", "a.jpg", Jpeg, CancellationToken.None);

        Assert.Equal(ProgressPhotoOutcome.LimitReached, result.Outcome);
        Assert.Empty(world.Storage.Objects);
    }

    [Fact]
    public void The_controller_takes_the_owner_only_from_the_token()
    {
        Assert.NotNull(typeof(ProgressPhotosController).GetCustomAttribute<AuthorizeAttribute>());
        Assert.Null(typeof(ProgressPhotosController).GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.Equal("api/account/progress-photos", typeof(ProgressPhotosController).GetCustomAttribute<RouteAttribute>()!.Template);
        foreach (var method in typeof(ProgressPhotosController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            Assert.DoesNotContain(method.GetParameters(), parameter =>
                parameter.Name is not null && parameter.Name.Contains("user", StringComparison.OrdinalIgnoreCase));
        }

        Assert.Contains("ProgressPhoto", DomainRules.MediaTypes.All);
    }

    private sealed class FakeStorage : IBodyPhotoStorage
    {
        public Dictionary<string, byte[]> Objects { get; } = [];
        public Dictionary<string, string> ContentTypes { get; } = [];
        public List<string> Deleted { get; } = [];
        public List<string> Tokens { get; } = [];
        public bool FailUpload { get; set; }
        public bool FailDelete { get; set; }
        public bool FailSign { get; set; }

        public async Task<BodyPhotoStorageResult> UploadAsync(Guid userId, string accessToken, string safeFileName, string contentType, Stream content, CancellationToken cancellationToken)
        {
            Tokens.Add(accessToken);
            if (FailUpload)
            {
                return new BodyPhotoStorageResult(BodyPhotoStorageStatus.Unavailable, FailureCode: "down");
            }

            var path = MediaPathGuard.BuildOwnedPath(userId, safeFileName);
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            Objects[path] = buffer.ToArray();
            ContentTypes[path] = contentType;
            return new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, path);
        }

        public Task<BodyPhotoStorageResult> DeleteAsync(Guid userId, string accessToken, string storagePath, CancellationToken cancellationToken)
        {
            Tokens.Add(accessToken);
            if (FailDelete)
            {
                return Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Unavailable, FailureCode: "down"));
            }

            MediaPathGuard.RequireOwnedPath(userId, storagePath);
            Deleted.Add(storagePath);
            Objects.Remove(storagePath);
            return Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, storagePath));
        }

        public Task<BodyPhotoSignedUrlResult> CreateSignedUrlAsync(Guid userId, string accessToken, string storagePath, int expiresInSeconds, CancellationToken cancellationToken)
        {
            Tokens.Add(accessToken);
            if (FailSign)
            {
                return Task.FromResult(new BodyPhotoSignedUrlResult(BodyPhotoStorageStatus.Unavailable, FailureCode: "down"));
            }

            MediaPathGuard.RequireOwnedPath(userId, storagePath);
            return Task.FromResult(new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Success,
                $"https://signed.example/{Guid.NewGuid():N}?token=t",
                DateTimeOffset.UtcNow.AddSeconds(expiresInSeconds)));
        }
    }

    private sealed class FailingSave(World world) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (world.FailSave && eventData.Context!.ChangeTracker.Entries<MediaFile>().Any(entry => entry.State == EntityState.Added))
            {
                throw new DbUpdateException("refused");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class World : IUserDatabase
    {
        private readonly string _name = "fr080-" + Guid.NewGuid().ToString("N");
        public Guid UserId { get; } = Guid.NewGuid();
        public Guid OtherUserId { get; private set; }
        public FakeStorage Storage { get; } = new();
        public bool FailSave { get; set; }
        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync("User", world.UserId);
            world.OtherUserId = await world.AddUserAsync("User");
            return world;
        }

        public ProgressPhotoService Service() => new(this, Storage, TimeProvider.System);

        public async Task<Guid> AddUserAsync(string role, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = userId, FullName = role, Email = $"{userId:N}@example.test", Role = role, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            return userId;
        }

        public async Task<Guid> SeedAsync(Guid owner, string type, DateTime createdAt, string? bodyView = null)
        {
            var id = Guid.NewGuid();
            await using var db = Context();
            db.MediaFiles.Add(new MediaFile
            {
                MediaID = id,
                UserID = owner,
                MediaType = type,
                BodyView = bodyView,
                BodyAssessmentID = bodyView is null ? null : Guid.NewGuid(),
                StoragePath = $"{owner:D}/seed-{id:N}.jpg",
                CreatedAt = createdAt,
            });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task AssertNothingStoredAsync()
        {
            Assert.Empty(Storage.Objects);
            await using var db = Context();
            Assert.Equal(0, await db.MediaFiles.CountAsync());
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context()));

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).AddInterceptors(new FailingSave(this)).Options);
    }
}
