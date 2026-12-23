using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Data;

namespace SmartNutrition.Auth;

/// <summary>
/// FR-077 Part 6C1 (BR-108): the one endpoint a suspended account may still call, its own account status, so the app
/// can show the suspension. Nothing else may carry this marker (a test enforces it).
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class AllowSuspendedAccountAttribute : Attribute;

public enum AccountStatusReadStatus
{
    Active,
    Suspended,
    /// <summary>No Users row for the validated subject. Existing behaviour decides (sign-up, KnownUser policy).</summary>
    Missing,
    /// <summary>The database has no suspension columns yet, so no account can be suspended there.</summary>
    NotInstalled,
    Unavailable
}

public readonly record struct AccountStatusRead(AccountStatusReadStatus Status, DateTime? SuspendedAt = null);

/// <summary>Reads the caller's current account status. Never cached: one database read per call.</summary>
public interface IAccountStatusReader
{
    Task<AccountStatusRead> ReadAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>
/// Reads the caller's own Users row through the restricted, RLS-enforced session (users_select allows the own row,
/// including a suspended one). Any failure is Unavailable, so protected requests fail closed.
/// </summary>
public sealed class UserScopedAccountStatusReader : IAccountStatusReader
{
    private const string UndefinedColumn = "42703";
    private readonly IUserDatabase _database;

    public UserScopedAccountStatusReader(IUserDatabase database) => _database = database;

    public async Task<AccountStatusRead> ReadAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!_database.IsConfigured)
        {
            return new AccountStatusRead(AccountStatusReadStatus.Unavailable);
        }

        try
        {
            await using var scope = await _database.BeginAsync(userId, cancellationToken).ConfigureAwait(false);
            var row = await scope.Db.Users
                .AsNoTracking()
                .Where(user => user.UserID == userId)
                .Select(user => new { user.AccountStatus, user.SuspendedAt })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            await scope.CommitAsync(cancellationToken).ConfigureAwait(false);
            return row switch
            {
                null => new AccountStatusRead(AccountStatusReadStatus.Missing),
                { AccountStatus: DomainRules.AccountStatuses.Active } => new AccountStatusRead(AccountStatusReadStatus.Active),
                { AccountStatus: DomainRules.AccountStatuses.Suspended } => new AccountStatusRead(
                    AccountStatusReadStatus.Suspended,
                    row.SuspendedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null),
                // Unknown values cannot be stored (CK_Users_AccountStatus); if one appears, refuse.
                _ => new AccountStatusRead(AccountStatusReadStatus.Unavailable),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (SqlState(exception) == UndefinedColumn)
        {
            return new AccountStatusRead(AccountStatusReadStatus.NotInstalled);
        }
        catch (Exception)
        {
            return new AccountStatusRead(AccountStatusReadStatus.Unavailable);
        }
    }

    private static string? SqlState(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres.SqlState;
            }
        }

        return null;
    }
}

/// <summary>
/// FR-077 Part 6C1: refuses every protected request of a suspended account. Runs after authentication and before
/// authorization. It acts only when the request carries a validated access token (identity from the token's subject
/// alone) and the matched endpoint requires authorization; anonymous and public endpoints, and requests without a
/// valid token, keep their existing behaviour. The status is read from the database on every such request.
/// </summary>
public sealed class SuspendedAccountEnforcementMiddleware
{
    public const string SuspendedTitle = "This account is suspended.";
    public const string SuspendedCode = "account_suspended";
    public const string UnavailableTitle = "Your account status could not be checked. Try again.";
    public const string UnavailableCode = "account_status_unavailable";
    private const int RetryAfterSeconds = 5;

    private readonly RequestDelegate _next;

    public SuspendedAccountEnforcementMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, IAccountStatusReader reader)
    {
        if (!RequiresCheck(context, out var userId))
        {
            await _next(context);
            return;
        }

        var read = await reader.ReadAsync(userId, context.RequestAborted);
        switch (read.Status)
        {
            case AccountStatusReadStatus.Active:
            case AccountStatusReadStatus.Missing:
            case AccountStatusReadStatus.NotInstalled:
                await _next(context);
                return;
            case AccountStatusReadStatus.Suspended:
                await WriteProblemAsync(context, StatusCodes.Status403Forbidden, SuspendedTitle, SuspendedCode);
                return;
            default:
                context.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await WriteProblemAsync(context, StatusCodes.Status503ServiceUnavailable, UnavailableTitle, UnavailableCode);
                return;
        }
    }

    internal static bool RequiresCheck(HttpContext context, out Guid userId)
    {
        userId = default;
        var endpoint = context.GetEndpoint();
        if (endpoint is null
            || endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
            || endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Count == 0
            || endpoint.Metadata.GetMetadata<AllowSuspendedAccountAttribute>() is not null)
        {
            return false;
        }

        return ApplicationRoleResolver.TryGetUserId(context.User, out userId) && userId != Guid.Empty;
    }

    private static Task WriteProblemAsync(HttpContext context, int status, string title, string code)
    {
        context.Response.StatusCode = status;
        context.Response.Headers.CacheControl = "no-store";
        var problem = new ProblemDetails { Status = status, Title = title };
        problem.Extensions["code"] = code;
        return context.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json", context.RequestAborted);
    }
}

public static class SuspendedAccountEnforcementExtensions
{
    public static IServiceCollection AddSuspendedAccountEnforcement(this IServiceCollection services) =>
        services.AddSingleton<IAccountStatusReader>(provider => new UserScopedAccountStatusReader(provider.GetRequiredService<IUserDatabase>()));

    public static IApplicationBuilder UseSuspendedAccountEnforcement(this IApplicationBuilder app) =>
        app.UseMiddleware<SuspendedAccountEnforcementMiddleware>();
}
