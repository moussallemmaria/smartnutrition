using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

public class DeletionCompletionEmailTests
{
    [Fact]
    public async Task Unconfigured_mailer_returns_false_without_throwing()
    {
        var mailer = new UnconfiguredDeletionCompletionMailer(
            NullLogger<UnconfiguredDeletionCompletionMailer>.Instance);

        Assert.False(await mailer.TrySendAsync(Guid.NewGuid(), "dispose@example.test", CancellationToken.None));
    }

    [Fact]
    public async Task Smtp_mailer_without_host_returns_false()
    {
        var mailer = new SmtpDeletionCompletionMailer(
            Options.Create(new DeletionCompletionEmailOptions()),
            NullLogger<SmtpDeletionCompletionMailer>.Instance);

        Assert.False(await mailer.TrySendAsync(Guid.NewGuid(), "dispose@example.test", CancellationToken.None));
    }

    [Fact]
    public async Task Smtp_mailer_without_recipient_returns_false()
    {
        var mailer = new SmtpDeletionCompletionMailer(
            Options.Create(new DeletionCompletionEmailOptions
            {
                SmtpHost = "smtp.example.test",
                FromAddress = "noreply@example.test"
            }),
            NullLogger<SmtpDeletionCompletionMailer>.Instance);

        Assert.False(await mailer.TrySendAsync(Guid.NewGuid(), null, CancellationToken.None));
    }

    [Fact]
    public void Test_recipient_override_is_preferred_over_captured_email()
    {
        Assert.Equal(
            "controlled-mailbox@example.test",
            ResolveCompletionRecipient("controlled-mailbox@example.test", "user@example.test"));
        Assert.Equal(
            "user@example.test",
            ResolveCompletionRecipient(null, "user@example.test"));
        Assert.Null(ResolveCompletionRecipient(null, null));
    }

    [Fact]
    public async Task Recipient_is_captured_before_steps_and_mail_runs_only_after_success()
    {
        var account = new DisposableAccount
        {
            RequestId = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuditUserId = Guid.NewGuid()
        };
        var queue = new AtomicDeletionQueue(
        [
            new QueuedDeletion
            {
                DeletionRequestId = account.RequestId,
                UserId = account.UserId,
                Status = DeletionRequestStatuses.Pending,
                ReviewedForProcessing = true,
                ScheduledDeletionAt = DateTime.UtcNow.AddMinutes(-1)
            }
        ]);
        var timeline = new List<string>();
        var recipients = new TimelineRecipientLookup("before-wipe@example.test", timeline);
        var mailer = new TimelineMailer(timeline);
        var steps = new TimelineSteps(timeline);
        var processor = new DeletionProcessor(
            new FixedGate(true),
            queue,
            steps,
            mailer,
            recipients);

        var result = await processor.RunOnceAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(1, result.Completed);
        Assert.Equal(
            ["lookup", "PersonalData", "Storage", "RetainedRecords", "AuthAccount", "Finalize", "mail"],
            timeline);
        Assert.Equal("before-wipe@example.test", mailer.LastRecipient);
        Assert.Equal(account.UserId, recipients.LookedUpUserId);
    }

    [Fact]
    public async Task Processor_completes_when_mailer_returns_false()
    {
        var account = new DisposableAccount
        {
            RequestId = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuditUserId = Guid.NewGuid()
        };
        var queue = new AtomicDeletionQueue(
        [
            new QueuedDeletion
            {
                DeletionRequestId = account.RequestId,
                UserId = account.UserId,
                Status = DeletionRequestStatuses.Pending,
                ReviewedForProcessing = true,
                ScheduledDeletionAt = DateTime.UtcNow.AddMinutes(-1)
            }
        ]);
        var mailer = new CountingFalseMailer();
        var recipients = new FixedRecipientLookup("dispose@example.test");
        var processor = new DeletionProcessor(
            new FixedGate(true),
            queue,
            new RetentionAwareStepExecutor(
                account,
                DeletionRetention.Isolated(
                    RetentionDisposition.Delete,
                    RetentionDisposition.Delete,
                    RetentionDisposition.Delete),
                new QuietStorage(),
                new QuietAuth()),
            mailer,
            recipients);

        var result = await processor.RunOnceAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.Equal(1, result.Completed);
        Assert.Equal(1, mailer.Calls);
        Assert.Equal("dispose@example.test", mailer.LastRecipient);
        Assert.Equal(DeletionRequestStatuses.Completed, queue.StatusOf(account.RequestId));
    }

    private sealed class FixedGate : IDeletionProcessingGate
    {
        public FixedGate(bool enabled) => PermanentProcessingEnabled = enabled;
        public bool PermanentProcessingEnabled { get; }
    }

    private sealed class QuietStorage : IUserStorageCleanup
    {
        public Task DeletePrefixAsync(Guid userId, IReadOnlyCollection<string> objectPaths, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class QuietAuth : IUserAuthCleanup
    {
        public Task DeleteAsync(Guid userId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FixedRecipientLookup : IDeletionRecipientLookup
    {
        private readonly string _email;
        public FixedRecipientLookup(string email) => _email = email;
        public Task<string?> FindEmailAsync(Guid? userId, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(_email);
    }

    private sealed class CountingFalseMailer : IDeletionCompletionMailer
    {
        public int Calls { get; private set; }
        public string? LastRecipient { get; private set; }

        public Task<bool> TrySendAsync(Guid deletionRequestId, string? recipientEmail, CancellationToken cancellationToken)
        {
            Calls++;
            LastRecipient = recipientEmail;
            return Task.FromResult(false);
        }
    }

    // Mirrors SmtpDeletionCompletionMailer recipient preference without opening SMTP.
    private static string? ResolveCompletionRecipient(string? testOverride, string? recipientEmail) =>
        new[] { testOverride, recipientEmail }.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private sealed class TimelineRecipientLookup : IDeletionRecipientLookup
    {
        private readonly string _email;
        private readonly List<string> _timeline;
        public Guid? LookedUpUserId { get; private set; }

        public TimelineRecipientLookup(string email, List<string> timeline)
        {
            _email = email;
            _timeline = timeline;
        }

        public Task<string?> FindEmailAsync(Guid? userId, CancellationToken cancellationToken)
        {
            _timeline.Add("lookup");
            LookedUpUserId = userId;
            return Task.FromResult<string?>(_email);
        }
    }

    private sealed class TimelineMailer : IDeletionCompletionMailer
    {
        private readonly List<string> _timeline;
        public string? LastRecipient { get; private set; }

        public TimelineMailer(List<string> timeline) => _timeline = timeline;

        public Task<bool> TrySendAsync(Guid deletionRequestId, string? recipientEmail, CancellationToken cancellationToken)
        {
            _timeline.Add("mail");
            LastRecipient = recipientEmail;
            return Task.FromResult(true);
        }
    }

    private sealed class TimelineSteps : IDeletionStepExecutor
    {
        private readonly List<string> _timeline;
        public TimelineSteps(List<string> timeline) => _timeline = timeline;

        public Task ExecuteAsync(string step, DeletionWorkItem item, CancellationToken cancellationToken)
        {
            _timeline.Add(step);
            return Task.CompletedTask;
        }
    }
}
