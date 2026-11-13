using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using SmartNutrition.Models.Account;
using Xunit;

namespace SmartNutrition.Tests;

// FR-004 HTTP mapping for AccountDeletionController. Isolated InMemory fixtures only.
public class AccountDeletionControllerTests
{
    private static readonly DateTimeOffset ClockNow = DateTimeOffset.Parse("2026-11-13T16:00:00Z");

    [Fact]
    public void Controller_is_authorized_and_account_scoped()
    {
        var controller = typeof(AccountDeletionController);
        Assert.Contains(
            controller.GetCustomAttributes(inherit: true),
            attribute => attribute is Microsoft.AspNetCore.Authorization.AuthorizeAttribute);
        Assert.Contains(
            controller.GetCustomAttributes(inherit: true),
            attribute => attribute is RouteAttribute route && route.Template == "api/account/deletion");
    }

    [Fact]
    public async Task Unauthenticated_get_request_and_cancel_return_401()
    {
        var database = await FakeDeletionDatabase.CreateWithUserAsync();
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity())
            }
        };

        Assert.IsType<UnauthorizedResult>(await controller.Get(CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await controller.RequestDeletion(CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await controller.Cancel(CancellationToken.None));
        Assert.Empty(await database.ListRequestsAsync(database.UserId));
    }

    [Fact]
    public async Task Request_without_recent_sign_in_returns_401_problem()
    {
        var database = await FakeDeletionDatabase.CreateWithUserAsync();
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(
                database.UserId,
                BearerToken(ClockNow.AddMinutes(-6)))
        };

        var result = await controller.RequestDeletion(CancellationToken.None);
        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status401Unauthorized, problem.StatusCode);
        var details = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.Equal("Sign in again to confirm account deletion.", details.Title);
        Assert.Empty(await database.ListRequestsAsync(database.UserId));
    }

    [Fact]
    public async Task Valid_request_returns_201_for_authenticated_subject()
    {
        var database = await FakeDeletionDatabase.CreateWithUserAsync();
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(
                database.UserId,
                BearerToken(ClockNow.AddMinutes(-1)))
        };

        var result = await controller.RequestDeletion(CancellationToken.None);
        var created = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var body = Assert.IsType<DeletionResponse>(created.Value);
        Assert.Equal(DeletionRequestStatuses.Pending, body.Status);
        Assert.False(body.AlreadyRequested);
        Assert.Equal(ClockNow.UtcDateTime.AddDays(30), body.ScheduledDeletionAt);

        var rows = await database.ListRequestsAsync(database.UserId);
        Assert.Single(rows);
        Assert.Equal(database.UserId, rows[0].UserID);
        Assert.Equal(body.DeletionRequestId, rows[0].DeletionRequestID);
    }

    [Fact]
    public async Task Get_returns_200_with_active_request_for_authenticated_subject()
    {
        var database = await FakeDeletionDatabase.CreateWithUserAsync();
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(
                database.UserId,
                BearerToken(ClockNow.AddMinutes(-1)))
        };

        var created = Assert.IsType<ObjectResult>(await controller.RequestDeletion(CancellationToken.None));
        var createdBody = Assert.IsType<DeletionResponse>(created.Value);

        var get = await controller.Get(CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(get);
        Assert.Equal(StatusCodes.Status200OK, ok.StatusCode);
        var status = Assert.IsType<DeletionStatusResponse>(ok.Value);
        Assert.NotNull(status.Active);
        Assert.Equal(createdBody.DeletionRequestId, status.Active.DeletionRequestId);
        Assert.Equal(DeletionRequestStatuses.Pending, status.Active.Status);
    }

    [Fact]
    public async Task Cancel_pending_request_returns_200()
    {
        var database = await FakeDeletionDatabase.CreateWithUserAsync();
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(
                database.UserId,
                BearerToken(ClockNow.AddMinutes(-1)))
        };

        var created = Assert.IsType<DeletionResponse>(
            Assert.IsType<ObjectResult>(await controller.RequestDeletion(CancellationToken.None)).Value);

        var cancel = await controller.Cancel(CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(cancel);
        Assert.Equal(StatusCodes.Status200OK, ok.StatusCode);
        var body = Assert.IsType<DeletionResponse>(ok.Value);
        Assert.Equal(created.DeletionRequestId, body.DeletionRequestId);
        Assert.Equal(DeletionRequestStatuses.Cancelled, body.Status);

        var get = Assert.IsType<OkObjectResult>(await controller.Get(CancellationToken.None));
        var status = Assert.IsType<DeletionStatusResponse>(get.Value);
        Assert.Null(status.Active);
        Assert.True(await database.UserExistsAsync(database.UserId));
    }

    [Fact]
    public async Task Cancel_without_pending_request_returns_409()
    {
        var database = await FakeDeletionDatabase.CreateWithUserAsync();
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(database.UserId, accessToken: "not-a-jwt")
        };

        var result = await controller.Cancel(CancellationToken.None);
        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        var details = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.Equal("This deletion request can no longer be cancelled.", details.Title);
    }

    [Fact]
    public async Task Ownership_is_enforced_from_authenticated_identity()
    {
        var ownerDb = await FakeDeletionDatabase.CreateWithUserAsync();
        var strangerDb = await FakeDeletionDatabase.CreateSecondUserAsync(ownerDb);

        var ownerController = CreateController(ownerDb);
        ownerController.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(
                ownerDb.UserId,
                BearerToken(ClockNow.AddMinutes(-1)))
        };
        var created = Assert.IsType<DeletionResponse>(
            Assert.IsType<ObjectResult>(await ownerController.RequestDeletion(CancellationToken.None)).Value);

        var strangerController = CreateController(strangerDb);
        strangerController.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(strangerDb.UserId, BearerToken(ClockNow.AddMinutes(-1)))
        };

        var strangerGet = Assert.IsType<OkObjectResult>(await strangerController.Get(CancellationToken.None));
        var strangerStatus = Assert.IsType<DeletionStatusResponse>(strangerGet.Value);
        Assert.Null(strangerStatus.Active);

        var strangerCancel = Assert.IsType<ObjectResult>(await strangerController.Cancel(CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, strangerCancel.StatusCode);

        var ownerGet = Assert.IsType<OkObjectResult>(await ownerController.Get(CancellationToken.None));
        var ownerStatus = Assert.IsType<DeletionStatusResponse>(ownerGet.Value);
        Assert.Equal(created.DeletionRequestId, ownerStatus.Active!.DeletionRequestId);
        Assert.Equal(DeletionRequestStatuses.Pending, ownerStatus.Active.Status);
    }

    [Fact]
    public async Task Repeated_request_returns_200_with_existing_pending_row()
    {
        var database = await FakeDeletionDatabase.CreateWithUserAsync();
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(
                database.UserId,
                BearerToken(ClockNow.AddMinutes(-1)))
        };

        var first = Assert.IsAssignableFrom<ObjectResult>(await controller.RequestDeletion(CancellationToken.None));
        Assert.Equal(StatusCodes.Status201Created, first.StatusCode);
        var firstBody = Assert.IsType<DeletionResponse>(first.Value);

        var second = Assert.IsAssignableFrom<ObjectResult>(await controller.RequestDeletion(CancellationToken.None));
        Assert.Equal(StatusCodes.Status200OK, second.StatusCode);
        var secondBody = Assert.IsType<DeletionResponse>(second.Value);
        Assert.True(secondBody.AlreadyRequested);
        Assert.Equal(firstBody.DeletionRequestId, secondBody.DeletionRequestId);
        Assert.Single(await database.ListRequestsAsync(database.UserId));
    }

    [Fact]
    public async Task Account_missing_returns_404()
    {
        var database = FakeDeletionDatabase.CreateEmpty();
        var missingUserId = Guid.NewGuid();
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(
                missingUserId,
                BearerToken(ClockNow.AddMinutes(-1)))
        };

        var result = await controller.RequestDeletion(CancellationToken.None);
        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
        var details = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.Equal("Save your profile before requesting deletion.", details.Title);
        Assert.Empty(await database.ListRequestsAsync(missingUserId));
    }

    [Fact]
    public async Task Not_regular_user_returns_403()
    {
        var database = await FakeDeletionDatabase.CreateWithUserAsync(role: "Dietitian");
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(
                database.UserId,
                BearerToken(ClockNow.AddMinutes(-1)))
        };

        var result = await controller.RequestDeletion(CancellationToken.None);
        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, problem.StatusCode);
        var details = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.Equal("Account deletion is for user accounts.", details.Title);
        Assert.Empty(await database.ListRequestsAsync(database.UserId));
    }

    [Fact]
    public async Task User_database_unavailable_returns_503()
    {
        var database = FakeDeletionDatabase.CreateUnavailable();
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(
                database.UserId,
                BearerToken(ClockNow.AddMinutes(-1)))
        };

        var result = await controller.Get(CancellationToken.None);
        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.StatusCode);
        var details = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.Equal("Account deletion is temporarily unavailable.", details.Title);
    }

    [Fact]
    public async Task Cancel_while_processing_returns_409_and_leaves_request_unchanged()
    {
        var database = await FakeDeletionDatabase.CreateWithUserAsync();
        var requestId = await database.SeedRequestAsync(
            status: DeletionRequestStatuses.Processing,
            scheduledDeletionAt: ClockNow.UtcDateTime.AddDays(-1),
            reviewedForProcessing: true);
        var controller = CreateController(database);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = AuthenticatedContext(database.UserId, accessToken: "not-needed-for-cancel")
        };

        var result = await controller.Cancel(CancellationToken.None);
        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, problem.StatusCode);
        var details = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.Equal("This deletion request can no longer be cancelled.", details.Title);

        var rows = await database.ListRequestsAsync(database.UserId);
        var row = Assert.Single(rows);
        Assert.Equal(requestId, row.DeletionRequestID);
        Assert.Equal(DeletionRequestStatuses.Processing, row.Status);
        Assert.Null(row.CancelledAt);
    }

    [Fact]
    public async Task Authorize_middleware_rejects_anonymous_http_get()
    {
        using var host = await CreateAuthorizeTestHostAsync();
        var client = host.GetTestClient();

        var response = await client.GetAsync("/api/account/deletion");

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Authorize_middleware_allows_authenticated_http_get()
    {
        var userId = Guid.NewGuid();
        using var host = await CreateAuthorizeTestHostAsync(userId);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Test", userId.ToString("D"));

        var response = await client.GetAsync("/api/account/deletion");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"active\":null", payload, StringComparison.OrdinalIgnoreCase);
    }

    private static AccountDeletionController CreateController(IUserDatabase database) =>
        new(
            new DeletionService(database, new FixedTimeProvider(ClockNow)),
            new FixedTimeProvider(ClockNow),
            NullLogger<AccountDeletionController>.Instance);

    private static async Task<IHost> CreateAuthorizeTestHostAsync(Guid? seedUserId = null)
    {
        var database = seedUserId is null
            ? FakeDeletionDatabase.CreateEmpty()
            : await FakeDeletionDatabase.CreateWithUserAsync(userId: seedUserId);

        var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services =>
                {
                    services.AddLogging();
                    services.AddSingleton<IUserDatabase>(database);
                    services.AddSingleton<TimeProvider>(new FixedTimeProvider(ClockNow));
                    services.AddScoped<DeletionService>();
                    services.AddSingleton<ILogger<AccountDeletionController>>(
                        NullLogger<AccountDeletionController>.Instance);
                    // Do not use AddControllersAsServices: that validates every controller in the
                    // assembly at host start and requires Profile/Sync/Auth dependencies.
                    services.AddControllers()
                        .AddApplicationPart(typeof(AccountDeletionController).Assembly);
                    services.AddAuthentication(options =>
                        {
                            options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                            options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                        })
                        .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(
                            TestAuthHandler.SchemeName,
                            _ => { });
                    services.AddAuthorization();
                });
                webBuilder.Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapControllers());
                });
            })
            .StartAsync();

        return host;
    }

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

    private static string BearerToken(DateTimeOffset issuedAt)
    {
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            claims: [new Claim("iat", issuedAt.ToUnixTimeSeconds().ToString())]));
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class TestAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public const string SchemeName = "Test";

        public TestAuthHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder)
            : base(options, logger, encoder)
        {
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var header = Request.Headers.Authorization.ToString();
            if (string.IsNullOrWhiteSpace(header)
                || !header.StartsWith(SchemeName + " ", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var subject = header[(SchemeName.Length + 1)..].Trim();
            if (!Guid.TryParse(subject, out var userId))
            {
                return Task.FromResult(AuthenticateResult.Fail("Invalid test subject."));
            }

            var identity = new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")),
                    new Claim("sub", userId.ToString("D"))
                ],
                SupabaseAccessTokenValidator.AuthenticationType);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    private sealed class FakeDeletionDatabase : IUserDatabase
    {
        private readonly string _databaseName;
        private readonly bool _unavailable;

        private FakeDeletionDatabase(string databaseName, bool unavailable = false)
        {
            _databaseName = databaseName;
            _unavailable = unavailable;
        }

        public Guid UserId { get; private set; }
        public bool IsConfigured => !_unavailable;

        public static FakeDeletionDatabase CreateEmpty() =>
            new(Guid.NewGuid().ToString("N")) { UserId = Guid.NewGuid() };

        public static FakeDeletionDatabase CreateUnavailable() =>
            new(Guid.NewGuid().ToString("N"), unavailable: true) { UserId = Guid.NewGuid() };

        public static async Task<FakeDeletionDatabase> CreateWithUserAsync(
            string role = "User",
            Guid? userId = null)
        {
            var database = new FakeDeletionDatabase(Guid.NewGuid().ToString("N"))
            {
                UserId = userId ?? Guid.NewGuid()
            };
            await using var db = database.CreateContext();
            db.Users.Add(new User
            {
                UserID = database.UserId,
                FullName = "Controller Deletion Tester",
                Email = "controller-deletion@example.test",
                Role = role,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return database;
        }

        public static async Task<FakeDeletionDatabase> CreateSecondUserAsync(FakeDeletionDatabase shared)
        {
            var other = new FakeDeletionDatabase(shared._databaseName)
            {
                UserId = Guid.NewGuid()
            };
            await using var db = other.CreateContext();
            db.Users.Add(new User
            {
                UserID = other.UserId,
                FullName = "Stranger Deletion Tester",
                Email = "stranger-deletion@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return other;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            if (_unavailable)
            {
                throw new UserDatabaseUnavailableException("The user database session could not be established.");
            }

            return Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));
        }

        public async Task<Guid> SeedRequestAsync(
            string status,
            DateTime? scheduledDeletionAt,
            bool reviewedForProcessing)
        {
            await using var db = CreateContext();
            var request = new AccountDeletionRequest
            {
                DeletionRequestID = Guid.NewGuid(),
                UserID = UserId,
                RequestedAt = ClockNow.UtcDateTime.AddDays(-1),
                Status = status,
                ScheduledDeletionAt = scheduledDeletionAt,
                ReviewedForProcessing = reviewedForProcessing,
                SubjectFingerprint = DeletionSubjectFingerprint.For(UserId),
                ProcessingStartedAt = status == DeletionRequestStatuses.Processing
                    ? ClockNow.UtcDateTime
                    : null
            };
            db.AccountDeletionRequests.Add(request);
            await db.SaveChangesAsync();
            return request.DeletionRequestID;
        }

        public async Task<bool> UserExistsAsync(Guid userId)
        {
            await using var db = CreateContext();
            return await db.Users.AsNoTracking().AnyAsync(user => user.UserID == userId);
        }

        public async Task<List<AccountDeletionRequest>> ListRequestsAsync(Guid userId)
        {
            await using var db = CreateContext();
            return await db.AccountDeletionRequests.AsNoTracking()
                .Where(request => request.UserID == userId)
                .OrderBy(request => request.RequestedAt)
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
}
