using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using Xunit;
using World = SmartNutrition.Tests.AdminAccountSuspensionServiceTests.World;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-077 Part 6B over HTTP: JwtBearer with test-only HMAC material and the production identity rules, the real
/// routes, and the in-memory database. No Program.cs, real secrets or database.
/// </summary>
public class AdminAccountStatusJwtPipelineTests
{
    private const string TestKey = "test-only-smartnutrition-jwt-signing-material-not-real!!";
    private const string Issuer = "https://project.example/auth/v1";
    private const string Audience = "authenticated";

    [Fact]
    public async Task Anonymous_requests_are_rejected_with_401()
    {
        var world = await World.CreateAsync(admins: 1);
        using var host = await CreateHostAsync(world, enabled: true);
        var target = await world.AddUserAsync(DomainRules.Roles.User);

        var response = await host.GetTestClient().PostAsync($"/api/admin/users/{target}/suspend", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(DomainRules.AccountStatuses.Active, (await world.UserAsync(target)).AccountStatus);
    }

    [Fact]
    public async Task With_the_gate_off_an_admin_gets_404_and_nothing_changes()
    {
        var world = await World.CreateAsync(admins: 1);
        using var host = await CreateHostAsync(world, enabled: false);
        var target = await world.AddUserAsync(DomainRules.Roles.User);
        var client = Client(host, world.Admins[0]);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/admin/users/{target}/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/admin/users/{target}/reactivate", null)).StatusCode);
        Assert.Equal(DomainRules.AccountStatuses.Active, (await world.UserAsync(target)).AccountStatus);
        Assert.Equal(0, await world.AuditCountAsync());
    }

    [Fact]
    public async Task Admin_suspends_and_reactivates_and_a_body_cannot_choose_the_actor()
    {
        var world = await World.CreateAsync(admins: 2);
        using var host = await CreateHostAsync(world, enabled: true);
        var target = await world.AddUserAsync(DomainRules.Roles.User);
        var client = Client(host, world.Admins[0]);

        // A forged body naming another administrator is ignored; the token's subject is the actor.
        var suspend = await client.PostAsJsonAsync($"/api/admin/users/{target}/suspend",
            new { actorUserId = world.Admins[1], role = "Admin", accountStatus = "Active" });
        Assert.Equal(HttpStatusCode.OK, suspend.StatusCode);
        var change = await suspend.Content.ReadFromJsonAsync<AdminAccountStatusChange>();
        Assert.Equal((DomainRules.AccountStatuses.Suspended, world.Admins[0]), (change!.AccountStatus, change.SuspendedByUserId));
        Assert.Equal(world.Admins[0], (await world.UserAsync(target)).SuspendedByUserID);

        var again = await client.PostAsync($"/api/admin/users/{target}/suspend", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var reactivate = await client.PostAsync($"/api/admin/users/{target}/reactivate", null);
        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);
        Assert.Equal(DomainRules.AccountStatuses.Active, (await world.UserAsync(target)).AccountStatus);
        Assert.Equal(2, await world.AuditCountAsync());
    }

    [Fact]
    public async Task Self_suspension_409_non_admin_403_unknown_404_and_bad_route_404()
    {
        var world = await World.CreateAsync(admins: 1);
        using var host = await CreateHostAsync(world, enabled: true);
        var user = await world.AddUserAsync(DomainRules.Roles.ClinicAdmin);
        var admin = Client(host, world.Admins[0]);

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/admin/users/{world.Admins[0]}/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(host, user).PostAsync($"/api/admin/users/{world.Admins[0]}/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/admin/users/{Guid.NewGuid()}/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync("/api/admin/users/not-a-guid/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/admin/users/{Guid.Empty}/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await admin.GetAsync($"/api/admin/users/{user}/suspend")).StatusCode);
        Assert.Equal(1, await world.ActiveAdminCountAsync());
        Assert.Equal(0, await world.AuditCountAsync());
    }

    private static HttpClient Client(IHost host, Guid userId)
    {
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", WriteToken(userId));
        return client;
    }

    private static async Task<IHost> CreateHostAsync(World world, bool enabled)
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
                    services.AddSingleton<ITrustedDatabase>(world);
                    services.AddSingleton<TimeProvider>(new AdminAccountSuspensionServiceTests.Clock());
                    services.AddScoped<AdminAuditService>();
                    services.AddScoped<AdminAccountSuspensionService>();
                    services.AddSingleton(new AdminAccountSuspensionGate(enabled));
                    services.AddControllers().AddApplicationPart(typeof(AdminAccountStatusController).Assembly);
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

    private static string WriteToken(Guid userId)
    {
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims:
            [
                new Claim("sub", userId.ToString("D")),
                new Claim("role", "authenticated"),
                new Claim("app_role", "Admin"),
                new Claim("iat", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(30),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestKey)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
