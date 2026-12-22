using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using SmartNutrition.Admin;
using SmartNutrition.Assessments;
using SmartNutrition.Assistant;
using SmartNutrition.Auth;
using SmartNutrition.Billing;
using SmartNutrition.Clinics;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 10: System Administrator AI settings (backend).</summary>
public sealed class AdminAiSettingsTests
{
    private const string Endpoint = "https://ai.example.invalid/v1/chat/completions";
    private const string FakeKey = "sk-fr077-part10-not-a-real-key";
    private static readonly DateTime Base = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static AiModelCatalog Catalog(string assistantModel = "gpt-4o-mini", string? foodModel = null, int assistantTimeout = 45, int foodTimeout = 60) => new(
        Options.Create(new NutritionAssistantOptions { Endpoint = Endpoint, ApiKey = FakeKey, Model = assistantModel, TimeoutSeconds = assistantTimeout, AllowedModels = ["gpt-4o", " ", "bad model!"] }),
        Options.Create(new FoodPhotoAnalysisOptions { Endpoint = Endpoint, ApiKey = FakeKey, Model = foodModel, TimeoutSeconds = foodTimeout }));

    private static AdminAiFeatureSettingsRequest Request(bool? enabled = true, string? model = null, int? timeout = null) =>
        new() { Enabled = enabled, Model = model, TimeoutSeconds = timeout };

    [Fact]
    public async Task Defaults_come_from_configuration_and_no_credential_is_returned()
    {
        var world = await World.CreateAsync();
        var result = await world.Service().GetAsync(world.AdminId, default);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var assistant = result.Value!.Assistant;
        Assert.True(assistant.Enabled);
        Assert.True(assistant.ProviderConfigured);
        Assert.Equal("gpt-4o-mini", assistant.Model);
        Assert.False(assistant.ModelOverridden);
        Assert.Equal(["gpt-4o-mini", "gpt-4o"], assistant.AllowedModels); // configured model + valid configured extras only
        Assert.Equal(45, assistant.TimeoutSeconds);
        Assert.False(assistant.TimeoutOverridden);
        Assert.Null(assistant.UpdatedAt);
        var food = result.Value.FoodPhoto;
        Assert.False(food.ProviderConfigured);
        Assert.Equal("gpt-4o-mini", food.Model); // falls back to the assistant's model, as Program.cs does
        Assert.Equal(["gpt-4o-mini"], food.AllowedModels);
        Assert.Equal(60, food.TimeoutSeconds);
        Assert.Equal((5, 60), (food.MinTimeoutSeconds, food.MaxTimeoutSeconds));

        var json = JsonSerializer.Serialize(result.Value);
        Assert.DoesNotContain(FakeKey, json, StringComparison.Ordinal);
        Assert.DoesNotContain(Endpoint, json, StringComparison.Ordinal);
        Assert.DoesNotMatch("(?i)apikey|api_key|endpoint|secret|password|token|connection", json);
    }

