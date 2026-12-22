using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 6C1: suspended accounts are refused on every protected request. JwtBearer with test-only HMAC material
/// and the production identity rules, the real middleware, reader and own-status controller, an in-memory database.
/// </summary>
public class SuspendedAccountEnforcementTests
{
    private const string TestKey = "test-only-smartnutrition-jwt-signing-material-not-real!!";
    private const string Issuer = "https://project.example/auth/v1";
    private const string Audience = "authenticated";

    [Fact]
    public async Task Active_account_is_served_and_the_status_is_read_on_every_request()
    {
        var db = new MemoryUserDatabase();
        var user = await db.AddUserAsync(DomainRules.AccountStatuses.Active);
        using var host = await CreateHostAsync(db);
        var client = Client(host, user);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/protected")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/protected")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/protected", null)).StatusCode);

        Assert.Equal(3, db.Reads.Count);
        Assert.All(db.Reads, id => Assert.Equal(user, id));
        Assert.Equal(3, db.EndpointHits);
    }

    [Fact]
    public async Task Suspended_account_gets_a_consistent_403_and_never_reaches_the_endpoint()
    {
        var db = new MemoryUserDatabase();
        var user = await db.AddUserAsync(DomainRules.AccountStatuses.Suspended);
        using var host = await CreateHostAsync(db);
        var client = Client(host, user);

        foreach (var response in new[] { await client.GetAsync("/protected"), await client.PostAsync("/protected", null), await client.GetAsync("/policy") })
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(403, problem.RootElement.GetProperty("status").GetInt32());
            Assert.Equal(SuspendedAccountEnforcementMiddleware.SuspendedTitle, problem.RootElement.GetProperty("title").GetString());
            Assert.Equal(SuspendedAccountEnforcementMiddleware.SuspendedCode, problem.RootElement.GetProperty("code").GetString());
        }

        Assert.Equal(0, db.EndpointHits);
    }

    [Fact]
    public async Task Suspension_and_reactivation_take_effect_on_the_very_next_request()
    {
        var db = new MemoryUserDatabase();
        var user = await db.AddUserAsync(DomainRules.AccountStatuses.Active);
        using var host = await CreateHostAsync(db);
        var client = Client(host, user);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/protected")).StatusCode);
        await db.SetStatusAsync(user, DomainRules.AccountStatuses.Suspended);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/protected")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/protected")).StatusCode);
        await db.SetStatusAsync(user, DomainRules.AccountStatuses.Active);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/protected")).StatusCode);

        Assert.Equal(4, db.Reads.Count);
        Assert.Equal(2, db.EndpointHits);
    }

    [Fact]
    public async Task Anonymous_requests_keep_their_existing_behaviour_without_a_status_read()
    {
        var db = new MemoryUserDatabase();
        using var host = await CreateHostAsync(db);
        var client = host.GetTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/protected")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/account/status")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/public")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/anonymous")).StatusCode);
        Assert.Empty(db.Reads);
    }

    [Fact]
    public async Task Public_and_anonymous_endpoints_are_not_blocked_for_a_suspended_token()
    {
        var db = new MemoryUserDatabase();
        var user = await db.AddUserAsync(DomainRules.AccountStatuses.Suspended);
        using var host = await CreateHostAsync(db);
        var client = Client(host, user);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/public")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/anonymous")).StatusCode);
        Assert.Empty(db.Reads);
    }

    [Theory]
    [InlineData("bad-signature")]
    [InlineData("non-guid-subject")]
    [InlineData("expired")]
    [InlineData("wrong-audience")]
    public async Task Invalid_identities_are_rejected_as_before_without_a_status_read(string kind)
    {
        var db = new MemoryUserDatabase();
        var user = await db.AddUserAsync(DomainRules.AccountStatuses.Active);
        using var host = await CreateHostAsync(db);
        var client = host.GetTestClient();
        var token = kind switch
        {
            "bad-signature" => WriteToken(user.ToString("D"), key: "another-test-only-signing-material-not-real-at-all!!"),
            "non-guid-subject" => WriteToken("not-a-guid"),
            "expired" => WriteToken(user.ToString("D"), expires: DateTime.UtcNow.AddMinutes(-10)),
            _ => WriteToken(user.ToString("D"), audience: "someone-else"),
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/protected")).StatusCode);
        Assert.Empty(db.Reads);
        Assert.Equal(0, db.EndpointHits);
    }

    [Fact]
    public async Task Identity_comes_only_from_the_token_not_from_client_supplied_ids_or_roles()
    {
        var db = new MemoryUserDatabase();
        var active = await db.AddUserAsync(DomainRules.AccountStatuses.Active);
        var suspended = await db.AddUserAsync(DomainRules.AccountStatuses.Suspended);
        using var host = await CreateHostAsync(db);

        var activeClient = Client(host, active);
        activeClient.DefaultRequestHeaders.Add("X-User-Id", suspended.ToString());
        Assert.Equal(HttpStatusCode.OK, (await activeClient.GetAsync($"/protected?userId={suspended}")).StatusCode);

        // A suspended token stays refused whatever it claims about itself.
        var suspendedClient = Client(host, suspended, extraClaims: [new Claim("app_role", "Admin"), new Claim("account_status", "Active")]);
        suspendedClient.DefaultRequestHeaders.Add("X-User-Id", active.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await suspendedClient.GetAsync($"/protected?userId={active}")).StatusCode);

        Assert.Equal([active, suspended], db.Reads);
    }

    [Fact]
    public async Task Own_account_status_endpoint_is_the_only_exemption()
    {
        var db = new MemoryUserDatabase();
        var suspended = await db.AddUserAsync(DomainRules.AccountStatuses.Suspended);
        var active = await db.AddUserAsync(DomainRules.AccountStatuses.Active);
        using var host = await CreateHostAsync(db);

        var own = await Client(host, suspended).GetAsync("/api/account/status");
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        var body = await own.Content.ReadFromJsonAsync<AccountStatusResponse>();
        Assert.Equal(DomainRules.AccountStatuses.Suspended, body!.AccountStatus);
        Assert.NotNull(body.SuspendedAt);
        Assert.DoesNotContain("SuspendedBy", await own.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var activeBody = await (await Client(host, active).GetAsync("/api/account/status")).Content.ReadFromJsonAsync<AccountStatusResponse>();
        Assert.Equal(new AccountStatusResponse(DomainRules.AccountStatuses.Active, null), activeBody);

        // Every other protected route stays refused for the suspended account, including other account routes.
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(host, suspended).GetAsync("/api/account/other")).StatusCode);

        var marked = typeof(AccountStatusController).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttribute<AllowSuspendedAccountAttribute>() is not null)
                .Select(method => $"{type.Name}.{method.Name}"))
            .ToArray();
        Assert.Equal(["AccountStatusController.Get"], marked);
        Assert.Empty(typeof(AccountStatusController).Assembly.GetTypes().Where(type => type.GetCustomAttribute<AllowSuspendedAccountAttribute>() is not null));
        var get = typeof(AccountStatusController).GetMethod(nameof(AccountStatusController.Get))!;
        Assert.Equal([typeof(CancellationToken)], get.GetParameters().Select(parameter => parameter.ParameterType));
        Assert.NotNull(typeof(AccountStatusController).GetCustomAttribute<AuthorizeAttribute>());
    }

    [Fact]
    public async Task Database_failure_fails_closed_with_503_for_protected_requests_only()
    {
        var db = new MemoryUserDatabase();
        var user = await db.AddUserAsync(DomainRules.AccountStatuses.Active);
        using var host = await CreateHostAsync(db);
        var client = Client(host, user);
        db.Failure = new UserDatabaseUnavailableException("The user database could not be reached.", new TimeoutException());

        var refused = await client.GetAsync("/protected");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.NotNull(refused.Headers.RetryAfter);
        Assert.Contains(SuspendedAccountEnforcementMiddleware.UnavailableCode, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/account/status")).StatusCode);

        db.Failure = new InvalidOperationException("Any other failure.");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/protected")).StatusCode);
        db.Failure = new PostgresException("permission denied", "ERROR", "ERROR", "42501");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/protected")).StatusCode);

        // Public endpoints keep working.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/public")).StatusCode);
        Assert.Equal(0, db.EndpointHits);
    }

    [Fact]
    public async Task Unconfigured_database_and_unknown_status_values_fail_closed()
    {
        var db = new MemoryUserDatabase();
        var user = await db.AddUserAsync(DomainRules.AccountStatuses.Active);
        using var host = await CreateHostAsync(db);
        var client = Client(host, user);

        db.Configured = false;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/protected")).StatusCode);
        db.Configured = true;
        await db.SetStatusAsync(user, "Blocked");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/protected")).StatusCode);
        Assert.Equal(0, db.EndpointHits);
    }

    [Fact]
    public async Task Missing_profile_and_a_database_without_suspension_columns_keep_existing_behaviour()
    {
        var db = new MemoryUserDatabase();
        using var host = await CreateHostAsync(db);
        var newcomer = Guid.NewGuid();

        // No Users row yet (first sign-in): not suspended; the endpoint's own rules decide.
        Assert.Equal(HttpStatusCode.OK, (await Client(host, newcomer).GetAsync("/protected")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client(host, newcomer).GetAsync("/api/account/status")).StatusCode);

        // A database without the FR-077 columns (42703) cannot hold a suspension.
        db.Failure = new PostgresException("column \"AccountStatus\" does not exist", "ERROR", "ERROR", "42703");
        Assert.Equal(HttpStatusCode.OK, (await Client(host, newcomer).GetAsync("/protected")).StatusCode);
    }

    [Fact]
    public void Program_runs_the_check_after_authentication_and_before_authorization_with_suspension_switch_off()
    {
        var program = File.ReadAllText(Path.Combine(AdminAuditServiceTests.RepoRoot(), "Program.cs"));
        var order = new[] { "app.UseRouting();", "app.UseAuthentication();", "app.UseRateLimiter();", "app.UseSuspendedAccountEnforcement();", "app.UseAuthorization();", "app.MapControllers();" }
            .Select(marker => program.IndexOf(marker, StringComparison.Ordinal))
            .ToArray();
        Assert.All(order, position => Assert.True(position > 0));
        Assert.Equal(order.Order(), order);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(program, @"app\.UseSuspendedAccountEnforcement\(\)"));
        Assert.Contains("builder.Services.AddSuspendedAccountEnforcement();", program, StringComparison.Ordinal);
        Assert.Contains("if (!(OAuthLabEnvironment.IsActive(app.Environment) && OAuthLabEnvironment.IsAuthOnly(app.Configuration)))", program, StringComparison.Ordinal);
        Assert.Contains("new SmartNutrition.Admin.AdminAccountSuspensionGate(Enabled: false)", program, StringComparison.Ordinal);
    }

    [Fact]
    public void Public_controllers_are_unchanged_and_every_other_controller_requires_authorization()
    {
        var controllers = typeof(AccountStatusController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
            .ToArray();
        var withoutClassAuthorize = controllers
            .Where(type => type.GetCustomAttribute<AuthorizeAttribute>() is null)
            .Select(type => type.Name)
            .Order()
            .ToArray();
        Assert.Equal(["AuthController", "HomeController", "PaymentCallbacksController", "SimulatedCheckoutController"], withoutClassAuthorize);
    }

    private static HttpClient Client(IHost host, Guid userId, IEnumerable<Claim>? extraClaims = null)
    {
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", WriteToken(userId.ToString("D"), extraClaims: extraClaims));
        return client;
    }

    private static async Task<IHost> CreateHostAsync(MemoryUserDatabase db)
    {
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

        return await new HostBuilder()
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.ConfigureServices(services =>
                {
                    services.AddLogging();
                    services.AddRouting();
                    services.AddSingleton<IUserDatabase>(db);
                    services.AddSuspendedAccountEnforcement();
                    services.AddControllers().AddApplicationPart(typeof(AccountStatusController).Assembly);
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
                    services.AddAuthorization(options => options.AddPolicy("Named", policy => policy.RequireAuthenticatedUser()));
                });
                web.Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseSuspendedAccountEnforcement();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapControllers();
                        endpoints.MapMethods("/protected", ["GET", "POST"], () => { db.EndpointHits++; return Results.Ok("served"); }).RequireAuthorization();
                        endpoints.MapGet("/policy", () => { db.EndpointHits++; return Results.Ok("served"); }).RequireAuthorization("Named");
                        endpoints.MapGet("/api/account/other", () => { db.EndpointHits++; return Results.Ok("served"); }).RequireAuthorization();
                        endpoints.MapGet("/public", () => Results.Ok("public"));
                        endpoints.MapGet("/anonymous", () => Results.Ok("anonymous")).RequireAuthorization().AllowAnonymous();
                    });
                });
            })
            .StartAsync();
    }

    private static string WriteToken(string subject, string key = TestKey, string audience = Audience, DateTime? expires = null, IEnumerable<Claim>? extraClaims = null)
    {
        var claims = new List<Claim>
        {
            new("sub", subject),
            new("role", "authenticated"),
            new("iat", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
        };
        claims.AddRange(extraClaims ?? []);
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: audience,
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-30),
            expires: expires ?? DateTime.UtcNow.AddMinutes(30),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed class MemoryUserDatabase : IUserDatabase
    {
        private readonly string _name = "fr077-6c1-" + Guid.NewGuid().ToString("N");

        public List<Guid> Reads { get; } = [];

        public int EndpointHits { get; set; }

        public Exception? Failure { get; set; }

        public bool Configured { get; set; } = true;

        public bool IsConfigured => Configured;

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            Reads.Add(userId);
            if (Failure is not null)
            {
                throw Failure;
            }

            return Task.FromResult(UserDatabaseScope.ForTests(Context()));
        }

        private ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        public async Task<Guid> AddUserAsync(string status)
        {
            var id = Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User
            {
                UserID = id,
                FullName = "Probe Person",
                Email = $"{id:N}@fr077.test",
                Role = DomainRules.Roles.User,
                CreatedAt = DateTime.UtcNow,
                AccountStatus = status,
                SuspendedAt = status == DomainRules.AccountStatuses.Suspended ? DateTime.UtcNow : null,
                SuspendedByUserID = status == DomainRules.AccountStatuses.Suspended ? Guid.NewGuid() : null,
            });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task SetStatusAsync(Guid id, string status)
        {
            await using var db = Context();
            var user = await db.Users.SingleAsync(row => row.UserID == id);
            user.AccountStatus = status;
            user.SuspendedAt = status == DomainRules.AccountStatuses.Suspended ? DateTime.UtcNow : null;
            user.SuspendedByUserID = status == DomainRules.AccountStatuses.Suspended ? Guid.NewGuid() : null;
            await db.SaveChangesAsync();
        }
    }
}
