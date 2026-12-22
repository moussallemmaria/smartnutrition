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
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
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
/// FR-077 Part 6C2A: the real middleware, reader and own-status endpoint against the isolated project, through the
/// real restricted API login (NpgsqlUserDatabase: SET LOCAL ROLE authenticated, auth.uid() = token subject, RLS).
/// Read-only: no account is created, suspended or changed. A suspended identity is not available on this database
/// without creating a real account (Users.UserID references auth.users), so the Suspended path is covered in memory.
/// Runs when the isolated connections are configured; with FR077_REQUIRE_DB=1 a missing configuration fails.
/// </summary>
public class SuspendedAccountEnforcementPostgresTests
{
    private const string TestKey = "test-only-smartnutrition-jwt-signing-material-not-real!!";
    private const string Issuer = "https://project.example/auth/v1";
    private const string Audience = "authenticated";

    [Fact]
    public async Task Live_schema_has_the_suspension_columns_and_every_account_is_active()
    {
        if (!IsolatedTrusted.TryConnectionString(out var trusted))
        {
            return;
        }

        await using var connection = new NpgsqlConnection(trusted);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
        {
            await readOnly.ExecuteNonQueryAsync();
        }

        await using var columns = new NpgsqlCommand(
            """
            SELECT string_agg(column_name || ':' || data_type || ':' || is_nullable, ',' ORDER BY column_name)
            FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name = 'Users' AND column_name IN ('AccountStatus', 'SuspendedAt', 'SuspendedByUserID')
            """, connection, transaction);
        Assert.Equal(
            "AccountStatus:character varying:NO,SuspendedAt:timestamp with time zone:YES,SuspendedByUserID:uuid:YES",
            await columns.ExecuteScalarAsync());
        await using var notActive = new NpgsqlCommand(
            """SELECT count(*) FROM public."Users" WHERE "AccountStatus" <> 'Active' OR "SuspendedAt" IS NOT NULL OR "SuspendedByUserID" IS NOT NULL""",
            connection, transaction);
        Assert.Equal(0L, await notActive.ExecuteScalarAsync());
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task Active_account_is_served_and_its_status_is_read_from_the_database_on_every_request()
    {
        if (!TryReal(out var database) || !IsolatedTrusted.TryConnectionString(out var trusted))
        {
            return;
        }

        var user = await FirstActiveUserAsync(trusted);
        using var host = await CreateHostAsync(database);
        var client = Client(host, user);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/protected")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/protected", null)).StatusCode);
        Assert.Equal(4, database.Opened);
        Assert.Equal(4, database.Hits);

        var status = await client.GetAsync("/api/account/status");
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.Equal(new AccountStatusResponse(DomainRules.AccountStatuses.Active, null), await status.Content.ReadFromJsonAsync<AccountStatusResponse>());
        Assert.Contains("no-store", status.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(5, database.Opened);
        Assert.All(database.Subjects, subject => Assert.Equal(user, subject));
    }

    [Fact]
    public async Task Each_validated_subject_reads_only_its_own_row_through_row_level_security()
    {
        if (!TryReal(out var database) || !IsolatedTrusted.TryConnectionString(out var trusted))
        {
            return;
        }

        var user = await FirstActiveUserAsync(trusted);
        var stranger = Guid.NewGuid();
        using var host = await CreateHostAsync(database);

        // A token for a subject with no Users row: RLS shows nothing, so existing behaviour decides (no 403, no 503),
        // and the own-status endpoint reports no profile. A header naming a real account changes nothing.
        var client = Client(host, stranger);
        client.DefaultRequestHeaders.Add("X-User-Id", user.ToString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/protected?userId={user}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/account/status")).StatusCode);
        Assert.Equal([stranger, stranger], database.Subjects);
    }

    [Fact]
    public async Task Anonymous_and_public_routes_are_unchanged_and_never_read_the_database()
    {
        if (!TryReal(out var database))
        {
            return;
        }

        using var host = await CreateHostAsync(database);
        var anonymous = host.GetTestClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/protected")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/account/status")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/public")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/anonymous")).StatusCode);

        var signedIn = Client(host, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/public")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/anonymous")).StatusCode);
        Assert.Equal(0, database.Opened);
    }

    [Fact]
    public async Task Unreachable_database_answers_503_for_protected_requests_only()
    {
        if (!TryReal(out _))
        {
            return;
        }

        // The real Npgsql reader against a local port with nothing listening: a genuine connection failure.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{NpgsqlUserDatabase.ConnectionStringName}"] =
                    "Host=127.0.0.1;Port=1;Username=smartnutrition_api.unreachable;Password=not-a-secret;Timeout=3;Pooling=false",
            })
            .Build();
        var unreachable = new CountingUserDatabase(new NpgsqlUserDatabase(configuration));
        using var host = await CreateHostAsync(unreachable);
        var client = Client(host, Guid.NewGuid());

        var refused = await client.GetAsync("/protected");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.NotNull(refused.Headers.RetryAfter);
        using (var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()))
        {
            Assert.Equal(SuspendedAccountEnforcementMiddleware.UnavailableCode, problem.RootElement.GetProperty("code").GetString());
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/account/status")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/public")).StatusCode);
        Assert.Equal(0, unreachable.Hits);
    }

    private static bool TryReal(out CountingUserDatabase database)
    {
        database = null!;
        var required = Environment.GetEnvironmentVariable("FR077_REQUIRE_DB") == "1";
        var path = Path.Combine(AdminAuditServiceTests.RepoRoot(), "appsettings.Fr060Isolated.json");
        string? raw = null;
        if (File.Exists(path))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.TryGetProperty("ConnectionStrings", out var strings)
                && strings.TryGetProperty(NpgsqlUserDatabase.ConnectionStringName, out var value))
            {
                raw = value.GetString();
            }
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            Assert.False(required, "FR077_REQUIRE_DB=1 but the isolated UserConnection is not configured.");
            return false;
        }

        // Only the restricted API login of the isolated project, never the shared project.
        TestDatabaseTargetGuard.Validate(raw, "appsettings.Fr060Isolated.json ConnectionStrings:UserConnection");
        Assert.DoesNotContain("punnhqbwgvprdjrvtwpf", raw, StringComparison.Ordinal);
        var builder = new NpgsqlConnectionStringBuilder(raw) { Timeout = 30, CommandTimeout = 60, MaxPoolSize = 4 };
        Assert.Equal("smartnutrition_api.oyfkgluxjnflnppkijyb", builder.Username);
        Assert.Equal("1", Environment.GetEnvironmentVariable("FR077_REQUIRE_SUSPENSION_SCHEMA") ?? "1");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [$"ConnectionStrings:{NpgsqlUserDatabase.ConnectionStringName}"] = builder.ConnectionString })
            .Build();
        database = new CountingUserDatabase(new NpgsqlUserDatabase(configuration));
        return true;
    }

    private static async Task<Guid> FirstActiveUserAsync(string trusted)
    {
        await using var connection = new NpgsqlConnection(trusted);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
        {
            await readOnly.ExecuteNonQueryAsync();
        }

        await using var command = new NpgsqlCommand(
            """SELECT "UserID" FROM public."Users" WHERE "Role" = 'User' AND "AccountStatus" = 'Active' ORDER BY "UserID" LIMIT 1""",
            connection, transaction);
        var id = (Guid)(await command.ExecuteScalarAsync())!;
        await transaction.RollbackAsync();
        return id;
    }

    private static HttpClient Client(IHost host, Guid userId)
    {
        var client = host.GetTestClient();
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims:
            [
                new Claim("sub", userId.ToString("D")),
                new Claim("role", "authenticated"),
                new Claim("iat", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestKey)), SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    private static async Task<IHost> CreateHostAsync(CountingUserDatabase database)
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
                    services.AddSingleton<IUserDatabase>(database);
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
                    services.AddAuthorization();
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
                        endpoints.MapMethods("/protected", ["GET", "POST"], () => { database.Hits++; return Results.Ok("served"); }).RequireAuthorization();
                        endpoints.MapGet("/public", () => Results.Ok("public"));
                        endpoints.MapGet("/anonymous", () => Results.Ok("anonymous")).RequireAuthorization().AllowAnonymous();
                    });
                });
            })
            .StartAsync();
    }

    /// <summary>The real database, counting how often a scope is opened (one per status read).</summary>
    private sealed class CountingUserDatabase(IUserDatabase inner) : IUserDatabase
    {
        public int Opened { get; private set; }

        public int Hits { get; set; }

        public List<Guid> Subjects { get; } = [];

        public bool IsConfigured => inner.IsConfigured;

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            Opened++;
            Subjects.Add(userId);
            return inner.BeginAsync(userId, cancellationToken);
        }
    }
}