    [Fact]
    public async Task An_update_stores_the_values_with_one_audit_entry_in_one_save_and_one_commit()
    {
        var world = await World.CreateAsync();
        var result = await world.Service().UpdateAsync(world.Admin, AiFeatures.Assistant, Request(false, "gpt-4o", 30), default);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.False(result.Value!.Enabled);
        Assert.Equal("gpt-4o", result.Value.Model);
        Assert.True(result.Value.ModelOverridden);
        Assert.Equal(30, result.Value.TimeoutSeconds);
        Assert.Equal(1, world.Commits);
        Assert.Equal(1, world.SavesWithSettingsAndAudit);
        Assert.Equal(0, world.SavesWithSettingsOnly);

        await using var db = world.Context();
        var settings = await db.PlatformSettings.OrderBy(item => item.SettingKey).ToListAsync();
        Assert.Equal(
            ["ai.assistant.enabled=false", "ai.assistant.model=gpt-4o", "ai.assistant.timeout_seconds=30"],
            settings.Select(item => $"{item.SettingKey}={item.SettingValue}").ToArray());
        Assert.All(settings, item => Assert.True(item.SettingKey.Length <= 80));
        var audit = await db.AdminAuditLog.SingleAsync();
        Assert.Equal("platform.ai.update", audit.Action);
        Assert.Equal(DomainRules.AdminAudit.PlatformSetting, audit.ResourceType);
        Assert.Equal("ai.assistant", audit.ResourceID);
        Assert.Equal(world.AdminId, audit.ActorUserID);
        var before = JsonNode.Parse(audit.BeforeValues!)!.AsObject();
        var after = JsonNode.Parse(audit.AfterValues!)!.AsObject();
        Assert.Null(before["Enabled"]);
        Assert.False((bool)after["Enabled"]!);
        Assert.Equal("gpt-4o", (string)after["Model"]!);
        Assert.Equal(30, (int)after["TimeoutSeconds"]!);
        Assert.DoesNotContain(FakeKey, audit.AfterValues!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Null_model_and_timeout_return_to_configuration_and_the_other_feature_is_untouched()
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.UpdateAsync(world.Admin, AiFeatures.Assistant, Request(true, "gpt-4o", 20), default)).Outcome);
        var reset = await service.UpdateAsync(world.Admin, AiFeatures.Assistant, Request(true), default);

