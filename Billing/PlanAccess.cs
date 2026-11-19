using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using SmartNutrition.Data;

namespace SmartNutrition.Billing;

/// <summary>One feature's rule for the user's plan, from public."PlanEntitlements".</summary>
public sealed record FeatureAccess(string FeatureCode, string AccessMode, int? UsageLimit)
{
    public bool IsAvailable => !string.Equals(AccessMode, DomainRules.AccessModes.Unavailable, StringComparison.Ordinal);
}

/// <summary>
/// FR-018 to FR-027. What the user's plan allows. A user without a current active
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
    public static Task<PlanAccess> LoadAsync(
        ApplicationDbContext db,
        Guid userId,
        DateOnly today,
        CancellationToken cancellationToken) =>
        LoadAsync(db, userId, today, cancellationToken, developmentPremium: null);

    /// <summary>
    /// Loads the plan covering <paramref name="today"/>, optionally applying a
    /// Development-only Premium allowlist override (never creates subscriptions).
    /// </summary>
    public static async Task<PlanAccess> LoadAsync(
        ApplicationDbContext db,
        Guid userId,
        DateOnly today,
        CancellationToken cancellationToken,
        DevelopmentPremiumGate? developmentPremium)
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

        // Real Premium subscription always wins; Development override only lifts Free users.
        if (planId != DomainRules.Plans.Premium
            && await TryResolveDevelopmentPremiumAsync(db, userId, developmentPremium, cancellationToken))
        {
            planId = DomainRules.Plans.Premium;
        }

        var planCode = await db.SubscriptionPlans.AsNoTracking()
            .Where(plan => plan.SubscriptionPlanID == planId)
            .Select(plan => plan.Code)
            .SingleOrDefaultAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(planCode)
            || (planId == DomainRules.Plans.Premium
                && !await db.PlanEntitlements.AsNoTracking()
                    .AnyAsync(entitlement => entitlement.SubscriptionPlanID == planId, cancellationToken)))
        {
            // Fail closed: missing Premium plan/entitlements → Free rather than inventing access.
            developmentPremium?.Logger?.LogWarning(
                "PlanAccess: plan {PlanId} or its entitlements were missing; failing closed to Free.",
                planId);
            planId = DomainRules.Plans.Free;
            planCode = await db.SubscriptionPlans.AsNoTracking()
                .Where(plan => plan.SubscriptionPlanID == planId)
                .Select(plan => plan.Code)
                .SingleOrDefaultAsync(cancellationToken) ?? "Free";
        }

        var features = await db.PlanEntitlements.AsNoTracking()
            .Where(entitlement => entitlement.SubscriptionPlanID == planId)
            .Select(entitlement => new FeatureAccess(entitlement.FeatureCode, entitlement.AccessMode, entitlement.UsageLimit))
            .ToListAsync(cancellationToken);

        return new PlanAccess(planId, planCode, features.ToDictionary(feature => feature.FeatureCode, StringComparer.Ordinal));
    }

    /// <summary>
    /// Development + Enabled + allowlisted user ID or email. Never true outside Development.
    /// Does not write to the database.
    /// </summary>
    internal static async Task<bool> TryResolveDevelopmentPremiumAsync(
        ApplicationDbContext db,
        Guid userId,
        DevelopmentPremiumGate? gate,
        CancellationToken cancellationToken)
    {
        if (gate is null)
        {
            return false;
        }

        // Exact environment name only — Staging/Production/etc. never override.
        if (!string.Equals(gate.EnvironmentName, Environments.Development, StringComparison.Ordinal))
        {
            return false;
        }

        var options = gate.Options;
        if (!options.Enabled)
        {
            return false;
        }

        var allowedById = IsAllowlistedUserId(userId, options.AllowedUserIds);
        var allowedByEmail = false;
        if (!allowedById && options.AllowedEmails.Count > 0)
        {
            allowedByEmail = await IsAllowlistedEmailAsync(db, userId, options.AllowedEmails, cancellationToken);
        }

        if (!allowedById && !allowedByEmail)
        {
            return false;
        }

        // Confirm Premium plan + entitlements exist before activating (fail closed otherwise).
        var premiumPlanExists = await db.SubscriptionPlans.AsNoTracking()
            .AnyAsync(plan => plan.SubscriptionPlanID == DomainRules.Plans.Premium, cancellationToken);
        var premiumEntitlementCount = await db.PlanEntitlements.AsNoTracking()
            .CountAsync(entitlement => entitlement.SubscriptionPlanID == DomainRules.Plans.Premium, cancellationToken);

        if (!premiumPlanExists || premiumEntitlementCount == 0)
        {
            gate.Logger?.LogWarning(
                "DevelopmentPremium: allowlisted user matched but Premium plan/entitlements are unavailable; failing closed.");
            return false;
        }

        gate.Logger?.LogInformation(
            "DevelopmentPremium: applying Premium PlanEntitlements for allowlisted user (match={MatchKind}). No subscription row was written.",
            allowedById ? "userId" : "email");
        return true;
    }

    public static bool IsAllowlistedUserId(Guid userId, IEnumerable<string>? allowedUserIds)
    {
        if (allowedUserIds is null)
        {
            return false;
        }

        foreach (var entry in allowedUserIds)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            // Exact GUID identity only (Guid.TryParse accepts standard formats; values must equal userId).
            // Partial strings such as a prefix of the GUID do not parse and never match.
            if (Guid.TryParse(entry.Trim(), out var parsed) && parsed == userId)
            {
                return true;
            }
        }

        return false;
    }

    public static async Task<bool> IsAllowlistedEmailAsync(
        ApplicationDbContext db,
        Guid userId,
        IEnumerable<string> allowedEmails,
        CancellationToken cancellationToken)
    {
        var normalizedAllow = allowedEmails
            .Where(email => !string.IsNullOrWhiteSpace(email))
            .Select(email => email.Trim())
            .ToList();
        if (normalizedAllow.Count == 0)
        {
            return false;
        }

        var email = await db.Users.AsNoTracking()
            .Where(user => user.UserID == userId)
            .Select(user => user.Email)
            .SingleOrDefaultAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        // Exact email match only (case-insensitive). No substring / domain wildcards.
        return normalizedAllow.Any(allowed =>
            string.Equals(allowed, email.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}
