namespace SmartNutrition.Billing;

/// <summary>
/// Development-only Premium entitlement override. Defaults keep the feature disabled.
/// Configure via User Secrets — never commit real test account emails or user IDs.
/// </summary>
public sealed class DevelopmentPremiumOptions
{
    public const string SectionName = "DevelopmentPremium";

    /// <summary>When false (default), the override never activates.</summary>
    public bool Enabled { get; set; }

    /// <summary>Exact user IDs (GUID strings) allowed to receive Development Premium.</summary>
    public List<string> AllowedUserIds { get; set; } = [];

    /// <summary>Exact emails allowed (case-insensitive). Matched against public."Users"."Email".</summary>
    public List<string> AllowedEmails { get; set; } = [];
}
