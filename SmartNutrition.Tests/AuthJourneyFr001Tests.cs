using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Models.Auth;
using SmartNutrition.Nutrition;
using SmartNutrition.Profiles;
using SmartNutrition.Sync;
using Xunit;

namespace SmartNutrition.Tests;

// FR-001 acceptance journey over HTTP: create an account, sign in, read only your own
// account data, sign out. AuthController and SyncController run behind the real JwtBearer
// pipeline; Supabase Auth is an in-memory fake that issues test-only HMAC tokens.
public class AuthJourneyFr001Tests
{
    private const string TestKey = "test-only-smartnutrition-jwt-signing-material-not-real!!";
    private const string Issuer = "https://project.example/auth/v1";
    private const string Audience = "authenticated";
    private const string Password = "Journey!2026";
    private static readonly DateTimeOffset ClockNow = DateTimeOffset.Parse("2026-12-10T10:00:00Z");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Register_sign_in_read_own_data_and_sign_out()
    {
        await using var app = await JourneyApp.StartAsync();
        var client = app.Client;

        var signUp = await client.PostAsJsonAsync("/api/auth/signup", new
        {
            fullName = "Journey Tester",
            email = "journey@example.test",
            password = Password,
            confirmPassword = Password
        });
        Assert.Equal(HttpStatusCode.Created, signUp.StatusCode);
        var created = await signUp.Content.ReadFromJsonAsync<SignUpResponse>(Json);
        Assert.False(created!.RequiresEmailConfirmation);
        var userId = created.Session!.User.Id;

        var signIn = await client.PostAsJsonAsync("/api/auth/signin", new { email = "journey@example.test", password = Password });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        var session = await signIn.Content.ReadFromJsonAsync<AuthSessionResponse>(Json);
        Assert.Equal(userId, session!.User.Id);

        // Own account data: the snapshot belongs to the token subject.
        using var sync = Authorized(HttpMethod.Get, "/api/sync", session.AccessToken);
        var syncResponse = await client.SendAsync(sync);
        Assert.Equal(HttpStatusCode.OK, syncResponse.StatusCode);
        using (var body = JsonDocument.Parse(await syncResponse.Content.ReadAsStringAsync()))
        {
            var account = body.RootElement.GetProperty("account");
            Assert.Equal(userId, account.GetProperty("userId").GetGuid());
            Assert.Equal("journey@example.test", account.GetProperty("email").GetString());
        }

        var signOut = await client.PostAsJsonAsync("/api/auth/signout", new
        {
            accessToken = session.AccessToken,
            refreshToken = session.RefreshToken,
            scope = "local"
        });
        Assert.Equal(HttpStatusCode.OK, signOut.StatusCode);
        var signedOut = await signOut.Content.ReadFromJsonAsync<SignOutResponse>(Json);
        Assert.True(signedOut!.RemoteRevoked);

        // The revoked session can no longer be renewed, so the app must sign in again.
        var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = session.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);

