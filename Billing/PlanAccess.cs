using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

namespace SmartNutrition.Billing;

/// <summary>One feature's rule for the user's plan, from public."PlanEntitlements".</summary>
public sealed record FeatureAccess(string FeatureCode, string AccessMode, int? UsageLimit)
{
    public bool IsAvailable => !string.Equals(AccessMode, DomainRules.AccessModes.Unavailable, StringComparison.Ordinal);
}

/// <summary>
/// FR-018 to FR-026. What the user's plan allows. A user without a current active
/// subscription is on the Free plan. The rules live in public."PlanEntitlements",
/// so changing a limit there changes the app's behavior without a code change.
/// </summary>
public sealed class PlanAccess
{
    private readonly IReadOnlyDictionary<string, FeatureAccess> _features;

    private PlanAccess(Guid planId, string planCode, IReadOnlyDictionary<string, FeatureAccess> features)
    {
        PlanId = planId;
        PlanCode = planCode;
        _features = features;
    }

    public Guid PlanId { get; }
    public string PlanCode { get; }
    public bool IsPremium => PlanId == DomainRules.Plans.Premium;
    public IReadOnlyCollection<FeatureAccess> Features => _features.Values.ToList();

    /// <summary>The feature's rule, or Unavailable when the plan does not list it.</summary>
    public FeatureAccess For(string featureCode) =>
        _features.TryGetValue(featureCode, out var access)
            ? access
            : new FeatureAccess(featureCode, DomainRules.AccessModes.Unavailable, null);

    public bool Allows(string featureCode) => For(featureCode).IsAvailable;

    /// <summary>
    /// Loads the plan covering <paramref name="today"/>. Reads only the caller's own
    /// subscription rows; row-level security limits the query to them as well.
    /// </summary>
    public static async Task<PlanAccess> LoadAsync(
        ApplicationDbContext db,
        Guid userId,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var subscribedPlan = await db.Subscriptions.AsNoTracking()
            .Where(subscription => subscription.UserID == userId
                && subscription.Status == "Active"
                && subscription.StartDate <= today
                && subscription.EndDate >= today)
            .OrderBy(subscription => subscription.SubscriptionPlanID == DomainRules.Plans.Premium ? 0 : 1)
            .ThenBy(subscription => subscription.SubscriptionID)
            .Select(subscription => (Guid?)subscription.SubscriptionPlanID)
            .FirstOrDefaultAsync(cancellationToken);
        var planId = subscribedPlan ?? DomainRules.Plans.Free;

        var planCode = await db.SubscriptionPlans.AsNoTracking()
            .Where(plan => plan.SubscriptionPlanID == planId)
            .Select(plan => plan.Code)
            .SingleOrDefaultAsync(cancellationToken) ?? "Free";

        var features = await db.PlanEntitlements.AsNoTracking()
            .Where(entitlement => entitlement.SubscriptionPlanID == planId)
            .Select(entitlement => new FeatureAccess(entitlement.FeatureCode, entitlement.AccessMode, entitlement.UsageLimit))
            .ToListAsync(cancellationToken);

        return new PlanAccess(planId, planCode, features.ToDictionary(feature => feature.FeatureCode, StringComparer.Ordinal));
    }
}
