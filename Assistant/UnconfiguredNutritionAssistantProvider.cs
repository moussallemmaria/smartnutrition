namespace SmartNutrition.Assistant;

/// <summary>
/// Default provider when no AI API credentials are configured. Never invents
/// a live model answer.
/// </summary>
public sealed class UnconfiguredNutritionAssistantProvider : INutritionAssistantProvider
{
    public bool IsConfigured => false;

    public Task<NutritionAssistantResult> CompleteAsync(
        NutritionAssistantRequest request,
        CancellationToken cancellationToken) =>
        throw new NutritionAssistantUnavailableException(
            "The AI nutrition assistant provider is not configured.");
}

public sealed class NutritionAssistantUnavailableException : Exception
{
    public NutritionAssistantUnavailableException(string message)
        : base(message)
    {
    }

    public NutritionAssistantUnavailableException(
        string message,
        NutritionAssistantUpstreamError upstream)
        : base(message)
    {
        Upstream = upstream;
    }

    /// <summary>Sanitized upstream classification when a provider HTTP call failed.</summary>
    public NutritionAssistantUpstreamError? Upstream { get; }
}