        var anonymous = await client.GetAsync("/api/sync");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var again = await client.PostAsJsonAsync("/api/auth/signin", new { email = "journey@example.test", password = Password });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var renewed = await again.Content.ReadFromJsonAsync<AuthSessionResponse>(Json);
        Assert.Equal(userId, renewed!.User.Id);
        Assert.NotEqual(session.RefreshToken, renewed.RefreshToken);
    }

    [Fact]
    public async Task Signed_in_user_sees_only_their_own_records()
    {
        await using var app = await JourneyApp.StartAsync();
        var owner = await app.RegisterAsync("owner@example.test");
        var other = await app.RegisterAsync("other@example.test");
        await app.Database.SeedUserWithProgressAsync(owner.User.Id, "owner@example.test", 70.5m);
        await app.Database.SeedUserWithProgressAsync(other.User.Id, "other@example.test", 88.0m);

        var ownerSync = await app.ReadSyncAsync(owner.AccessToken);
        var otherSync = await app.ReadSyncAsync(other.AccessToken);

        Assert.Equal(owner.User.Id, ownerSync.GetProperty("account").GetProperty("userId").GetGuid());
        Assert.Equal(70.5m, ownerSync.GetProperty("latestProgress").GetProperty("weightKg").GetDecimal());
        Assert.Equal(other.User.Id, otherSync.GetProperty("account").GetProperty("userId").GetGuid());
        Assert.Equal(88.0m, otherSync.GetProperty("latestProgress").GetProperty("weightKg").GetDecimal());
    }

    [Fact]
    public async Task Sign_in_failures_are_reported_without_a_session()
    {
        await using var app = await JourneyApp.StartAsync();
        await app.RegisterAsync("known@example.test");

        var wrongPassword = await app.Client.PostAsJsonAsync("/api/auth/signin", new { email = "known@example.test", password = "Wrong!2026x" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.DoesNotContain("accessToken", await wrongPassword.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var unknown = await app.Client.PostAsJsonAsync("/api/auth/signin", new { email = "nobody@example.test", password = Password });
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);

        var duplicate = await app.Client.PostAsJsonAsync("/api/auth/signup", new
        {
            fullName = "Second Copy",
            email = "known@example.test",
            password = Password,
            confirmPassword = Password
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Sign_up_validation_rejects_bad_input_before_reaching_auth()
    {
        await using var app = await JourneyApp.StartAsync();

        var mismatch = await app.Client.PostAsJsonAsync("/api/auth/signup", new
        {
            fullName = "Mismatch",
            email = "mismatch@example.test",
            password = Password,
            confirmPassword = "Different!2026"
        });
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);

        var shortPassword = await app.Client.PostAsJsonAsync("/api/auth/signup", new
        {
            fullName = "Short",
            email = "short@example.test",
            password = "abc",
            confirmPassword = "abc"
        });
        Assert.Equal(HttpStatusCode.BadRequest, shortPassword.StatusCode);
        Assert.Equal(0, app.Auth.SignUpCalls);
    }

    [Fact]
    public async Task Email_confirmation_flow_returns_no_session_until_confirmed()
    {
        await using var app = await JourneyApp.StartAsync(requireEmailConfirmation: true);

        var signUp = await app.Client.PostAsJsonAsync("/api/auth/signup", new
        {
            fullName = "Pending Confirm",
            email = "pending@example.test",
            password = Password,
            confirmPassword = Password
        });
        Assert.Equal(HttpStatusCode.Accepted, signUp.StatusCode);
        var created = await signUp.Content.ReadFromJsonAsync<SignUpResponse>(Json);
        Assert.True(created!.RequiresEmailConfirmation);
        Assert.Null(created.Session);

        var early = await app.Client.PostAsJsonAsync("/api/auth/signin", new { email = "pending@example.test", password = Password });
        Assert.Equal(HttpStatusCode.Forbidden, early.StatusCode);

        app.Auth.Confirm("pending@example.test");
        var confirmed = await app.Client.PostAsJsonAsync("/api/auth/signin", new { email = "pending@example.test", password = Password });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
    }

    [Fact]
    public async Task Protected_data_rejects_missing_forged_and_expired_tokens()
    {
        await using var app = await JourneyApp.StartAsync();
        var session = await app.RegisterAsync("tokens@example.test");

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.GetAsync("/api/sync")).StatusCode);

        var forged = WriteToken(session.User.Id, "tokens@example.test", key: "attacker-controlled-signing-material-not-ours!!!");
        using var forgedRequest = Authorized(HttpMethod.Get, "/api/sync", forged);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.SendAsync(forgedRequest)).StatusCode);

        var expired = WriteToken(session.User.Id, "tokens@example.test", expires: DateTime.UtcNow.AddMinutes(-10));
        using var expiredRequest = Authorized(HttpMethod.Get, "/api/sync", expired);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.SendAsync(expiredRequest)).StatusCode);

        using var valid = Authorized(HttpMethod.Get, "/api/sync", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await app.Client.SendAsync(valid)).StatusCode);
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static string WriteToken(Guid userId, string email, string key = TestKey, DateTime? expires = null)
    {
        var expiry = expires ?? DateTime.UtcNow.AddMinutes(30);
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims:
            [
                new Claim("sub", userId.ToString("D")),
                new Claim("email", email),
                new Claim("role", "authenticated"),
                new Claim("jti", Guid.NewGuid().ToString("N"))
            ],
            notBefore: expiry.AddMinutes(-40),
            expires: expiry,
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed class JourneyApp : IAsyncDisposable
    {
        private readonly IHost _host;

        private JourneyApp(IHost host, FakeSupabaseAuth auth, JourneyDatabase database)
        {
            _host = host;
            Auth = auth;
            Database = database;
            Client = host.GetTestClient();
        }

        public HttpClient Client { get; }
        public FakeSupabaseAuth Auth { get; }
        public JourneyDatabase Database { get; }

        public static async Task<JourneyApp> StartAsync(bool requireEmailConfirmation = false)
        {
            var auth = new FakeSupabaseAuth(requireEmailConfirmation);
            var database = new JourneyDatabase(Guid.NewGuid().ToString("N"));
            var parameters = SupabaseAccessTokenValidator.CreateParameters(
                new SupabaseJwtSettings
                {
                    Issuer = Issuer,
                    Audience = Audience,
                    ClockSkew = TimeSpan.FromMinutes(1),
                    Method = SupabaseJwtSettings.HmacMethod,
                    Algorithms = ["HS256"]
                },
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestKey)));

            var host = await new HostBuilder()
                .ConfigureWebHost(web =>
                {
                    web.UseTestServer();
                    web.ConfigureServices(services =>
                    {
                        services.AddLogging();
                        services.AddSingleton<ISupabaseAuthService>(auth);
                        services.AddSingleton<IUserDatabase>(database);
                        services.AddSingleton<TimeProvider>(new FixedTimeProvider(ClockNow));
                        services.AddSingleton<NutritionCalculator>();
                        services.AddScoped<ProfileService>();
                        services.AddScoped<INutritionAssessmentService, NutritionAssessmentService>();
                        services.AddScoped<SyncService>();
                        services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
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
            return new JourneyApp(host, auth, database);
        }

        public async Task<AuthSessionResponse> RegisterAsync(string email)
        {
            var response = await Client.PostAsJsonAsync("/api/auth/signup", new
            {
                fullName = "Journey Tester",
                email,
                password = Password,
                confirmPassword = Password
            });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<SignUpResponse>(Json))!.Session!;
        }

        public async Task<JsonElement> ReadSyncAsync(string accessToken)
        {
            using var request = Authorized(HttpMethod.Get, "/api/sync", accessToken);
            var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.Clone();
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _host.StopAsync();
            _host.Dispose();
        }
    }

    // Mirrors the Supabase Auth behaviour the controller relies on: duplicate emails,
    // optional email confirmation, refresh-token rotation and revocation on sign-out.
    private sealed class FakeSupabaseAuth : ISupabaseAuthService
    {
        private readonly bool _requireEmailConfirmation;
        private readonly Dictionary<string, Account> _accounts = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Guid> _activeRefreshTokens = new(StringComparer.Ordinal);
        private readonly object _gate = new();

        public FakeSupabaseAuth(bool requireEmailConfirmation) => _requireEmailConfirmation = requireEmailConfirmation;

        public int SignUpCalls { get; private set; }

        public void Confirm(string email)
        {
            lock (_gate)
            {
                _accounts[email] = _accounts[email] with { Confirmed = true };
            }
        }

        public Task<SupabaseAuthResult> SignUpAsync(SignUpRequest request, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                SignUpCalls++;
                if (_accounts.ContainsKey(request.Email))
                {
                    return Task.FromResult(SupabaseAuthResult.Fail(SupabaseAuthFailure.DuplicateEmail));
                }

                var account = new Account(Guid.NewGuid(), request.Email, request.FullName, request.Password, !_requireEmailConfirmation);
                _accounts[request.Email] = account;
                return Task.FromResult(SupabaseAuthResult.Success(account.Confirmed ? Issue(account) : null));
            }
        }

        public Task<SupabaseAuthResult> SignInAsync(SignInRequest request, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_accounts.TryGetValue(request.Email, out var account)
                    || !string.Equals(account.Password, request.Password, StringComparison.Ordinal))
                {
                    return Task.FromResult(SupabaseAuthResult.Fail(SupabaseAuthFailure.InvalidCredentials));
                }

                return Task.FromResult(account.Confirmed
                    ? SupabaseAuthResult.Success(Issue(account))
                    : SupabaseAuthResult.Fail(SupabaseAuthFailure.EmailNotConfirmed));
            }
        }

        public Task<SupabaseAuthResult> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (!_activeRefreshTokens.Remove(request.RefreshToken, out var userId))
                {
                    return Task.FromResult(SupabaseAuthResult.Fail(SupabaseAuthFailure.InvalidCredentials));
                }

                var account = _accounts.Values.Single(item => item.Id == userId);
                return Task.FromResult(SupabaseAuthResult.Success(Issue(account)));
            }
        }

        public Task<SignOutOutcome> SignOutAsync(SignOutRequest request, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var subject = new JwtSecurityTokenHandler().ReadJwtToken(request.AccessToken).Subject;
                if (!Guid.TryParse(subject, out var userId))
                {
                    return Task.FromResult(new SignOutOutcome { RemoteRevoked = false, Failure = SupabaseAuthFailure.Rejected });
                }

                foreach (var token in _activeRefreshTokens.Where(item => item.Value == userId).Select(item => item.Key).ToList())
                {
                    _activeRefreshTokens.Remove(token);
                }

                return Task.FromResult(new SignOutOutcome { RemoteRevoked = true });
            }
        }

        private AuthSessionResponse Issue(Account account)
        {
            var refreshToken = $"refresh-{Guid.NewGuid():N}";
            _activeRefreshTokens[refreshToken] = account.Id;
            return new AuthSessionResponse
            {
                AccessToken = WriteToken(account.Id, account.Email),
                TokenType = "bearer",
                ExpiresIn = 1800,
                RefreshToken = refreshToken,
                User = new AuthUserResponse { Id = account.Id, Email = account.Email, FullName = account.FullName }
            };
        }

        public Task<SupabaseAuthResult> ExchangeOAuthCodeAsync(OAuthExchangeRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<(OAuthAuthorizeUrlResponse? Response, SupabaseAuthFailure? Failure)> StartLinkIdentityAsync(
            string accessToken,
            OAuthLinkStartRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<(AuthIdentitiesResponse? Identities, SupabaseAuthFailure? Failure)> GetIdentitiesAsync(
            string accessToken,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SupabaseAuthFailure?> UnlinkIdentityAsync(
            string accessToken,
            string identityId,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<OAuthReadinessResponse> GetOAuthReadinessAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private sealed record Account(Guid Id, string Email, string FullName, string Password, bool Confirmed);
    }

    private sealed class JourneyDatabase : IUserDatabase
    {
        private readonly string _name;

        public JourneyDatabase(string name) => _name = name;

        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public async Task SeedUserWithProgressAsync(Guid userId, string email, decimal weightKg)
        {
            await using var db = CreateContext();
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "Journey Tester",
                Email = email,
                Role = "User",
                CreatedAt = ClockNow.UtcDateTime
            });
            db.ProgressRecords.Add(new ProgressRecord
            {
                ProgressID = Guid.NewGuid(),
                UserID = userId,
                RecordedOn = DateOnly.FromDateTime(ClockNow.UtcDateTime),
                WeightKg = weightKg
            });
            await db.SaveChangesAsync();
        }

        private ApplicationDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedTimeProvider(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }
}
