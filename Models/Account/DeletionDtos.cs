namespace SmartNutrition.Models.Account;

public sealed class DeletionResponse
{
    public required Guid DeletionRequestId { get; init; }
    public required DateTime RequestedAt { get; init; }
    public required string Status { get; init; }
    public DateTime? ScheduledDeletionAt { get; init; }
    public DateTime? CancelledAt { get; init; }
    public bool AlreadyRequested { get; init; }
}

public sealed class DeletionStatusResponse
{
    public DeletionResponse? Active { get; init; }
}
