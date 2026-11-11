using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Deletion;

namespace SmartNutrition.Auth;

public static class ApplicationPolicies
{
    public const string KnownUser = "KnownApplicationUser";
}

public enum ApplicationRoleReadStatus
{
    Found,
    Missing,
    Unavailable
}

public readonly record struct ApplicationRoleRead(ApplicationRoleReadStatus Status, string? Role)
{
    public static ApplicationRoleRead Found(string role) => new(ApplicationRoleReadStatus.Found, role);
    public static ApplicationRoleRead Missing() => new(ApplicationRoleReadStatus.Missing, null);
    public static ApplicationRoleRead Unavailable() => new(ApplicationRoleReadStatus.Unavailable, null);
}

// The stored role is public."Users".Role for the validated subject.
// A production reader must run only in a session whose database role is
// authenticated and whose auth.uid() is that subject. users_select allows
// UserID = auth.uid(), so reading one's own role does not require is_admin().
// ApplicationDbContext uses the postgres connection. That login bypasses
// row-level security. is_trusted_backend() is true only when session_user is
// smartnutrition_trusted and auth.uid() is null. A null auth.uid() alone is
// not trusted. This lookup must not use the owner ApplicationDbContext.
public interface IApplicationRoleReader
{
    Task<ApplicationRoleRead> ReadAsync(Guid userId, CancellationToken cancellationToken);
}

public enum ApplicationRoleResolutionStatus
{
    Resolved,
    Unauthenticated,
    MissingUser,
    UnknownRole,
    Unavailable
}

public sealed class ApplicationRoleResolution
{
    private ApplicationRoleResolution(
        ApplicationRoleResolutionStatus status,
        Guid? userId,
        string? role,
        ClaimsPrincipal? principal)
    {
        Status = status;
        UserId = userId;
        Role = role;
        Principal = principal;
    }

    public ApplicationRoleResolutionStatus Status { get; }
    public Guid? UserId { get; }
    public string? Role { get; }
    public ClaimsPrincipal? Principal { get; }
    public bool Succeeded => Status == ApplicationRoleResolutionStatus.Resolved;

    public static ApplicationRoleResolution Resolved(Guid userId, string role, ClaimsPrincipal principal) =>
        new(ApplicationRoleResolutionStatus.Resolved, userId, role, principal);

    public static ApplicationRoleResolution Unauthenticated() =>
        new(ApplicationRoleResolutionStatus.Unauthenticated, null, null, null);

    public static ApplicationRoleResolution MissingUser(Guid? userId = null) =>
        new(ApplicationRoleResolutionStatus.MissingUser, userId, null, null);

    public static ApplicationRoleResolution UnknownRole(Guid userId) =>
        new(ApplicationRoleResolutionStatus.UnknownRole, userId, null, null);

    public static ApplicationRoleResolution Unavailable(Guid userId) =>
        new(ApplicationRoleResolutionStatus.Unavailable, userId, null, null);
}

public static class ApplicationRoleResolver
{
    public const string SourceClaimType = "smartnutrition-role-source";
    public const string SourceClaimValue = "database";

    public static bool TryGetUserId(ClaimsPrincipal principal, out Guid userId)
    {
        userId = default;
        if (principal.Identity is not ClaimsIdentity identity
            || !identity.IsAuthenticated
            || !string.Equals(
                identity.AuthenticationType,
                SupabaseAccessTokenValidator.AuthenticationType,
                StringComparison.Ordinal))
        {
            return false;
        }

        var subject = identity.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? identity.FindFirst("sub")?.Value;
        return Guid.TryParse(subject, out userId);
    }

    public static ApplicationRoleResolution Resolve(ClaimsPrincipal principal, ApplicationRoleRead read)
    {
        if (!TryGetUserId(principal, out var userId))
        {
            return ApplicationRoleResolution.Unauthenticated();
        }

        if (read.Status == ApplicationRoleReadStatus.Unavailable)
        {
            return ApplicationRoleResolution.Unavailable(userId);
        }

        if (read.Status == ApplicationRoleReadStatus.Missing || string.IsNullOrEmpty(read.Role))
        {
            return ApplicationRoleResolution.MissingUser(userId);
        }

        if (!DomainRules.Roles.All.Contains(read.Role, StringComparer.Ordinal))
        {
            return ApplicationRoleResolution.UnknownRole(userId);
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")),
                new Claim("sub", userId.ToString("D")),
                new Claim(ClaimTypes.Role, read.Role),
                new Claim(SourceClaimType, SourceClaimValue)
            ],
            SupabaseAccessTokenValidator.AuthenticationType,
            ClaimTypes.NameIdentifier,
            ClaimTypes.Role);
        return ApplicationRoleResolution.Resolved(userId, read.Role, new ClaimsPrincipal(identity));
    }
}

