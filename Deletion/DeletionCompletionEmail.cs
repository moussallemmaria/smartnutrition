using System.Net;
using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;

namespace SmartNutrition.Deletion;

public sealed class DeletionCompletionEmailOptions
{
    public const string SectionName = "Deletion:CompletionEmail";

    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string? FromAddress { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }

    // Optional controlled mailbox for isolated verification. Never commit a personal address.
    public string? TestRecipientOverride { get; set; }
}

public interface IDeletionRecipientLookup
{
    Task<string?> FindEmailAsync(Guid? userId, CancellationToken cancellationToken);
}

public sealed class NullDeletionRecipientLookup : IDeletionRecipientLookup
{
    public Task<string?> FindEmailAsync(Guid? userId, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(null);
}

// Owner connection. Used only by the permanent-processing worker before personal data is wiped.
public sealed class PostgresDeletionRecipientLookup : IDeletionRecipientLookup
{
    private readonly ApplicationDbContext _database;

    public PostgresDeletionRecipientLookup(ApplicationDbContext database)
    {
        _database = database;
    }

    public async Task<string?> FindEmailAsync(Guid? userId, CancellationToken cancellationToken)
    {
        if (userId is null)
        {
            return null;
        }

        return await _database.Users.AsNoTracking()
            .Where(user => user.UserID == userId)
            .Select(user => user.Email)
            .SingleOrDefaultAsync(cancellationToken);
    }
}

public interface IDeletionCompletionMailer
{
    // recipientEmail is captured before personal-data wipe. False means not sent; processing still completes.
    Task<bool> TrySendAsync(Guid deletionRequestId, string? recipientEmail, CancellationToken cancellationToken);
}

public sealed class UnconfiguredDeletionCompletionMailer : IDeletionCompletionMailer
{
    private readonly ILogger<UnconfiguredDeletionCompletionMailer> _logger;

    public UnconfiguredDeletionCompletionMailer(ILogger<UnconfiguredDeletionCompletionMailer> logger)
    {
        _logger = logger;
    }

    public Task<bool> TrySendAsync(
        Guid deletionRequestId,
        string? recipientEmail,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Deletion completion email was not sent for request {DeletionRequestId} because no email provider is configured.",
            deletionRequestId);
        return Task.FromResult(false);
    }
}

// SMTP completion notice. Activated only when Deletion:CompletionEmail:SmtpHost is set in secrets/env.
public sealed class SmtpDeletionCompletionMailer : IDeletionCompletionMailer
{
    private readonly DeletionCompletionEmailOptions _options;
    private readonly ILogger<SmtpDeletionCompletionMailer> _logger;

    public SmtpDeletionCompletionMailer(
        IOptions<DeletionCompletionEmailOptions> options,
        ILogger<SmtpDeletionCompletionMailer> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task<bool> TrySendAsync(
        Guid deletionRequestId,
        string? recipientEmail,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.SmtpHost)
            || string.IsNullOrWhiteSpace(_options.FromAddress))
        {
            _logger.LogWarning(
                "Deletion completion email skipped for {DeletionRequestId}: SMTP host or from-address is missing.",
                deletionRequestId);
            return false;
        }

        var to = FirstNonEmpty(_options.TestRecipientOverride, recipientEmail);
        if (string.IsNullOrWhiteSpace(to))
        {
            _logger.LogWarning(
                "Deletion completion email skipped for {DeletionRequestId}: no recipient was available.",
                deletionRequestId);
            return false;
        }

        try
        {
            using var message = new MailMessage(_options.FromAddress.Trim(), to.Trim())
            {
                Subject = "SmartNutrition account deletion completed",
                Body =
                    "Your SmartNutrition account deletion request has finished processing."
                    + Environment.NewLine
                    + Environment.NewLine
                    + "Request id: "
                    + deletionRequestId.ToString("D")
                    + Environment.NewLine
                    + "If you did not expect this message, contact support."
            };
            using var client = new SmtpClient(_options.SmtpHost.Trim(), _options.SmtpPort)
            {
                EnableSsl = _options.EnableSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network
            };
            if (!string.IsNullOrWhiteSpace(_options.Username))
            {
                client.Credentials = new NetworkCredential(_options.Username, _options.Password ?? string.Empty);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await client.SendMailAsync(message, cancellationToken);
            _logger.LogInformation(
                "Deletion completion email sent for request {DeletionRequestId}.",
                deletionRequestId);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(
                exception,
                "Deletion completion email failed for request {DeletionRequestId}. Processing will still complete.",
                deletionRequestId);
            return false;
        }
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}
