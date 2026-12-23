namespace SmartNutrition.Assessments;

// FR-006. The consent text the app shows before photos go to an external AI provider. The app sends this
// version with its consent; the server refuses (409) a missing or different version, so the user must have
// seen the current wording. Change it together with consentCopy in src/lib/bodyAssessmentAiUi.js.
public static class BodyAssessmentConsent
{
    public const string CurrentVersion = "fr006-consent-v3";

    public static bool IsCurrent(string? version) =>
        string.Equals(version, CurrentVersion, StringComparison.Ordinal);
}