public sealed class KnownApplicationUserRequirement : IAuthorizationRequirement;

public sealed class KnownApplicationUserHandler : AuthorizationHandler<KnownApplicationUserRequirement>
{
    private readonly IApplicationRoleReader _roles;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public KnownApplicationUserHandler(
        IApplicationRoleReader roles,
        IHttpContextAccessor httpContextAccessor)
    {
        _roles = roles;
        _httpContextAccessor = httpContextAccessor;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        KnownApplicationUserRequirement requirement)
    {
        if (!ApplicationRoleResolver.TryGetUserId(context.User, out var userId))
        {
            return;
        }

        if (HasDatabaseRole(context.User))
        {
            context.Succeed(requirement);
            return;
        }

        var read = await _roles.ReadAsync(userId, CancellationToken.None).ConfigureAwait(false);
        var resolution = ApplicationRoleResolver.Resolve(context.User, read);
        if (!resolution.Succeeded || resolution.Principal is null)
        {
            return;
        }

        if (_httpContextAccessor.HttpContext is not null)
        {
            _httpContextAccessor.HttpContext.User = resolution.Principal;
        }

        context.Succeed(requirement);
    }

    public static bool HasDatabaseRole(ClaimsPrincipal principal)
    {
        var role = principal.FindFirst(ClaimTypes.Role)?.Value;
        var source = principal.FindFirst(ApplicationRoleResolver.SourceClaimType)?.Value;
        return string.Equals(source, ApplicationRoleResolver.SourceClaimValue, StringComparison.Ordinal)
            && role is not null
            && DomainRules.Roles.All.Contains(role, StringComparer.Ordinal);
    }
}

// No user-scoped session is registered. Role lookup stays unavailable until
// that session exists, so a request cannot fall back to the owner connection.
public sealed class UnconfiguredApplicationRoleReader : IApplicationRoleReader
{
    public Task<ApplicationRoleRead> ReadAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult(ApplicationRoleRead.Unavailable());
}

// Reads the caller's own Users row through the restricted, RLS-enforced session.
public sealed class UserScopedApplicationRoleReader : IApplicationRoleReader
{
    private readonly IUserDatabase _database;

    public UserScopedApplicationRoleReader(IUserDatabase database)
    {
        _database = database;
    }

    public async Task<ApplicationRoleRead> ReadAsync(Guid userId, CancellationToken cancellationToken)
    {
        string? role = null;
        try
        {
            await using var scope = await _database.BeginAsync(userId, cancellationToken).ConfigureAwait(false);
            role = await scope.Db.Users
                .Where(user => user.UserID == userId)
                .Select(user => user.Role)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            var fingerprint = DeletionSubjectFingerprint.For(userId);
            var statuses = await scope.Db.AccountDeletionRequests
                .Where(request => request.SubjectFingerprint == fingerprint)
                .Select(request => request.Status)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
            if (role is null)
            {
                return ApplicationRoleRead.Missing();
            }

            var blocked = statuses.Any(status => !DeletedAccountAccess.AllowsProtectedData(true, status));
            return blocked ? ApplicationRoleRead.Missing() : ApplicationRoleRead.Found(role);
        }
        catch (UserDatabaseUnavailableException)
        {
            return ApplicationRoleRead.Unavailable();
        }
        catch (Exception exception) when (SqlState(exception) == "42703")
        {
            return role is null ? ApplicationRoleRead.Missing() : ApplicationRoleRead.Found(role);
        }
    }

    private static string? SqlState(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var state = current.GetType().GetProperty("SqlState")?.GetValue(current) as string;
            if (!string.IsNullOrEmpty(state))
            {
                return state;
            }
        }

        return null;
    }
}

public static class ApplicationRoleAuthorizationExtensions
{
    public static void AddApplicationRoleAuthorization(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IApplicationRoleReader>(provider =>
            provider.GetService<IUserDatabase>() is { IsConfigured: true } database
                ? new UserScopedApplicationRoleReader(database)
                : new UnconfiguredApplicationRoleReader());
        services.AddSingleton<IAuthorizationHandler, KnownApplicationUserHandler>();
        services.AddAuthorization(options =>
        {
            options.AddPolicy(ApplicationPolicies.KnownUser, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.AddRequirements(new KnownApplicationUserRequirement());
            });
        });
    }
}
