using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

// FR-004 auth pipeline: JwtBearer + AccountDeletionController with test-only HMAC material.
// This mirrors production middleware ordering without loading Program.cs or real secrets.
public class DeletionJwtPipelineTests
{
    private const string TestKey = "test-only-smartnutrition-jwt-signing-material-not-real!!";
    private const string Issuer = "https://project.example/auth/v1";
    private const string Audience = "authenticated";
    private static readonly DateTimeOffset ClockNow = DateTimeOffset.Parse("2026-11-13T17:00:00Z");

    [Fact]
    public async Task Anonymous_get_is_rejected_by_jwt_bearer_pipeline()
    {
        var database = await PipelineDatabase.CreateWithUserAsync();
        using var host = await CreateHostAsync(database);
        var client = host.GetTestClient();

        var response = await client.GetAsync("/api/account/deletion");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Authenticated_regular_user_can_get_and_request_deletion()
    {
        var database = await PipelineDatabase.CreateWithUserAsync();
        using var host = await CreateHostAsync(database);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            WriteToken(database.UserId, issuedAt: ClockNow.AddMinutes(-1)));

        var get = await client.GetAsync("/api/account/deletion");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);

        var post = await client.PostAsync("/api/account/deletion", null);
        Assert.Equal(HttpStatusCode.Created, post.StatusCode);
        Assert.Single(await database.ListRequestsAsync(database.UserId));
    }

    [Fact]
    public async Task Dietitian_token_cannot_create_a_deletion_request()
    {
        var database = await PipelineDatabase.CreateWithUserAsync(role: "Dietitian");
        using var host = await CreateHostAsync(database);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            WriteToken(database.UserId, issuedAt: ClockNow.AddMinutes(-1)));

        var post = await client.PostAsync("/api/account/deletion", null);

        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        Assert.Empty(await database.ListRequestsAsync(database.UserId));
    }

    [Fact]
    public async Task Stale_sign_in_is_rejected_for_deletion_request()
    {
        var database = await PipelineDatabase.CreateWithUserAsync();
        using var host = await CreateHostAsync(database);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            WriteToken(database.UserId, issuedAt: ClockNow.AddMinutes(-10)));

        var post = await client.PostAsync("/api/account/deletion", null);

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Empty(await database.ListRequestsAsync(database.UserId));
    }

    // FR-004 Google re-authentication: the app gets a fresh token from the Google OAuth (PKCE)
    // exchange. The server treats it exactly like a password sign-in token: only iat counts.
    [Fact]
    public async Task Fresh_google_oauth_token_can_create_a_deletion_request()
    {
        var database = await PipelineDatabase.CreateWithUserAsync();
        using var host = await CreateHostAsync(database);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            WriteToken(database.UserId, issuedAt: ClockNow.AddSeconds(-20), googleOAuth: true));

        var post = await client.PostAsync("/api/account/deletion", null);

        Assert.Equal(HttpStatusCode.Created, post.StatusCode);
        Assert.Single(await database.ListRequestsAsync(database.UserId));
    }

    [Fact]
    public async Task Stale_google_oauth_token_is_rejected_for_deletion_request()
    {
        var database = await PipelineDatabase.CreateWithUserAsync();
        using var host = await CreateHostAsync(database);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            WriteToken(database.UserId, issuedAt: ClockNow.AddMinutes(-10), googleOAuth: true));

        var post = await client.PostAsync("/api/account/deletion", null);

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Empty(await database.ListRequestsAsync(database.UserId));
    }

    [Fact]
    public async Task A_client_claim_of_reauthentication_does_not_replace_a_fresh_token()
    {
        var database = await PipelineDatabase.CreateWithUserAsync();
        using var host = await CreateHostAsync(database);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            WriteToken(database.UserId, issuedAt: ClockNow.AddMinutes(-10), googleOAuth: true));
        client.DefaultRequestHeaders.Add("X-Reauthenticated", "true");

        var post = await client.PostAsync(
            "/api/account/deletion?reauthenticated=true",
            new StringContent("{\"reauthenticated\":true}", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Empty(await database.ListRequestsAsync(database.UserId));
    }

    [Fact]
    public async Task Ownership_is_enforced_across_authenticated_subjects()
    {
        var ownerDb = await PipelineDatabase.CreateWithUserAsync();
        var strangerDb = await PipelineDatabase.CreateSecondUserAsync(ownerDb);
        using var host = await CreateHostAsync(ownerDb);

        var ownerClient = host.GetTestClient();
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            WriteToken(ownerDb.UserId, issuedAt: ClockNow.AddMinutes(-1)));
        Assert.Equal(HttpStatusCode.Created, (await ownerClient.PostAsync("/api/account/deletion", null)).StatusCode);

        var strangerClient = host.GetTestClient();
        strangerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            WriteToken(strangerDb.UserId, issuedAt: ClockNow.AddMinutes(-1)));
        var strangerGet = await strangerClient.GetAsync("/api/account/deletion");
        Assert.Equal(HttpStatusCode.OK, strangerGet.StatusCode);
        Assert.Contains("\"active\":null", await strangerGet.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var strangerCancel = await strangerClient.PostAsync("/api/account/deletion/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, strangerCancel.StatusCode);

        var ownerGet = await ownerClient.GetAsync("/api/account/deletion");
        Assert.Equal(HttpStatusCode.OK, ownerGet.StatusCode);
        Assert.Contains("\"status\":\"Pending\"", await ownerGet.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<IHost> CreateHostAsync(PipelineDatabase database)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestKey));
        var parameters = SupabaseAccessTokenValidator.CreateParameters(
            new SupabaseJwtSettings
            {
                Issuer = Issuer,
                Audience = Audience,
                ClockSkew = TimeSpan.FromMinutes(1),
                Method = SupabaseJwtSettings.HmacMethod,
                Algorithms = ["HS256"]
            },
            key);

        return await new HostBuilder()
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.ConfigureServices(services =>
                {
                    services.AddLogging();
                    services.AddSingleton<IUserDatabase>(database);
                    services.AddSingleton<TimeProvider>(new FixedTimeProvider(ClockNow));
                    services.AddScoped<DeletionService>();
                    services.AddSingleton<ILogger<AccountDeletionController>>(
                        NullLogger<AccountDeletionController>.Instance);
                    // Avoid AddControllersAsServices so only the matched controller is constructed.
                    services.AddControllers()
                        .AddApplicationPart(typeof(AccountDeletionController).Assembly);
                    services.AddAuthentication(options =>
                        {
                            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
                        })
                        .AddJwtBearer(jwt =>
                        {
                            jwt.MapInboundClaims = false;
                            jwt.RequireHttpsMetadata = false;
                            jwt.TokenValidationParameters = parameters;
                            jwt.Events = new JwtBearerEvents
                            {
                                OnTokenValidated = context =>
                                {
                                    var result = SupabaseAccessTokenValidator.ApplyIdentityRules(context.Principal);
                                    if (!result.Succeeded || result.Principal is null)
                                    {
                                        context.Fail("The access token was rejected.");
                                        return Task.CompletedTask;
                                    }

                                    context.Principal = result.Principal;
                                    return Task.CompletedTask;
                                }
                            };
                        });
                    services.AddAuthorization();
                });
                web.Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapControllers());
                });
            })
            .StartAsync();
    }

    private static string WriteToken(Guid userId, DateTimeOffset issuedAt, bool googleOAuth = false)
    {
        // Lifetime uses wall clock (JwtBearer does). iat is separate for RecentSignIn checks.
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestKey)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims:
            [
                new Claim("sub", userId.ToString("D")),
                new Claim("role", "authenticated"),
                new Claim("iat", issuedAt.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
                .. (googleOAuth
                    ? new[]
                    {
                        // Shape of a Supabase token after the Google OAuth exchange.
                        new Claim("app_metadata", "{\"provider\":\"google\",\"providers\":[\"google\"]}", JsonClaimValueTypes.Json),
                        new Claim("amr", "[{\"method\":\"oauth\",\"timestamp\":" + issuedAt.ToUnixTimeSeconds() + "}]", JsonClaimValueTypes.JsonArray)
                    }
                    : [])
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedTimeProvider(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class PipelineDatabase : IUserDatabase
    {
        private readonly string _name;

        private PipelineDatabase(string name) => _name = name;

        public Guid UserId { get; private set; }
        public bool IsConfigured => true;

        public static async Task<PipelineDatabase> CreateWithUserAsync(string role = "User")
        {
            var database = new PipelineDatabase(Guid.NewGuid().ToString("N")) { UserId = Guid.NewGuid() };
            await using var db = database.CreateContext();
            db.Users.Add(new User
            {
                UserID = database.UserId,
                FullName = "Pipeline Tester",
                Email = "pipeline@example.test",
                Role = role,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return database;
        }

        public static async Task<PipelineDatabase> CreateSecondUserAsync(PipelineDatabase shared)
        {
            var other = new PipelineDatabase(shared._name) { UserId = Guid.NewGuid() };
            await using var db = other.CreateContext();
            db.Users.Add(new User
            {
                UserID = other.UserId,
                FullName = "Pipeline Stranger",
                Email = "pipeline-stranger@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return other;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public async Task<List<AccountDeletionRequest>> ListRequestsAsync(Guid userId)
        {
            await using var db = CreateContext();
            return await db.AccountDeletionRequests.AsNoTracking()
                .Where(request => request.UserID == userId)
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
}
