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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using SmartNutrition.Auth;
using SmartNutrition.Billing;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Nutrition;
using SmartNutrition.Planning;
using SmartNutrition.Profiles;
using Xunit;

namespace SmartNutrition.Tests;

// FR-002 Profile over HTTP: the real ProfileController, ProfileService and MealPlanService behind the real
// JwtBearer pipeline with the production identity rules (as in AuthJourneyFr001Tests). Tokens are test-only
// HMAC tokens and the database is in-memory; nothing contacts Supabase.
public class ProfileApiFr002Tests
{
    private const string TestKey = "test-only-smartnutrition-jwt-signing-material-not-real!!";
    private const string Issuer = "https://project.example/auth/v1";
    private const string Audience = "authenticated";
    private static readonly DateTimeOffset ClockNow = DateTimeOffset.Parse("2026-12-22T09:00:00Z");
    private static readonly Guid Peanuts = Guid.Parse("a2000000-0000-0000-0000-000000000001");

    private static object ValidBody() => new
    {
        fullName = "Api Tester",
        dateOfBirth = "1995-07-20",
        gender = "Male",
        heightCm = 178.0m,
        weightKg = 76.5m,
        activityLevel = "ModeratelyActive",
        workoutType = "Strength",
        goal = "GainWeight",
        dailyBudget = 20m,
        budgetCurrency = "USD",
        preferredMealsPerDay = 3,
        planningPreferences = "Quick lunches",
        timeZone = "Asia/Beirut",
        allergenIds = new[] { Peanuts },
        dietaryPreferenceIds = Array.Empty<Guid>(),
        cuisineIds = Array.Empty<Guid>(),
        foodDislikes = new[] { "Tomato" },
        medicalConditions = Array.Empty<string>()
    };

    [Fact]
    public async Task Get_and_put_without_a_token_answer_401_and_write_nothing()
    {
        await using var app = await ProfileApp.StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.GetAsync("/api/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.GetAsync("/api/profile/options")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Client.PutAsJsonAsync("/api/profile", ValidBody())).StatusCode);

        // A token signed with someone else's key is no better than none.
        var forged = WriteToken(Guid.NewGuid(), "forged@example.test", key: "attacker-controlled-signing-material-not-ours!!!");
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.SendAsync(HttpMethod.Put, forged, ValidBody())).StatusCode);

