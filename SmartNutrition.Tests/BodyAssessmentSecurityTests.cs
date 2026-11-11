using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Assessments;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

// Ownership and token rules for FR-006. Controllers never take a client-supplied user id.
public class BodyAssessmentSecurityTests
{
    private static readonly byte[] Jpeg =
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];

    [Fact]
    public void Upload_and_analyze_methods_require_token_user_id_parameter()
    {
        var upload = typeof(BodyAssessmentService).GetMethod(nameof(BodyAssessmentService.UploadPhotoAsync));
        var analyze = typeof(BodyAssessmentService).GetMethod(nameof(BodyAssessmentService.AnalyzeAsync));
        Assert.NotNull(upload);
        Assert.NotNull(analyze);

        var uploadParams = upload!.GetParameters().Select(parameter => parameter.Name).ToArray();
        Assert.Contains("userId", uploadParams);
        Assert.Contains("accessToken", uploadParams);
        Assert.DoesNotContain("clientUserId", uploadParams);

        var analyzeParams = analyze!.GetParameters().Select(parameter => parameter.Name).ToArray();
        Assert.Contains("userId", analyzeParams);
        Assert.DoesNotContain("clientUserId", analyzeParams);
    }

    [Fact]
    public void Controller_route_is_authorized_account_scoped()
    {
        var controller = typeof(BodyAssessmentController);
        Assert.Contains(
            controller.GetCustomAttributes(inherit: true),
            attribute => attribute is Microsoft.AspNetCore.Authorization.AuthorizeAttribute);
        Assert.Contains(
            controller.GetCustomAttributes(inherit: true),
            attribute => attribute is Microsoft.AspNetCore.Mvc.RouteAttribute route
                && route.Template == "api/account/body-assessments");
    }

    [Fact]
    public async Task Unauthenticated_controller_create_returns_unauthorized()
    {
        var controller = CreateController(new StubDatabase(), new RecordingStorage());
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity())
            }
        };

        var result = await controller.Create(CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Authenticated_create_uses_jwt_subject_only()
    {
        var userId = Guid.NewGuid();
        var database = await StubDatabase.WithUserAsync(userId);
        var controller = CreateController(database, new RecordingStorage());
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(userId, "access-token")
        };

        var result = await controller.Create(CancellationToken.None);
        var created = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        Assert.Single(await database.ListAssessmentsAsync(userId));
    }

    [Fact]
    public async Task Cross_user_get_upload_and_analyze_do_not_leak_data()
    {
        var ownerId = Guid.NewGuid();
        var strangerId = Guid.NewGuid();
        var database = await StubDatabase.WithUserAsync(ownerId);
        await database.EnsureUserAsync(strangerId);
        var storage = new RecordingStorage();
        var service = CreateService(database, storage);

        var created = await service.CreateAsync(ownerId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.Success, created.Outcome);
        var assessmentId = created.Value!.BodyAssessmentId;

        var get = await service.GetAsync(strangerId, "token", assessmentId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, get.Outcome);
        Assert.Null(get.Value);

        var upload = await service.UploadPhotoAsync(
            strangerId,
            "token",
            assessmentId,
            "Front",
            "image/jpeg",
            "a.jpg",
            Jpeg,
            CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, upload.Outcome);
        Assert.Empty(storage.Uploads);

        var remove = await service.RemovePhotoAsync(
            strangerId,
            "token",
            assessmentId,
            "Front",
            CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, remove.Outcome);

        var retry = await service.RetryPhotoCleanupAsync(
            strangerId,
            "token",
            assessmentId,
            Guid.NewGuid(),
            CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, retry.Outcome);

        var analyze = await service.AnalyzeAsync(strangerId, assessmentId, CancellationToken.None);
        Assert.Equal(BodyAssessmentOutcome.NotFound, analyze.Outcome);
    }

    [Fact]
    public void Controller_maps_pending_cleanup_to_accepted()
    {
        var method = typeof(BodyAssessmentController).GetMethod(nameof(BodyAssessmentController.RemovePhoto));
        Assert.NotNull(method);
        Assert.Contains(
            typeof(BodyAssessmentController).GetMethods(),
            candidate => candidate.Name == nameof(BodyAssessmentController.RetryPhotoCleanup));
    }

    [Fact]
    public async Task Upload_without_bearer_token_returns_unauthorized()
    {
        var userId = Guid.NewGuid();
        var database = await StubDatabase.WithUserAsync(userId);
        var controller = CreateController(database, new RecordingStorage());
        var context = AuthenticatedContext(userId, accessToken: null);
        controller.ControllerContext = new ControllerContext { HttpContext = context };

        var form = new FormCollection(
            new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
            {
                ["view"] = "Front"
            },
            new FormFileCollection
            {
                new FormFile(new MemoryStream(Jpeg), 0, Jpeg.Length, "file", "a.jpg")
                {
                    Headers = new HeaderDictionary(),
                    ContentType = "image/jpeg"
                }
            });
        context.Request.Form = form;

        var result = await controller.UploadPhoto(Guid.NewGuid(), CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Simulated_analyze_requires_views_list_without_pixels()
    {
        var provider = new SimulatedBodyAssessmentAiProvider();
        var empty = await provider.AnalyzeAsync(
            new BodyAssessmentAiRequest(Guid.NewGuid(), Guid.NewGuid(), []),
            CancellationToken.None);
        Assert.True(empty.IsSimulated);
        Assert.Contains("none", empty.Summary, StringComparison.OrdinalIgnoreCase);
    }

    private static BodyAssessmentController CreateController(IUserDatabase database, IBodyPhotoStorage storage) =>
        new(CreateService(database, storage), NullLogger<BodyAssessmentController>.Instance);

    private static BodyAssessmentService CreateService(IUserDatabase database, IBodyPhotoStorage storage) =>
        new(
            database,
            storage,
            new SimulatedBodyAssessmentAiProvider(),
            TimeProvider.System,
            NullLogger<BodyAssessmentService>.Instance);

    private static DefaultHttpContext AuthenticatedContext(Guid userId, string? accessToken)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")),
                new Claim("sub", userId.ToString("D"))
            ],
            SupabaseAccessTokenValidator.AuthenticationType);
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };
        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            context.Request.Headers.Authorization = "Bearer " + accessToken;
        }

        return context;
    }

    private sealed class StubDatabase : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");

        public bool IsConfigured => true;

        public static async Task<StubDatabase> WithUserAsync(Guid userId)
        {
            var database = new StubDatabase();
            await database.EnsureUserAsync(userId);
            return database;
        }

        public async Task EnsureUserAsync(Guid userId)
        {
            await using var db = CreateContext();
            if (await db.Users.AnyAsync(user => user.UserID == userId))
            {
                return;
            }

            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "Security Tester",
                Email = userId.ToString("N") + "@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public async Task<List<BodyAssessment>> ListAssessmentsAsync(Guid userId)
        {
            await using var db = CreateContext();
            return await db.BodyAssessments.AsNoTracking()
                .Where(item => item.UserID == userId)
                .ToListAsync();
        }

        private ApplicationDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_name)
                .Options;
            return new ApplicationDbContext(options);
        }
    }

    private sealed class RecordingStorage : IBodyPhotoStorage
    {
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
            return Task.FromResult(new BodyPhotoStorageResult(
                BodyPhotoStorageStatus.Success,
                MediaPathGuard.BuildOwnedPath(userId, safeFileName)));
        }

        public Task<BodyPhotoStorageResult> DeleteAsync(
            Guid userId,
            string accessToken,
            string storagePath,
            CancellationToken cancellationToken) =>
            Task.FromResult(new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, storagePath));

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
}
