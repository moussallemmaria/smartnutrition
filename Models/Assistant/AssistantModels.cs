using System.ComponentModel.DataAnnotations;

namespace SmartNutrition.Models.Assistant;

public sealed class AssistantAccessResponse
{
    public required string PlanCode { get; init; }
    public required bool IsPremium { get; init; }
    public required bool CanAsk { get; init; }
    public required bool IsUnlimited { get; init; }
    public int? UsageLimit { get; init; }
    public required int UsedCount { get; init; }
    public int? Remaining { get; init; }
    public required bool ProviderConfigured { get; init; }
    public string? Message { get; init; }
}

public sealed class AssistantConversationSummary
{
    public required Guid ConversationId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required int MessageCount { get; init; }
    public string? Preview { get; init; }
}

public sealed class AssistantMessageResponse
{
    public required Guid MessageId { get; init; }
    public required string Sender { get; init; }
    public required string Outcome { get; init; }
    public required string Body { get; init; }
    public required DateTime CreatedAt { get; init; }
}

public sealed class AssistantConversationResponse
{
    public required Guid ConversationId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required IReadOnlyList<AssistantMessageResponse> Messages { get; init; }
    public required AssistantAccessResponse Access { get; init; }
}

public sealed class AssistantAskResponse
{
    public required Guid ConversationId { get; init; }
    public required AssistantMessageResponse UserMessage { get; init; }
    public required AssistantMessageResponse AssistantMessage { get; init; }
    public required AssistantAccessResponse Access { get; init; }
    public bool ProviderIsLive { get; init; }
}

public sealed class CreateAssistantConversationRequest
{
    // Reserved for future titled threads. Empty body is allowed.
}

public sealed class AskAssistantRequest
{
    public Guid? ConversationId { get; init; }

    [Required]
    [MaxLength(2000)]
    public string Body { get; init; } = string.Empty;
}
