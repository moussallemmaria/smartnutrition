using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using SmartNutrition.Auth;
using Xunit;

namespace SmartNutrition.Tests;

public class ApplicationRoleResolverTests
{
    private static readonly Guid UserId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");

    [Theory]
    [InlineData("User")]
    [InlineData("Dietitian")]
    [InlineData("ClinicAdmin")]
    [InlineData("Admin")]
    public void Stored_role_is_mapped_and_request_role_claims_are_ignored(string storedRole)
    {
        var principal = Authenticated(jwtRole: "service_role");

        var resolution = ApplicationRoleResolver.Resolve(principal, ApplicationRoleRead.Found(storedRole));

        Assert.True(resolution.Succeeded);
        Assert.Equal(UserId, resolution.UserId);
        Assert.Equal(storedRole, resolution.Role);
        Assert.Equal(storedRole, resolution.Principal!.FindFirst(ClaimTypes.Role)!.Value);
        Assert.Equal(
            ApplicationRoleResolver.SourceClaimValue,
            resolution.Principal.FindFirst(ApplicationRoleResolver.SourceClaimType)!.Value);
        Assert.Empty(resolution.Principal.FindAll("role"));
        Assert.DoesNotContain(
            resolution.Principal.Claims,
            claim => claim.Value == "service_role");
    }

    [Fact]
    public void Missing_user_is_denied()
    {
        var resolution = ApplicationRoleResolver.Resolve(Authenticated(), ApplicationRoleRead.Missing());

        Assert.Equal(ApplicationRoleResolutionStatus.MissingUser, resolution.Status);
        Assert.Null(resolution.Principal);
        Assert.Null(resolution.Role);
    }

    [Theory]
    [InlineData("service_role")]
    [InlineData("authenticated")]
    [InlineData("user")]
    public void Unknown_role_is_denied(string storedRole)
    {
        var resolution = ApplicationRoleResolver.Resolve(
            Authenticated(jwtRole: "Admin"),
            ApplicationRoleRead.Found(storedRole));

        Assert.Equal(ApplicationRoleResolutionStatus.UnknownRole, resolution.Status);
        Assert.Null(resolution.Principal);
        Assert.Null(resolution.Role);
    }

    [Fact]
    public void Empty_stored_role_is_a_missing_user()
    {
        var resolution = ApplicationRoleResolver.Resolve(
            Authenticated(),
            new ApplicationRoleRead(ApplicationRoleReadStatus.Found, ""));

        Assert.Equal(ApplicationRoleResolutionStatus.MissingUser, resolution.Status);
    }

    [Fact]
    public void Unauthenticated_principal_is_not_resolved()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        var resolution = ApplicationRoleResolver.Resolve(anonymous, ApplicationRoleRead.Found("Admin"));

        Assert.Equal(ApplicationRoleResolutionStatus.Unauthenticated, resolution.Status);
        Assert.Null(resolution.Principal);
    }

    [Fact]
    public async Task Handler_allows_a_resolved_user_and_replaces_the_request_principal()
    {
        var http = new DefaultHttpContext { User = Authenticated(jwtRole: "Admin") };
        var accessor = new HttpContextAccessor { HttpContext = http };
        var handler = new KnownApplicationUserHandler(new FakeRoleReader("Dietitian"), accessor);
        var context = new AuthorizationHandlerContext(
            [new KnownApplicationUserRequirement()],
            http.User,
            resource: null);

        await handler.HandleAsync(context);

        Assert.True(context.HasSucceeded);
        Assert.Equal("Dietitian", http.User.FindFirst(ClaimTypes.Role)!.Value);
        Assert.True(KnownApplicationUserHandler.HasDatabaseRole(http.User));
    }

    [Theory]
    [InlineData(ApplicationRoleReadStatus.Missing)]
    [InlineData(ApplicationRoleReadStatus.Unavailable)]
    public async Task Handler_denies_missing_and_unavailable_users(ApplicationRoleReadStatus status)
    {
        var http = new DefaultHttpContext { User = Authenticated(jwtRole: "Admin") };
        var accessor = new HttpContextAccessor { HttpContext = http };
        var handler = new KnownApplicationUserHandler(
            new FakeRoleReader(status, role: "Admin"),
            accessor);
        var context = new AuthorizationHandlerContext(
            [new KnownApplicationUserRequirement()],
            http.User,
            resource: null);

        await handler.HandleAsync(context);

        Assert.False(context.HasSucceeded);
        Assert.False(KnownApplicationUserHandler.HasDatabaseRole(http.User));
    }

    [Fact]
    public async Task Handler_does_not_read_a_role_for_an_anonymous_request()
    {
        var reader = new FakeRoleReader("Admin");
        var handler = new KnownApplicationUserHandler(reader, new HttpContextAccessor());
        var context = new AuthorizationHandlerContext(
            [new KnownApplicationUserRequirement()],
            new ClaimsPrincipal(new ClaimsIdentity()),
            resource: null);

        await handler.HandleAsync(context);

        Assert.False(context.HasSucceeded);
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task Unconfigured_reader_does_not_return_a_role()
    {
        var read = await new UnconfiguredApplicationRoleReader().ReadAsync(UserId, CancellationToken.None);

        Assert.Equal(ApplicationRoleReadStatus.Unavailable, read.Status);
        Assert.Null(read.Role);
    }

    private static ClaimsPrincipal Authenticated(string? jwtRole = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, UserId.ToString("D")),
            new("sub", UserId.ToString("D"))
        };
        if (jwtRole is not null)
        {
            claims.Add(new Claim("role", jwtRole));
            claims.Add(new Claim(ClaimTypes.Role, jwtRole));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(
            claims,
            SupabaseAccessTokenValidator.AuthenticationType,
            ClaimTypes.NameIdentifier,
            SupabaseAccessTokenValidator.UnusedRoleClaimType));
    }

    private sealed class FakeRoleReader : IApplicationRoleReader
    {
        private readonly ApplicationRoleRead _read;

        public FakeRoleReader(string role) => _read = ApplicationRoleRead.Found(role);

        public FakeRoleReader(ApplicationRoleReadStatus status, string? role) =>
            _read = new ApplicationRoleRead(status, role);

        public int Calls { get; private set; }

        public Task<ApplicationRoleRead> ReadAsync(Guid userId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_read);
        }
    }
}
