namespace SmartNutrition.Assistant;

/// <summary>
/// FR-058. External nutrition-assistant completion. Implementations must not
/// invent a live model response when credentials are missing.
/// </summary>
public sealed record NutritionAssistantRequest(
    Guid UserId,
    Guid ConversationId,
    string UserMessage,
    IReadOnlyList<NutritionAssistantHistoryItem> History,
    NutritionAssistantUserContext? UserContext = null,
    NutritionAssistantRuntime? Runtime = null);

/// <summary>FR-077 Part 10: the administrator's model and timeout for this request; null members use configuration.</summary>
public sealed record NutritionAssistantRuntime(string? Model, int? TimeoutSeconds);

/// <summary>
/// FR-037 / FR-038 / FR-039. Recorded restrictions the answer must respect. Medical
/// condition names are not sent to the provider; only that a review is pending.
/// </summary>
public sealed record NutritionAssistantUserContext(
    IReadOnlyList<string> Allergies,
    IReadOnlyList<string> DietaryPreferences,
    IReadOnlyList<string> Dislikes,
    bool RequiresDietitianReview)
{
    public string ToPromptText()
    {
        var lines = new List<string>();
        if (Allergies.Count > 0)
        {
            lines.Add($"The user is allergic to: {string.Join(", ", Allergies)}. Never suggest foods, recipes, or dishes containing these, and point out when a food they mention may contain them.");
        }

        if (DietaryPreferences.Count > 0)
        {
            lines.Add($"The user follows: {string.Join(", ", DietaryPreferences)}. Keep suggestions consistent with this.");
        }

        if (Dislikes.Count > 0)
        {
            lines.Add($"The user dislikes: {string.Join(", ", Dislikes)}. Do not suggest these.");
        }

        if (RequiresDietitianReview)
        {
            lines.Add("The user has a recorded medical condition awaiting dietitian review. Give general information only and recommend consulting their dietitian before changing their diet.");
        }

        return string.Join(" ", lines);
    }
}

public sealed record NutritionAssistantHistoryItem(
    string Sender,
    string Body);

public sealed record NutritionAssistantResult(
    string Body,
    bool IsLiveProvider,
    string? ProviderName);

public interface INutritionAssistantProvider
{
    bool IsConfigured { get; }

    Task<NutritionAssistantResult> CompleteAsync(
        NutritionAssistantRequest request,
        CancellationToken cancellationToken);
}