        Assert.Equal(ClinicManagementOutcome.Ok, reset.Outcome);
        Assert.Equal("gpt-4o-mini", reset.Value!.Model);
        Assert.False(reset.Value.ModelOverridden);
        Assert.Equal(45, reset.Value.TimeoutSeconds);
        await using var db = world.Context();
        Assert.Equal(["ai.assistant.enabled"], await db.PlatformSettings.Select(item => item.SettingKey).ToArrayAsync());
        Assert.Equal(2, await db.AdminAuditLog.CountAsync());
        var read = await service.GetAsync(world.AdminId, default);
        Assert.True(read.Value!.FoodPhoto.Enabled);
        Assert.Null(read.Value.FoodPhoto.UpdatedAt);
    }

    [Theory]
    [InlineData(null, null, null, "enabled")]
    [InlineData(true, "gpt-5-unlisted", null, "model")]
    [InlineData(true, " gpt-4o", null, "model")] // refused, never trimmed into an allowed name
    [InlineData(true, "GPT-4O", null, "model")]
    [InlineData(true, "", null, "model")]
    [InlineData(true, null, 4, "timeoutSeconds")]
    [InlineData(true, null, 61, "timeoutSeconds")]
    [InlineData(true, null, 0, "timeoutSeconds")]
    [InlineData(true, null, -5, "timeoutSeconds")]
    public async Task Invalid_values_are_refused_and_nothing_is_saved(bool? enabled, string? model, int? timeout, string field)
    {
        var world = await World.CreateAsync();
        var result = await world.Service().UpdateAsync(world.Admin, AiFeatures.Assistant, Request(enabled, model, timeout), default);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Contains(field, result.Errors!.Keys);
        await world.AssertNothingSavedAsync();
    }

    [Fact]
    public async Task The_boundaries_5_and_60_seconds_are_accepted_and_food_photo_only_allows_its_own_models()
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.UpdateAsync(world.Admin, AiFeatures.FoodPhoto, Request(true, null, 5), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.UpdateAsync(world.Admin, AiFeatures.FoodPhoto, Request(true, "gpt-4o-mini", 60), default)).Outcome);
        // gpt-4o is allowed for the assistant only (it is in NutritionAssistant:AllowedModels).
        Assert.Equal(ClinicManagementOutcome.Invalid, (await service.UpdateAsync(world.Admin, AiFeatures.FoodPhoto, Request(true, "gpt-4o"), default)).Outcome);
    }

    [Theory]
    [InlineData("chat")]
    [InlineData("Assistant")]
    [InlineData("")]
    public async Task An_unknown_feature_is_not_found(string feature)
    {
        var world = await World.CreateAsync();
        Assert.Equal(ClinicManagementOutcome.NotFound, (await world.Service().UpdateAsync(world.Admin, feature, Request(), default)).Outcome);
        await world.AssertNothingSavedAsync();
    }

    [Theory]
    [InlineData(DomainRules.Roles.User, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Dietitian, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.ClinicAdmin, DomainRules.AccountStatuses.Active)]
    [InlineData(DomainRules.Roles.Admin, DomainRules.AccountStatuses.Suspended)]
    public async Task Only_an_active_system_admin_can_read_or_change_ai_settings(string role, string status)
    {
        var world = await World.CreateAsync();
        var caller = AdminActor.ForTests(await world.AddUserAsync(role, status));
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.GetAsync(caller.UserId, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.UpdateAsync(caller, AiFeatures.Assistant, Request(false), default)).Outcome);
        // The role is checked first: invalid input or an unknown feature from a non-admin is still Forbidden.
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.UpdateAsync(caller, "nope", Request(null, "x", 1), default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.GetAsync(Guid.NewGuid(), default)).Outcome);
        await world.AssertNothingSavedAsync();
    }

    public static TheoryData<Func<Exception>> AuditFailures => new()
    {
        () => new DbUpdateException("refused", new PostgresException("admin_audit_log_requires_system_administrator", "ERROR", "ERROR", "P0001")),
        () => new NpgsqlException("down"),
    };

    [Theory]
    [MemberData(nameof(AuditFailures))]
    public async Task When_the_audit_entry_cannot_be_saved_nothing_is_kept(Func<Exception> failure)
    {
        var world = await World.CreateAsync();
        world.FailAudit = () => throw failure();

        var result = await world.Service().UpdateAsync(world.Admin, AiFeatures.Assistant, Request(false, "gpt-4o", 30), default);

        Assert.NotEqual(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal(0, world.Commits);
        await world.AssertNothingSavedAsync();
        Assert.True((await world.Runtime().GetAsync(AiFeatures.Assistant, default)).Enabled);
    }

    [Fact]
    public async Task The_runtime_reader_applies_stored_values_and_ignores_values_outside_the_rules()
    {
        var world = await World.CreateAsync();
        var runtime = world.Runtime();
        Assert.Equal(AiFeatureRuntime.Default, await runtime.GetAsync(AiFeatures.Assistant, default));

        Assert.Equal(ClinicManagementOutcome.Ok, (await world.Service().UpdateAsync(world.Admin, AiFeatures.Assistant, Request(true, "gpt-4o", 12), default)).Outcome);
        Assert.Equal(new AiFeatureRuntime(true, "gpt-4o", 12), await runtime.GetAsync(AiFeatures.Assistant, default));
        Assert.Equal(AiFeatureRuntime.Default, await runtime.GetAsync(AiFeatures.FoodPhoto, default));

        // Values written outside this service (or a model later removed from configuration) are not applied.
        await world.SetRawAsync(("ai.food_photo.enabled", "yes"), ("ai.food_photo.model", "unlisted-model"), ("ai.food_photo.timeout_seconds", "600"));
        Assert.Equal(new AiFeatureRuntime(false, null, null), await runtime.GetAsync(AiFeatures.FoodPhoto, default)); // unreadable switch: off
        var read = (await world.Service().GetAsync(world.AdminId, default)).Value!.FoodPhoto;
        Assert.False(read.Enabled);
        Assert.Equal("gpt-4o-mini", read.Model);
        Assert.False(read.ModelOverridden);
        Assert.Equal(60, read.TimeoutSeconds);
    }

    [Fact]
    public async Task Without_a_trusted_database_ai_keeps_its_configured_behaviour_and_an_outage_fails_closed()
    {
        var unconfigured = new AiRuntimeSettings(new UnconfiguredTrusted(), Catalog(), NullLogger<AiRuntimeSettings>.Instance);
        Assert.Equal(AiFeatureRuntime.Default, await unconfigured.GetAsync(AiFeatures.Assistant, default));

        var down = new AiRuntimeSettings(new FailingTrusted(), Catalog(), NullLogger<AiRuntimeSettings>.Instance);
        Assert.False((await down.GetAsync(AiFeatures.FoodPhoto, default)).Enabled);
    }

    [Fact]
    public async Task A_disabled_assistant_refuses_before_touching_the_database_or_the_provider()
    {
        var provider = new RecordingAssistantProvider();
        var service = new AiAssistantService(new ThrowingUserDatabase(), provider, TimeProvider.System, PassthroughPlanAccessLoader.Instance, new FixedRuntime(new AiFeatureRuntime(false, null, null)));

        var result = await service.AskAsync(Guid.NewGuid(), null, "How much protein is in lentils?", default);

        Assert.Equal(AssistantOutcome.ProviderUnavailable, result.Outcome);
        Assert.Equal(AiAssistantService.DisabledMessage, result.Message);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task A_disabled_food_photo_analysis_refuses_before_touching_the_database_or_the_provider()
    {
        var provider = new RecordingFoodProvider();
        var service = new FoodPhotoAnalysisService(new ThrowingUserDatabase(), new UnconfiguredBodyPhotoStorage(), provider, TimeProvider.System, PassthroughPlanAccessLoader.Instance, new FixedRuntime(new AiFeatureRuntime(false, null, null)));

        var result = await service.AnalyzeAsync(Guid.NewGuid(), "token", "image/jpeg", "a.jpg", [0xFF, 0xD8, 0xFF, 0xD9], default);

        Assert.Equal(FoodPhotoOutcome.ProviderUnavailable, result.Outcome);
        Assert.Equal(FoodPhotoAnalysisService.DisabledMessage, result.Message);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task The_assistant_provider_uses_the_administrators_model_and_timeout_per_request()
    {
        var handler = new CapturingHandler("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"Lentils have protein.\"}}]}");
        var factory = new CapturingFactory(handler);
        var provider = new OpenAiCompatibleNutritionAssistantProvider(
            factory,
            Options.Create(new NutritionAssistantOptions { Endpoint = Endpoint, ApiKey = FakeKey, Model = "gpt-4o-mini", TimeoutSeconds = 45 }),
            NullLogger<OpenAiCompatibleNutritionAssistantProvider>.Instance);

        await provider.CompleteAsync(new NutritionAssistantRequest(Guid.NewGuid(), Guid.NewGuid(), "protein in lentils?", [], null, new NutritionAssistantRuntime("gpt-4o", 12)), default);
        await provider.CompleteAsync(new NutritionAssistantRequest(Guid.NewGuid(), Guid.NewGuid(), "protein in lentils?", []), default);

        Assert.Equal(["gpt-4o", "gpt-4o-mini"], handler.Models);
        Assert.Equal([TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(45)], factory.Timeouts());
    }

    [Fact]
    public async Task The_food_photo_provider_uses_the_administrators_model_and_timeout_per_request()
    {
        var handler = new CapturingHandler("{}", HttpStatusCode.InternalServerError);
        var factory = new CapturingFactory(handler);
        var provider = new OpenAiCompatibleFoodPhotoAnalysisProvider(factory, Endpoint, FakeKey, "gpt-4o-mini", 60, NullLogger<OpenAiCompatibleFoodPhotoAnalysisProvider>.Instance);

        await Assert.ThrowsAnyAsync<Exception>(() => provider.AnalyzeAsync(new FoodPhotoAnalysisProviderRequest(Guid.NewGuid(), "image/jpeg", new byte[] { 1 }, "gpt-4o", 9), default));
        await Assert.ThrowsAnyAsync<Exception>(() => provider.AnalyzeAsync(new FoodPhotoAnalysisProviderRequest(Guid.NewGuid(), "image/jpeg", new byte[] { 1 }), default));

        Assert.Equal(["gpt-4o", "gpt-4o-mini"], handler.Models);
        Assert.Equal([TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(60)], factory.Timeouts());
    }

    [Fact]
    public async Task The_controller_needs_a_signed_in_active_admin_and_never_returns_credentials()
    {
        var world = await World.CreateAsync();
        Assert.IsType<UnauthorizedResult>(await world.Controller(new ClaimsPrincipal(new ClaimsIdentity())).Get(default));
        var user = await world.AddUserAsync(DomainRules.Roles.User);
        // A role claimed in the token is ignored: the stored role decides.
        var forbidden = Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(user, "Admin")).Get(default));
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(user, "Admin")).Update(AiFeatures.Assistant, Request(false), default)).StatusCode);

        var ok = Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Get(default));
        var json = JsonSerializer.Serialize(ok.Value);
        Assert.DoesNotContain(FakeKey, json, StringComparison.Ordinal);
        Assert.DoesNotContain("example.invalid", json, StringComparison.Ordinal);
        var updated = Assert.IsType<OkObjectResult>(await world.Controller(Principal(world.AdminId)).Update(AiFeatures.FoodPhoto, Request(false, null, 20), default));
        Assert.False(Assert.IsType<AdminAiFeatureSettings>(updated.Value).Enabled);
        var invalid = Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Update(AiFeatures.FoodPhoto, Request(true, null, 90), default));
        Assert.Equal(StatusCodes.Status400BadRequest, invalid.StatusCode);
        var missing = Assert.IsAssignableFrom<ObjectResult>(await world.Controller(Principal(world.AdminId)).Update("unknown", Request(), default));
        Assert.Equal(StatusCodes.Status404NotFound, missing.StatusCode);
    }

    [Fact]
    public void The_request_refuses_unknown_members_such_as_an_api_key()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminAiFeatureSettingsRequest>("{\"enabled\":true,\"apiKey\":\"sk-x\"}", options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminAiFeatureSettingsRequest>("{\"enabled\":true,\"endpoint\":\"https://x\"}", options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AdminAiFeatureSettingsRequest>("{\"enabled\":true,\"timeoutSeconds\":12.5}", options));
        Assert.Equal(30, JsonSerializer.Deserialize<AdminAiFeatureSettingsRequest>("{\"enabled\":false,\"model\":null,\"timeoutSeconds\":30}", options)!.TimeoutSeconds);
    }

    private static ClaimsPrincipal Principal(Guid userId, string? claimedRole = null)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };
        if (claimedRole is not null)
        {
            claims.Add(new Claim(ClaimTypes.Role, claimedRole));
            claims.Add(new Claim("app_role", claimedRole));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, SupabaseAccessTokenValidator.AuthenticationType));
    }

    private sealed class SimpleProblemDetailsFactory : ProblemDetailsFactory
    {
        public override ProblemDetails CreateProblemDetails(HttpContext httpContext, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new() { Status = statusCode, Title = title };

        public override ValidationProblemDetails CreateValidationProblemDetails(HttpContext httpContext, ModelStateDictionary modelStateDictionary, int? statusCode = null, string? title = null, string? type = null, string? detail = null, string? instance = null) =>
            new(modelStateDictionary) { Status = statusCode, Title = title };
    }

    private sealed class SaveObserver(World world) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var tracker = eventData.Context!.ChangeTracker;
            var settings = tracker.Entries<PlatformSetting>().Any(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
            var audit = tracker.Entries<AdminAuditEntry>().Any(entry => entry.State == EntityState.Added);
            if (audit && world.FailAudit is { } fail)
            {
                fail();
            }

            if (settings && audit) world.SavesWithSettingsAndAudit++;
            else if (settings && !world.Seeding) world.SavesWithSettingsOnly++;
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-ai-settings-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();
        public AdminActor Admin => AdminActor.ForTests(AdminId);
        public Action? FailAudit { get; set; }
        public bool Seeding { get; private set; }
        public int SavesWithSettingsAndAudit { get; set; }
        public int SavesWithSettingsOnly { get; set; }
        public int Commits { get; private set; }
        public bool IsConfigured => true;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync(DomainRules.Roles.Admin, id: world.AdminId);
            return world;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).AddInterceptors(new SaveObserver(this)).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Context(), _ =>
            {
                Commits++;
                return Task.CompletedTask;
            }));

        public AdminAiSettingsService Service() =>
            new(this, new AdminAuditService(this, TimeProvider.System), Catalog(), new RecordingAssistantProvider(), new UnconfiguredFoodPhotoAnalysisProvider(), TimeProvider.System);

        public AiRuntimeSettings Runtime() => new(this, Catalog(), NullLogger<AiRuntimeSettings>.Instance);

        public AdminAiSettingsController Controller(ClaimsPrincipal user) =>
            new(Service(), NullLogger<AdminAiSettingsController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
                ProblemDetailsFactory = new SimpleProblemDetailsFactory(),
            };

        public async Task<Guid> AddUserAsync(string role, string status = DomainRules.AccountStatuses.Active, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User { UserID = userId, FullName = role + " Person", Email = $"{userId:N}@fr077.test", Role = role, CreatedAt = Base, AccountStatus = status });
            await db.SaveChangesAsync();
            return userId;
        }

        public async Task SetRawAsync(params (string Key, string Value)[] values)
        {
            Seeding = true;
            await using var db = Context();
            foreach (var (key, value) in values) db.PlatformSettings.Add(new PlatformSetting { SettingKey = key, SettingValue = value, UpdatedAt = Base });
            await db.SaveChangesAsync();
            Seeding = false;
        }

        public async Task AssertNothingSavedAsync()
        {
            await using var db = Context();
            Assert.Empty(await db.PlatformSettings.ToListAsync());
            Assert.Empty(await db.AdminAuditLog.ToListAsync());
            Assert.Equal(0, SavesWithSettingsOnly);
        }
    }

    private sealed class UnconfiguredTrusted : ITrustedDatabase
    {
        public bool IsConfigured => false;
        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not configured");
    }

    private sealed class FailingTrusted : ITrustedDatabase
    {
        public bool IsConfigured => true;
        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) => throw new NpgsqlException("down");
    }

    private sealed class ThrowingUserDatabase : IUserDatabase
    {
        public bool IsConfigured => true;
        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) => throw new InvalidOperationException("The database must not be used while the feature is off.");
    }

    private sealed class FixedRuntime(AiFeatureRuntime runtime) : IAiRuntimeSettings
    {
        public Task<AiFeatureRuntime> GetAsync(string feature, CancellationToken cancellationToken) => Task.FromResult(runtime);
    }

    private sealed class RecordingAssistantProvider : INutritionAssistantProvider
    {
        public int Calls { get; private set; }
        public bool IsConfigured => true;

        public Task<NutritionAssistantResult> CompleteAsync(NutritionAssistantRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new NutritionAssistantResult("answer", true, "test"));
        }
    }

    private sealed class RecordingFoodProvider : IFoodPhotoAnalysisProvider
    {
        public int Calls { get; private set; }
        public bool IsConfigured => true;

        public Task<FoodPhotoAnalysisProviderResult> AnalyzeAsync(FoodPhotoAnalysisProviderRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new FoodPhotoAnalysisProviderResult([], true, "test"));
        }
    }

    private sealed class CapturingFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        private readonly List<HttpClient> _clients = [];

        public HttpClient CreateClient(string name)
        {
            var client = new HttpClient(handler, disposeHandler: false);
            _clients.Add(client);
            return client;
        }

        public TimeSpan[] Timeouts() => _clients.Select(client => client.Timeout).ToArray();
    }

    private sealed class CapturingHandler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<string> Models { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var payload = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            Models.Add((string)payload["model"]!);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }
}
