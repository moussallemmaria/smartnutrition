namespace SmartNutrition.Deletion;

// Dispositions for FR-004. Calendar wait is DeletionPolicy.WaitingDays (30; team-approved).
public enum RetentionDisposition
{
    Delete,
    Anonymize,
    RetainRestricted,
    ReconcileOnRestore,
    RequiresApproval
}

public sealed record RetentionRule(string Category, RetentionDisposition Disposition);

// The shared host uses Production. Tests may pass an explicit Isolated policy.
public sealed class RetentionPolicy
{
    private readonly Dictionary<string, RetentionDisposition> _rules;

    private RetentionPolicy(IEnumerable<RetentionRule> rules, bool allowAnonymization)
    {
        _rules = rules.ToDictionary(rule => rule.Category, rule => rule.Disposition, StringComparer.Ordinal);
        AllowAnonymization = allowAnonymization;
    }

    // True when UserID may be cleared on medical, billing, and care rows.
    public bool AllowAnonymization { get; }

    // Older name kept for existing call sites and tests.
    public bool AllowIsolatedAnonymization => AllowAnonymization;

    public bool BlocksActivation =>
        _rules.Values.Any(disposition => disposition == RetentionDisposition.RequiresApproval);

    public RetentionDisposition For(string category) =>
        _rules.TryGetValue(category, out var disposition)
            ? disposition
            : RetentionDisposition.RequiresApproval;

    // Eligible personal data is deleted. Medical, billing, and care rows stay but
    // lose the user link. Backups are reconciled after restore, not deleted here.
    public static RetentionPolicy Production { get; } = new(
        [
            new("Profile", RetentionDisposition.Delete),
            new("Nutrition plans and tracking", RetentionDisposition.Delete),
            new("Photos", RetentionDisposition.Delete),
            new("Notifications", RetentionDisposition.Delete),
            new("Account", RetentionDisposition.Delete),
            new("Auth", RetentionDisposition.Delete),
            new("Audit", RetentionDisposition.RetainRestricted),
            new("Medical conditions", RetentionDisposition.Anonymize),
            new("Billing", RetentionDisposition.Anonymize),
            new("Care relationships", RetentionDisposition.Anonymize),
            new("Backups", RetentionDisposition.ReconcileOnRestore)
        ],
        allowAnonymization: true);

    // Every held category is explicit. Use only in isolated tests.
    public static RetentionPolicy Isolated(
        RetentionDisposition medical,
        RetentionDisposition billing,
        RetentionDisposition clinic) =>
        new(
            [
                new("Profile", RetentionDisposition.Delete),
                new("Nutrition plans and tracking", RetentionDisposition.Delete),
                new("Photos", RetentionDisposition.Delete),
                new("Notifications", RetentionDisposition.Delete),
                new("Account", RetentionDisposition.Delete),
                new("Auth", RetentionDisposition.Delete),
                new("Audit", RetentionDisposition.RetainRestricted),
                new("Medical conditions", medical),
                new("Billing", billing),
                new("Care relationships", clinic),
                new("Backups", RetentionDisposition.ReconcileOnRestore)
            ],
            allowAnonymization: true);
}

public static class DeletionRetention
{
    public static RetentionPolicy Production => RetentionPolicy.Production;

    public static RetentionPolicy Isolated(
        RetentionDisposition medical,
        RetentionDisposition billing,
        RetentionDisposition clinic) =>
        RetentionPolicy.Isolated(medical, billing, clinic);
}
