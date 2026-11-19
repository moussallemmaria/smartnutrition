using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Billing;

public sealed class SubscriptionStatusResponse
{
    public required string PlanCode { get; init; }
    public required bool IsPremium { get; init; }
    public required IReadOnlyList<FeatureAccessResponse> Features { get; init; }
}

public sealed class FeatureAccessResponse
{
    public required string FeatureCode { get; init; }
    public required string AccessMode { get; init; }
    public int? UsageLimit { get; init; }
}

/// <summary>
/// FR-018 to FR-026. Reports the caller's plan and what it includes. Reading only:
/// subscriptions are created by an admin until a purchase flow is defined.
/// </summary>
public sealed class SubscriptionService
{
    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;
    private readonly IPlanAccessLoader _planAccess;

    public SubscriptionService(
        IUserDatabase database,
        TimeProvider clock,
        IPlanAccessLoader planAccess)
    {
        _database = database;
        _clock = clock;
        _planAccess = planAccess;
    }

    public async Task<SubscriptionStatusResponse?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var role = await db.Users.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.Role)
            .SingleOrDefaultAsync(cancellationToken);
        if (role is not null && !string.Equals(role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return null;
        }

        var timeZone = await db.UserProfiles.AsNoTracking()
            .Where(item => item.UserID == userId)
            .Select(item => item.TimeZone)
            .SingleOrDefaultAsync(cancellationToken);
        var access = await _planAccess.LoadAsync(db, userId, Today(timeZone), cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var order = DomainRules.Features.All.Select((code, index) => (code, index)).ToDictionary(item => item.code, item => item.index);
        return new SubscriptionStatusResponse
        {
            PlanCode = access.PlanCode,
            IsPremium = access.IsPremium,
            Features = access.Features
                .OrderBy(feature => order.GetValueOrDefault(feature.FeatureCode, int.MaxValue))
                .Select(feature => new FeatureAccessResponse
                {
                    FeatureCode = feature.FeatureCode,
                    AccessMode = feature.AccessMode,
                    UsageLimit = feature.UsageLimit
                })
                .ToList()
        };
    }

    private DateOnly Today(string? timeZoneId)
    {
        var now = _clock.GetUtcNow();
        if (!string.IsNullOrWhiteSpace(timeZoneId))
        {
            try
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
                return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
            }
            catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // Fall back to UTC below.
            }
        }

        return DateOnly.FromDateTime(now.UtcDateTime);
    }
}
