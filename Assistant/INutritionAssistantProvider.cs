namespace SmartNutrition.Assistant;

/// <summary>
/// FR-059. External nutrition-assistant completion. Implementations must not
/// invent a live model response when credentials are missing.
/// </summary>
public sealed record NutritionAssistantRequest(
    Guid UserId,
    Guid ConversationId,
    string UserMessage,
    IReadOnlyList<NutritionAssistantHistoryItem> History);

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