        await using var db = app.Database.CreateContext();
        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.UserProfiles.ToListAsync());
    }

    [Fact]
    public async Task Get_before_the_profile_exists_answers_404()
    {
        await using var app = await ProfileApp.StartAsync();
        var token = WriteToken(Guid.NewGuid(), "new@example.test");

        var response = await app.SendAsync(HttpMethod.Get, token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("No profile has been set up yet.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Invalid_profile_answers_400_with_field_errors_and_writes_nothing()
    {
        await using var app = await ProfileApp.StartAsync();
        var token = WriteToken(Guid.NewGuid(), "invalid@example.test");

        var response = await app.SendAsync(HttpMethod.Put, token, new
        {
            fullName = "Invalid Tester",
            dateOfBirth = "2015-01-01",   // under 18 (BR-001)
            gender = "Unknown",
            heightCm = 40m,
            weightKg = 76m,
            activityLevel = "ModeratelyActive",
            goal = "BecomeFamous",
            dailyBudget = 20m,           // budget without a currency
            preferredMealsPerDay = 9
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errors = problem.RootElement.GetProperty("errors");
        foreach (var field in new[] { "dateOfBirth", "gender", "heightCm", "goal", "budgetCurrency", "preferredMealsPerDay" })
        {
            Assert.True(errors.TryGetProperty(field, out _), $"Expected a validation error for {field}: {errors}");
        }

        Assert.Contains("aged 18 and over", errors.GetProperty("dateOfBirth")[0].GetString());
        Assert.False(errors.TryGetProperty("weightKg", out _));
        await using var db = app.Database.CreateContext();
        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.UserProfiles.ToListAsync());
    }

    [Fact]
    public async Task Unknown_allergy_id_answers_400_from_the_service()
    {
        await using var app = await ProfileApp.StartAsync();
        var token = WriteToken(Guid.NewGuid(), "unknown@example.test");
        var body = JsonSerializer.SerializeToNode(ValidBody(), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        body["allergenIds"] = new System.Text.Json.Nodes.JsonArray(Guid.NewGuid().ToString());

        var response = await app.SendAsync(HttpMethod.Put, token, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("allergenIds", out _));
    }

    [Fact]
    public async Task Valid_save_creates_the_profile_and_get_returns_it_for_the_token_subject_only()
    {
        await using var app = await ProfileApp.StartAsync();
        var userId = Guid.NewGuid();
        var token = WriteToken(userId, "saver@example.test");

        var saved = await app.SendAsync(HttpMethod.Put, token, ValidBody());
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var read = await app.SendAsync(HttpMethod.Get, token);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var document = JsonDocument.Parse(await read.Content.ReadAsStringAsync());
        var profile = document.RootElement;
        Assert.Equal("Api Tester", profile.GetProperty("fullName").GetString());
        Assert.Equal("saver@example.test", profile.GetProperty("email").GetString());
        Assert.Equal("1995-07-20", profile.GetProperty("dateOfBirth").GetString());
        Assert.Equal(31, profile.GetProperty("age").GetInt32());
        Assert.Equal("Male", profile.GetProperty("gender").GetString());
        Assert.Equal(178.0m, profile.GetProperty("heightCm").GetDecimal());
        Assert.Equal(76.5m, profile.GetProperty("weightKg").GetDecimal());
        Assert.Equal("ModeratelyActive", profile.GetProperty("activityLevel").GetString());
        Assert.Equal("Strength", profile.GetProperty("workoutType").GetString());
        Assert.Equal("GainWeight", profile.GetProperty("goal").GetString());
        Assert.Equal(20m, profile.GetProperty("dailyBudget").GetDecimal());
        Assert.Equal("USD", profile.GetProperty("budgetCurrency").GetString());
        Assert.Equal(3, profile.GetProperty("preferredMealsPerDay").GetInt32());
        Assert.Equal("Quick lunches", profile.GetProperty("planningPreferences").GetString());
        Assert.Equal(Peanuts, profile.GetProperty("allergenIds")[0].GetGuid());
        Assert.Equal("Tomato", profile.GetProperty("foodDislikes")[0].GetString());

        // The stored row belongs to the token subject; another signed-in user still has no profile.
        await using (var db = app.Database.CreateContext())
        {
            Assert.Equal(userId, (await db.UserProfiles.SingleAsync()).UserID);
            Assert.Equal(userId, (await db.Users.SingleAsync()).UserID);
        }

        var stranger = await app.SendAsync(HttpMethod.Get, WriteToken(Guid.NewGuid(), "stranger@example.test"));
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);
    }

    [Fact]
    public async Task Options_list_the_seeded_lookups_and_fixed_choices()
    {
        await using var app = await ProfileApp.StartAsync();
        using var request = Authorized(HttpMethod.Get, "/api/profile/options", WriteToken(Guid.NewGuid(), "options@example.test"));

        var response = await app.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Peanuts", document.RootElement.GetProperty("allergens")[0].GetProperty("name").GetString());
        Assert.Equal(4, document.RootElement.GetProperty("goals").GetArrayLength());
    }

    [Theory]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    [InlineData(DomainRules.Roles.Admin)]
    public async Task Non_regular_user_roles_answer_403_for_get_and_put(string role)
    {
        await using var app = await ProfileApp.StartAsync();
        var userId = Guid.NewGuid();
        await app.Database.SeedUserAsync(userId, role);
        var token = WriteToken(userId, "staff@example.test");

        var read = await app.SendAsync(HttpMethod.Get, token);
        var save = await app.SendAsync(HttpMethod.Put, token, ValidBody());

        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, save.StatusCode);
        Assert.Contains("Profiles are for user accounts.", await save.Content.ReadAsStringAsync());
        await using var db = app.Database.CreateContext();
        Assert.Empty(await db.UserProfiles.ToListAsync());
    }

    [Fact]
    public async Task Dietitian_applicant_account_answers_403_when_the_database_refuses_the_profile()
    {
        // FR-076 (BR-096): the database trigger refuses a Users/UserProfile row for an applicant account.
        // The in-memory provider has no trigger, so the same refusal is raised at save time.
        await using var app = await ProfileApp.StartAsync(refuseAsDietitianApplicant: true);
        var token = WriteToken(Guid.NewGuid(), "applicant@example.test");

        var response = await app.SendAsync(HttpMethod.Put, token, ValidBody());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("registered for a dietitian application", await response.Content.ReadAsStringAsync());
        await using var db = app.Database.CreateContext();
        Assert.Empty(await db.UserProfiles.ToListAsync());
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string url, string token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static string WriteToken(Guid userId, string email, string key = TestKey)
    {
        var expiry = DateTime.UtcNow.AddMinutes(30);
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
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed class ProfileApp : IAsyncDisposable
    {
        private readonly IHost _host;

        private ProfileApp(IHost host, ProfileDatabase database)
        {
            _host = host;
            Database = database;
            Client = host.GetTestClient();
        }

        public HttpClient Client { get; }
        public ProfileDatabase Database { get; }

        public static async Task<ProfileApp> StartAsync(bool refuseAsDietitianApplicant = false)
        {
            var database = await ProfileDatabase.CreateAsync(refuseAsDietitianApplicant);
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
                        services.AddSingleton<IUserDatabase>(database);
                        services.AddSingleton<TimeProvider>(new FixedTimeProvider(ClockNow));
                        services.AddSingleton<NutritionCalculator>();
                        services.AddSingleton<IPlanAccessLoader>(PassthroughPlanAccessLoader.Instance);
                        services.AddScoped<ProfileService>();
                        services.AddScoped<INutritionAssessmentService, NutritionAssessmentService>();
                        services.AddScoped<MealPlanService>();
                        services.AddControllers().AddApplicationPart(typeof(ProfileController).Assembly);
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
            return new ProfileApp(host, database);
        }

        public Task<HttpResponseMessage> SendAsync(HttpMethod method, string token, object? body = null)
        {
            var request = Authorized(method, "/api/profile", token);
            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            return Client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _host.StopAsync();
            _host.Dispose();
        }
    }

    private sealed class ProfileDatabase : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        private readonly bool _refuseAsDietitianApplicant;

        private ProfileDatabase(bool refuseAsDietitianApplicant) => _refuseAsDietitianApplicant = refuseAsDietitianApplicant;

        public bool IsConfigured => true;

        public static async Task<ProfileDatabase> CreateAsync(bool refuseAsDietitianApplicant)
        {
            var database = new ProfileDatabase(refuseAsDietitianApplicant);
            await using var db = database.CreateContext(seeding: true);
            db.Allergens.Add(new Allergen { AllergenID = Peanuts, Name = "Peanuts" });
            await db.SaveChangesAsync();
            return database;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public async Task SeedUserAsync(Guid userId, string role)
        {
            await using var db = CreateContext(seeding: true);
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "Seeded Account",
                Email = $"{userId:N}@example.test",
                Role = role,
                CreatedAt = ClockNow.UtcDateTime
            });
            await db.SaveChangesAsync();
        }

        public ApplicationDbContext CreateContext(bool seeding = false)
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name);
            if (_refuseAsDietitianApplicant && !seeding)
            {
                options.AddInterceptors(new DietitianApplicantRefusal());
            }

            return new ApplicationDbContext(options.Options);
        }
    }

    private sealed class DietitianApplicantRefusal : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<UserProfile>().Any(entry => entry.State == EntityState.Added))
            {
                throw new DbUpdateException(
                    "refused",
                    new PostgresException("dietitian_applicant_cannot_create_user_profile", "ERROR", "ERROR", "P0001"));
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedTimeProvider(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }
}
