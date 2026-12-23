using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 2 (BR-114): the server-side audit service, in memory.</summary>
public class AdminAuditServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    private static AdminAuditEntryRequest Entry(
        string action = "user.suspend",
        string resourceType = DomainRules.AdminAudit.User,
        string? resourceId = "8a1f0c1e-0000-4000-8000-000000000001",
        string? before = """{"Status":"Active"}""",
        string? after = """{"Status":"Suspended"}""") =>
        new(action, resourceType, resourceId, before is null ? null : Obj(before), after is null ? null : Obj(after));

    [Fact]
    public async Task System_admin_entry_is_recorded_with_actor_action_resource_time_and_values()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().RecordAsync(AdminActor.ForTests(world.AdminId), Entry(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        await using var db = world.Context();
        var stored = Assert.Single(await db.AdminAuditLog.ToListAsync());
        Assert.Equal(result.Value!.AuditEntryId, stored.AuditEntryID);
        Assert.Equal(world.AdminId, stored.ActorUserID);
        Assert.Equal("user.suspend", stored.Action);
        Assert.Equal(DomainRules.AdminAudit.User, stored.ResourceType);
        Assert.Equal("8a1f0c1e-0000-4000-8000-000000000001", stored.ResourceID);
        Assert.Equal("""{"Status":"Active"}""", stored.BeforeValues);
        Assert.Equal("""{"Status":"Suspended"}""", stored.AfterValues);
        Assert.Equal(Now.UtcDateTime, stored.OccurredAt);
    }

    [Fact]
    public async Task Only_before_or_only_after_values_are_accepted()
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        var actor = AdminActor.ForTests(world.AdminId);

        Assert.Equal(ClinicManagementOutcome.Ok, (await service.RecordAsync(actor, Entry("clinic.create", DomainRules.AdminAudit.Clinic, before: null, after: """{"ClinicName":"North","Address":"1 Main St"}"""), CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.RecordAsync(actor, Entry("food.retire", DomainRules.AdminAudit.Food, after: null, before: """{"Name":"Oats","FatG":7,"Allergens":["gluten"]}"""), CancellationToken.None)).Outcome);
        Assert.Equal(2, await world.CountAsync());
    }

    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    public async Task Non_admin_actors_are_refused_and_nothing_is_recorded(string role)
    {
        var world = await World.CreateAsync();
        var userId = await world.AddUserAsync(role);

        var result = await world.Service().RecordAsync(AdminActor.ForTests(userId), Entry(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Forbidden, result.Outcome);
        Assert.Equal(AdminAuditService.Messages.Forbidden, result.Message);
        Assert.Equal(0, await world.CountAsync());
    }

    [Fact]
    public async Task Unknown_actor_and_a_demoted_admin_are_refused()
    {
        var world = await World.CreateAsync();
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.RecordAsync(AdminActor.ForTests(Guid.NewGuid()), Entry(), CancellationToken.None)).Outcome);

        // The role is read again on every recording: an account no longer Admin is refused.
        await using (var db = world.Context())
        {
            (await db.Users.SingleAsync(user => user.UserID == world.AdminId)).Role = DomainRules.Roles.User;
            await db.SaveChangesAsync();
        }

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.RecordAsync(AdminActor.ForTests(world.AdminId), Entry(), CancellationToken.None)).Outcome);
        Assert.Equal(0, await world.CountAsync());
    }

    [Fact]
    public void Actor_comes_only_from_a_validated_supabase_identity()
    {
        var id = Guid.NewGuid();
        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()) };

        Assert.True(AdminActor.TryFrom(new ClaimsPrincipal(new ClaimsIdentity(claims, SupabaseAccessTokenValidator.AuthenticationType)), out var actor));
        Assert.Equal(id, actor.UserId);

        // Anonymous, another authentication scheme, missing or malformed subject: no actor.
        Assert.False(AdminActor.TryFrom(new ClaimsPrincipal(new ClaimsIdentity()), out _));
        Assert.False(AdminActor.TryFrom(new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies")), out _));
        Assert.False(AdminActor.TryFrom(new ClaimsPrincipal(new ClaimsIdentity([], SupabaseAccessTokenValidator.AuthenticationType)), out _));
        Assert.False(AdminActor.TryFrom(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "not-a-guid")], SupabaseAccessTokenValidator.AuthenticationType)), out _));
        Assert.False(AdminActor.TryFrom(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.Empty.ToString())], SupabaseAccessTokenValidator.AuthenticationType)), out _));
    }

    [Fact]
    public void Requests_carry_no_actor_field()
    {
        // The actor cannot be supplied with the entry: it is a separate, server-created AdminActor.
        Assert.DoesNotContain(typeof(AdminAuditEntryRequest).GetProperties(), property => property.Name.Contains("Actor", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(typeof(AdminActor).GetConstructors());
    }

    public static TheoryData<string, string> SensitiveValues => new()
    {
        { """{"Password":"x"}""", "before" },
        { """{"Profile":{"ResetToken":"x"}}""", "before" },
        { """{"Settings":[{"api_key":"x"}]}""", "before" },
        { """{"ServiceRoleKey":"x"}""", "before" },
        { """{"ConnectionString":"x"}""", "before" },
        { """{"Header":"Bearer abc.def"}""", "before" },
        { """{"Reason":"eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.abc"}""", "before" },
        { """{"Model":"sk-ant-abcdefghijklmnop"}""", "before" },
        { """{"Email":"person@example.com"}""", "before" },
        { """{"PhoneNumber":"+961"}""", "before" },
        { """{"DateOfBirth":"2000-01-01"}""", "before" },
        { """{"WeightKg":70}""", "before" },
        { """{"Profile":{"HeightCm":170}}""", "before" },
        { """{"Conditions":[{"ConditionName":"Diabetes"}]}""", "before" },
        { """{"Medication":"x"}""", "before" },
        { """{"ClinicalNotes":"x"}""", "before" },
        { """{"Notes":"x"}""", "before" },
    };

    [Theory]
    [MemberData(nameof(SensitiveValues))]
    public async Task Sensitive_and_personal_values_are_refused_before_the_database(string values, string field)
    {
        var world = await World.CreateAsync();

        var asBefore = await world.Service().RecordAsync(AdminActor.ForTests(world.AdminId), Entry(before: values), CancellationToken.None);
        var asAfter = await world.Service().RecordAsync(AdminActor.ForTests(world.AdminId), Entry(after: values, before: null), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, asBefore.Outcome);
        Assert.True(asBefore.Errors!.ContainsKey(field));
        Assert.Equal(ClinicManagementOutcome.Invalid, asAfter.Outcome);
        Assert.True(asAfter.Errors!.ContainsKey("after"));
        Assert.Equal(0, await world.CountAsync());
    }

    [Theory]
    [InlineData("User.Suspend", "action")]
    [InlineData("suspend", "action")]
    [InlineData("user.suspend.now.again.more", "action")]
    [InlineData("user..suspend", "action")]
    public async Task Invalid_action_names_are_refused(string action, string field)
    {
        var world = await World.CreateAsync();
        var result = await world.Service().RecordAsync(AdminActor.ForTests(world.AdminId), Entry(action), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(field));
        Assert.Equal(0, await world.CountAsync());
    }

    [Fact]
    public async Task Invalid_resource_values_and_sizes_are_refused()
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        var actor = AdminActor.ForTests(world.AdminId);

        async Task<string[]> Errors(AdminAuditEntryRequest request) =>
            (await service.RecordAsync(actor, request, CancellationToken.None)).Errors!.Keys.ToArray();

        Assert.Contains("action", await Errors(Entry("user." + new string('a', 80))));
        Assert.Contains("resourceType", await Errors(Entry(resourceType: "Payment")));
        Assert.Contains("resourceType", await Errors(Entry(resourceType: "user")));
        Assert.Contains("resourceId", await Errors(Entry(resourceId: "")));
        Assert.Contains("resourceId", await Errors(Entry(resourceId: " padded")));
        Assert.Contains("resourceId", await Errors(Entry(resourceId: new string('x', 101))));
        Assert.Contains("values", await Errors(Entry(before: null, after: null)));
        var large = new JsonObject { ["Description"] = new string('a', DomainRules.AdminAudit.MaxValuesBytes) };
        Assert.Contains("after", await Errors(new AdminAuditEntryRequest("food.update", DomainRules.AdminAudit.Food, "1", null, large)));
        Assert.Equal(0, await world.CountAsync());
    }

    [Fact]
    public void Size_estimate_never_undercounts_the_database_text()
    {
        // PostgreSQL prints {"a": 1, "b": [1, 2]}; the estimate must be at least that long.
        var values = Obj("""{"a":1,"b":[1,2],"c":{"d":"é"}}""");
        var databaseText = """{"a": 1, "b": [1, 2], "c": {"d": "é"}}""";

        Assert.True(AdminAuditValidator.DatabaseTextBytes(values) >= System.Text.Encoding.UTF8.GetByteCount(databaseText));
    }

    [Fact]
    public async Task Unconfigured_trusted_database_is_unavailable()
    {
        var world = await World.CreateAsync();
        world.Configured = false;

        var result = await world.Service().RecordAsync(AdminActor.ForTests(world.AdminId), Entry(), CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Unavailable, result.Outcome);
        Assert.Equal(0, await world.CountAsync());
    }

    [Fact]
    public async Task Refusal_is_never_committed_and_success_commits_once()
    {
        var world = await World.CreateAsync();
        var service = world.Service();

        await service.RecordAsync(AdminActor.ForTests(world.AdminId), Entry(before: """{"Password":"x"}"""), CancellationToken.None);
        await service.RecordAsync(AdminActor.ForTests(await world.AddUserAsync(DomainRules.Roles.ClinicAdmin)), Entry(), CancellationToken.None);
        Assert.Equal(0, world.Commits);

        await service.RecordAsync(AdminActor.ForTests(world.AdminId), Entry(), CancellationToken.None);
        Assert.Equal(1, world.Commits);
    }

    [Fact]
    public void Service_is_registered_and_uses_only_the_trusted_database()
    {
        var program = File.ReadAllText(Path.Combine(RepoRoot(), "Program.cs"));
        Assert.Contains("builder.Services.AddScoped<SmartNutrition.Admin.AdminAuditService>();", program, StringComparison.Ordinal);

        var constructor = Assert.Single(typeof(AdminAuditService).GetConstructors());
        Assert.Equal([typeof(ITrustedDatabase), typeof(TimeProvider)], constructor.GetParameters().Select(p => p.ParameterType));
    }

    internal static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SmartNutrition.csproj")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class World : ITrustedDatabase
    {
        private readonly string _name = "fr077-audit-" + Guid.NewGuid().ToString("N");

        public Guid AdminId { get; } = Guid.NewGuid();

        public bool Configured { get; set; } = true;

        public int Commits { get; private set; }

        public bool IsConfigured => Configured;

        public static async Task<World> CreateAsync()
        {
            var world = new World();
            await world.AddUserAsync(DomainRules.Roles.Admin, world.AdminId);
            return world;
        }

        public ApplicationDbContext Context() =>
            new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_name).Options);

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken)
        {
            // In memory there is no transaction: buffer saves and keep them only on commit.
            var db = Context();
            return Task.FromResult(UserDatabaseScope.ForTests(db, _ =>
            {
                Commits++;
                return Task.CompletedTask;
            }));
        }

        public AdminAuditService Service() => new(this, new Clock());

        public async Task<int> CountAsync()
        {
            await using var db = Context();
            return await db.AdminAuditLog.CountAsync();
        }

        public async Task<Guid> AddUserAsync(string role, Guid? id = null)
        {
            var userId = id ?? Guid.NewGuid();
            await using var db = Context();
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = role + " Person",
                Email = $"{userId:N}@fr077.test",
                Role = role,
                CreatedAt = Now.UtcDateTime,
            });
            await db.SaveChangesAsync();
            return userId;
        }
    }
}
