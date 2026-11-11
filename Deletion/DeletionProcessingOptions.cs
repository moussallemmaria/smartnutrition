namespace SmartNutrition.Deletion;

public sealed class DeletionProcessingOptions
{
    public const string SectionName = "Deletion";

    // Stays false until the team approves the policy and explicitly enables processing.
    public bool PermanentProcessingEnabled { get; set; }
}

public sealed class ConfigurationDeletionProcessingGate : IDeletionProcessingGate
{
    private readonly DeletionProcessingOptions _options;

    public ConfigurationDeletionProcessingGate(Microsoft.Extensions.Options.IOptions<DeletionProcessingOptions> options)
    {
        _options = options.Value;
    }

    public bool PermanentProcessingEnabled =>
        DeletionInventory.AllowsPermanentProcessing(_options.PermanentProcessingEnabled);
}

// No email provider is configured. This records that a message was not sent.
// A later provider needs Deletion:CompletionEmail:SmtpHost and a secret that is never committed.
public interface IDeletionCompletionMailer
{
    Task<bool> TrySendAsync(Guid deletionRequestId, CancellationToken cancellationToken);
}

public sealed class UnconfiguredDeletionCompletionMailer : IDeletionCompletionMailer
{
    private readonly ILogger<UnconfiguredDeletionCompletionMailer> _logger;

    public UnconfiguredDeletionCompletionMailer(ILogger<UnconfiguredDeletionCompletionMailer> logger)
    {
        _logger = logger;
    }

    public Task<bool> TrySendAsync(Guid deletionRequestId, CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Deletion completion email was not sent for request {DeletionRequestId} because no email provider is configured.",
            deletionRequestId);
        return Task.FromResult(false);
    }
}

public sealed class DisabledDeletionStepExecutor : IDeletionStepExecutor
{
    public Task ExecuteAsync(string step, DeletionWorkItem item, CancellationToken cancellationToken) =>
        throw new DeletionStepException("permanent_deletion_disabled");
}
