using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using Xunit;
using World = SmartNutrition.Tests.AdminAccountSuspensionServiceTests.World;

namespace SmartNutrition.Tests;

/// <summary>FR-077 Part 6B: the suspend and reactivate endpoints (in memory, gate on unless stated).</summary>
public class AdminAccountStatusControllerTests
{
    private static ClaimsPrincipal Principal(Guid userId, string? claimedRole = null, string authenticationType = SupabaseAccessTokenValidator.AuthenticationType)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };
        if (claimedRole is not null)
        {
            claims.Add(new Claim(ClaimTypes.Role, claimedRole));
            claims.Add(new Claim("app_role", claimedRole));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType));
    }

    private static AdminAccountStatusController Controller(World world, ClaimsPrincipal user, bool enabled = true) =>
        new(world.Service(), new AdminAccountSuspensionGate(enabled), NullLogger<AdminAccountStatusController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };

    private static int? Status(IActionResult result) => (result as IStatusCodeActionResult)?.StatusCode;

    [Fact]
    public async Task Admin_suspends_and_reactivates_another_account()
    {
        var world = await World.CreateAsync(admins: 1);
        var user = await world.AddUserAsync(DomainRules.Roles.Dietitian);
        var admin = Principal(world.Admins[0]);

        var suspended = Assert.IsType<OkObjectResult>(await Controller(world, admin).Suspend(user, CancellationToken.None));
        var change = Assert.IsType<AdminAccountStatusChange>(suspended.Value);
        Assert.Equal((user, DomainRules.Roles.Dietitian, DomainRules.AccountStatuses.Suspended, world.Admins[0]),
            (change.UserId, change.Role, change.AccountStatus, change.SuspendedByUserId));
        Assert.NotNull(change.SuspendedAt);

        var reactivated = Assert.IsType<OkObjectResult>(await Controller(world, admin).Reactivate(user, CancellationToken.None));
        var back = Assert.IsType<AdminAccountStatusChange>(reactivated.Value);
        Assert.Equal((DomainRules.AccountStatuses.Active, DomainRules.Roles.Dietitian, (DateTime?)null, (Guid?)null),
            (back.AccountStatus, back.Role, back.SuspendedAt, back.SuspendedByUserId));
        Assert.Equal(2, await world.AuditCountAsync());
    }

    [Fact]
    public async Task Self_suspension_and_last_active_admin_answer_409_without_writes()
    {
        var world = await World.CreateAsync(admins: 1);
        var admin = world.Admins[0];

        var result = await Controller(world, Principal(admin)).Suspend(admin, CancellationToken.None);

        Assert.Equal(StatusCodes.Status409Conflict, Status(result));
        Assert.Equal(AdminAccountSuspensionService.Messages.Self, Assert.IsType<ProblemDetails>(((ObjectResult)result).Value).Title);
        Assert.Equal(DomainRules.AccountStatuses.Active, (await world.UserAsync(admin)).AccountStatus);
        Assert.Equal(0, await world.AuditCountAsync());
    }

    [Fact]
    public async Task One_admin_can_suspend_another_but_then_the_suspended_admin_is_forbidden()
    {
        var world = await World.CreateAsync(admins: 2);
        var (first, second) = (world.Admins[0], world.Admins[1]);

        Assert.IsType<OkObjectResult>(await Controller(world, Principal(first)).Suspend(second, CancellationToken.None));
        var bySuspended = await Controller(world, Principal(second)).Suspend(first, CancellationToken.None);
        var selfReactivation = await Controller(world, Principal(second)).Reactivate(second, CancellationToken.None);

        Assert.Equal(StatusCodes.Status403Forbidden, Status(bySuspended));
        Assert.Equal(StatusCodes.Status403Forbidden, Status(selfReactivation));
        Assert.Equal(1, await world.ActiveAdminCountAsync());
    }

    [Fact]
    public async Task Repeated_operations_answer_409_and_unknown_targets_404()
    {
        var world = await World.CreateAsync(admins: 1);
        var user = await world.AddUserAsync(DomainRules.Roles.User);
        var admin = Principal(world.Admins[0]);

        Assert.Equal(StatusCodes.Status409Conflict, Status(await Controller(world, admin).Reactivate(user, CancellationToken.None)));
        Assert.IsType<OkObjectResult>(await Controller(world, admin).Suspend(user, CancellationToken.None));
        Assert.Equal(StatusCodes.Status409Conflict, Status(await Controller(world, admin).Suspend(user, CancellationToken.None)));
        Assert.Equal(StatusCodes.Status404NotFound, Status(await Controller(world, admin).Suspend(Guid.NewGuid(), CancellationToken.None)));
        Assert.Equal(StatusCodes.Status404NotFound, Status(await Controller(world, admin).Reactivate(Guid.NewGuid(), CancellationToken.None)));
        Assert.Equal(1, await world.AuditCountAsync());
    }

    [Fact]
    public async Task Empty_target_id_answers_400()
    {
        var world = await World.CreateAsync(admins: 1);

        var result = await Controller(world, Principal(world.Admins[0])).Suspend(Guid.Empty, CancellationToken.None);

        var problem = Assert.IsType<ValidationProblemDetails>(Assert.IsAssignableFrom<ObjectResult>(result).Value);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.Status);
        Assert.Contains("userId", problem.Errors.Keys);
        Assert.Equal(0, await world.AuditCountAsync());
    }

    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.Dietitian)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    public async Task Non_admins_are_forbidden_even_when_the_token_claims_admin(string storedRole)
    {
        var world = await World.CreateAsync(admins: 1);
        var caller = await world.AddUserAsync(storedRole);
        var target = await world.AddUserAsync(DomainRules.Roles.User);

        Assert.Equal(StatusCodes.Status403Forbidden, Status(await Controller(world, Principal(caller, claimedRole: DomainRules.Roles.Admin)).Suspend(target, CancellationToken.None)));
        Assert.Equal(StatusCodes.Status403Forbidden, Status(await Controller(world, Principal(caller, claimedRole: DomainRules.Roles.Admin)).Suspend(world.Admins[0], CancellationToken.None)));
        Assert.Equal(DomainRules.AccountStatuses.Active, (await world.UserAsync(target)).AccountStatus);
        Assert.Equal(0, await world.AuditCountAsync());
    }

    [Fact]
    public async Task Only_a_validated_access_token_identifies_the_actor()
    {
        var world = await World.CreateAsync(admins: 1);
        var target = await world.AddUserAsync(DomainRules.Roles.User);

        Assert.IsType<UnauthorizedResult>(await Controller(world, new ClaimsPrincipal(new ClaimsIdentity())).Suspend(target, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await Controller(world, Principal(world.Admins[0], authenticationType: "Cookies")).Suspend(target, CancellationToken.None));
        Assert.Equal(DomainRules.AccountStatuses.Active, (await world.UserAsync(target)).AccountStatus);
    }

    [Fact]
    public async Task Gate_off_answers_404_and_never_reaches_the_service()
    {
        var world = await World.CreateAsync(admins: 2);
        var admin = Principal(world.Admins[0]);

        Assert.IsType<NotFoundResult>(await Controller(world, admin, enabled: false).Suspend(world.Admins[1], CancellationToken.None));
        Assert.IsType<NotFoundResult>(await Controller(world, admin, enabled: false).Reactivate(world.Admins[1], CancellationToken.None));
        Assert.Equal(2, await world.ActiveAdminCountAsync());
        Assert.Equal(0, world.Commits);
    }

    [Fact]
    public void Endpoints_take_no_body_and_no_actor_or_role_from_the_client()
    {
        var type = typeof(AdminAccountStatusController);
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>());
        Assert.Equal("api/admin/users/{userId:guid}", type.GetCustomAttribute<RouteAttribute>()!.Template);
        foreach (var (name, route) in new[] { ("Suspend", "suspend"), ("Reactivate", "reactivate") })
        {
            var method = type.GetMethod(name)!;
            Assert.Equal(route, method.GetCustomAttribute<HttpPostAttribute>()!.Template);
            Assert.Equal([typeof(Guid), typeof(CancellationToken)], method.GetParameters().Select(p => p.ParameterType));
            Assert.Null(method.GetCustomAttribute<AllowAnonymousAttribute>());
        }
    }

    [Fact]
    public async Task Audit_records_only_status_and_role()
    {
        var world = await World.CreateAsync(admins: 1);
        var user = await world.AddUserAsync(DomainRules.Roles.User);

        await Controller(world, Principal(world.Admins[0])).Suspend(user, CancellationToken.None);

        await using var db = world.Context();
        var entry = await db.AdminAuditLog.SingleAsync();
        Assert.Equal(("user.suspend", world.Admins[0], user.ToString("D")), (entry.Action, entry.ActorUserID, entry.ResourceID));
        Assert.Equal("""{"AccountStatus":"Active","Role":"User"}""", entry.BeforeValues);
        Assert.Equal("""{"AccountStatus":"Suspended","Role":"User"}""", entry.AfterValues);
        Assert.DoesNotContain("@", entry.BeforeValues + entry.AfterValues, StringComparison.Ordinal);
    }
}
