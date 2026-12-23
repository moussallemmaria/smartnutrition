using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Models.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// FR-029 HTTP controller tests (2026-12-23): ProgressAnalyticsController over the in-memory TestDb, no database server.
// Same pattern as the AiAssistantController tests: the controller is called directly with a signed-in or anonymous principal.
public partial class ProgressAnalyticsServiceTests
{
    [Fact]
    public async Task Controller_rejects_anonymous_calls_with_401()
    {
        var database = await TestDb.CreateAsync();
        var controller = new ProgressAnalyticsController(database.CreateService(Now), NullLogger<ProgressAnalyticsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        Assert.IsType<UnauthorizedResult>(await controller.GetAnalytics(null, CancellationToken.None));
        Assert.IsType<UnauthorizedResult>(await controller.GetAccess(CancellationToken.None));
    }

    [Fact]
    public async Task Controller_returns_basic_analytics_to_a_free_user()
    {
        var database = await TestDb.CreateAsync();
        var controller = SignedInController(database);

        var access = Assert.IsType<ProgressAccessResponse>(Assert.IsType<OkObjectResult>(
            await controller.GetAccess(CancellationToken.None)).Value);
        Assert.Equal("Basic", access.AccessMode);
        Assert.False(access.IsDetailed);

        var analytics = Assert.IsType<ProgressAnalyticsResponse>(Assert.IsType<OkObjectResult>(
            await controller.GetAnalytics(null, CancellationToken.None)).Value);
        Assert.False(analytics.Access.IsDetailed);
        Assert.NotNull(analytics.Basic);
        Assert.Null(analytics.Detailed);
    }

    [Fact]
    public async Task Controller_returns_detailed_analytics_to_a_premium_user()
    {
        var database = await TestDb.CreateAsync();
        await database.AddSubscriptionAsync("Premium");
        var controller = SignedInController(database);

        var access = Assert.IsType<ProgressAccessResponse>(Assert.IsType<OkObjectResult>(
            await controller.GetAccess(CancellationToken.None)).Value);
        Assert.Equal("Detailed", access.AccessMode);
        Assert.True(access.IsDetailed);

        var analytics = Assert.IsType<ProgressAnalyticsResponse>(Assert.IsType<OkObjectResult>(
            await controller.GetAnalytics(null, CancellationToken.None)).Value);
        Assert.True(analytics.Access.IsDetailed);
        Assert.NotNull(analytics.Basic);
        Assert.NotNull(analytics.Detailed);
    }

    [Fact]
    public async Task Controller_refuses_a_non_regular_user_with_403()
    {
        var database = await TestDb.CreateAsync();
        await using (var db = database.CreateContext())
        {
            var user = await db.Users.SingleAsync(item => item.UserID == database.UserId);
            user.Role = DomainRules.Roles.Dietitian;
            await db.SaveChangesAsync();
        }

        var controller = SignedInController(database);

        var analytics = Assert.IsType<ObjectResult>(await controller.GetAnalytics(null, CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, analytics.StatusCode);
        var access = Assert.IsType<ObjectResult>(await controller.GetAccess(CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, access.StatusCode);
    }

    private static ProgressAnalyticsController SignedInController(TestDb database)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, database.UserId.ToString("D")),
                new Claim("sub", database.UserId.ToString("D"))
            ],
            SupabaseAccessTokenValidator.AuthenticationType);
        return new ProgressAnalyticsController(database.CreateService(Now), NullLogger<ProgressAnalyticsController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
            }
        };
    }
}
