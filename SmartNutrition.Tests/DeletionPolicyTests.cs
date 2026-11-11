using System.IdentityModel.Tokens.Jwt;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

public class DeletionPolicyTests
{
    private static readonly DateTime Requested = new(2026, 10, 31, 17, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Schedule_is_thirty_days_after_the_request()
    {
        var scheduled = DeletionPolicy.ScheduleDeletion(Requested);

        Assert.Equal(Requested.AddDays(30), scheduled);
    }

    [Fact]
    public void Recent_sign_in_is_required()
    {
        var now = DateTimeOffset.Parse("2026-10-31T17:00:00Z");

        Assert.True(DeletionPolicy.IsRecentSignIn(now.AddMinutes(-4), now));
        Assert.False(DeletionPolicy.IsRecentSignIn(now.AddMinutes(-6), now));
        Assert.False(DeletionPolicy.IsRecentSignIn(null, now));
    }

    [Fact]
    public void Issued_at_is_read_from_the_bearer_token()
    {
        var issued = DateTimeOffset.Parse("2026-10-31T17:00:00Z");
        var jwt = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            claims: [new System.Security.Claims.Claim("iat", issued.ToUnixTimeSeconds().ToString())]));

        var read = RecentSignIn.ReadIssuedAt("Bearer " + jwt);

        Assert.Equal(issued.ToUnixTimeSeconds(), read?.ToUnixTimeSeconds());
    }

    [Fact]
    public void Pending_and_legacy_unreviewed_requests_can_be_cancelled()
    {
        Assert.True(DeletionPolicy.CanCancel(DeletionRequestStatuses.Pending));
        Assert.True(DeletionPolicy.CanCancel(DeletionRequestStatuses.Unreviewed));
        Assert.False(DeletionPolicy.CanCancel(DeletionRequestStatuses.Processing));
        Assert.False(DeletionPolicy.CanCancel(DeletionRequestStatuses.Completed));
    }

    [Fact]
    public void Cancelling_a_legacy_request_keeps_it_off_the_deletion_schedule()
    {
        var owner = Guid.NewGuid();
        var someoneElse = Guid.NewGuid();
        var legacy = new AccountDeletionRequest
        {
            DeletionRequestID = Guid.NewGuid(),
            UserID = owner,
            RequestedAt = Requested,
            Status = DeletionRequestStatuses.Unreviewed,
            ScheduledDeletionAt = null,
            ReviewedForProcessing = false
        };
        var other = new AccountDeletionRequest
        {
            DeletionRequestID = Guid.NewGuid(),
            UserID = someoneElse,
            RequestedAt = Requested,
            Status = DeletionRequestStatuses.Unreviewed
        };

        var selected = DeletionPolicy.SelectCancellable([legacy, other], owner);
        Assert.Same(legacy, selected);
        Assert.Null(DeletionPolicy.SelectCancellable([other], owner));

        var cancelledAt = Requested.AddHours(1);
        Assert.True(DeletionPolicy.TryCancel(legacy, cancelledAt));

        Assert.Equal(DeletionRequestStatuses.Cancelled, legacy.Status);
        Assert.Equal(cancelledAt, legacy.CancelledAt);
        Assert.Null(legacy.ScheduledDeletionAt);
        Assert.False(legacy.ReviewedForProcessing);
        Assert.False(DeletionPolicy.IsDueForProcessing(
            legacy.Status, legacy.ReviewedForProcessing, legacy.ScheduledDeletionAt, cancelledAt, true));
        Assert.False(DeletionPolicy.IsActive(legacy.Status));
        Assert.Same(other, DeletionPolicy.SelectCancellable([legacy, other], someoneElse));
    }

    [Fact]
    public void A_request_after_cancellation_starts_a_new_thirty_day_period()
    {
        var requestedAt = Requested.AddDays(1);
        var scheduled = DeletionPolicy.ScheduleDeletion(requestedAt);

        Assert.False(DeletionPolicy.IsActive(DeletionRequestStatuses.Cancelled));
        Assert.Equal(requestedAt.AddDays(30), scheduled);
        Assert.True(DeletionPolicy.IsDueForProcessing(
            DeletionRequestStatuses.Pending, true, scheduled, new DateTimeOffset(scheduled), true));
        Assert.False(DeletionPolicy.IsDueForProcessing(
            DeletionRequestStatuses.Unreviewed, false, null, new DateTimeOffset(scheduled), true));
    }

    [Fact]
    public void Processing_waits_for_the_schedule_the_flag_and_review()
    {
        var scheduled = DeletionPolicy.ScheduleDeletion(Requested);
        var before = new DateTimeOffset(scheduled.AddMinutes(-1), TimeSpan.Zero);
        var after = new DateTimeOffset(scheduled);

        Assert.False(DeletionPolicy.IsDueForProcessing(
            DeletionRequestStatuses.Pending, true, scheduled, before, true));
        Assert.False(DeletionPolicy.IsDueForProcessing(
            DeletionRequestStatuses.Pending, true, scheduled, after, false));
        Assert.False(DeletionPolicy.IsDueForProcessing(
            DeletionRequestStatuses.Unreviewed, false, null, after, true));
        Assert.True(DeletionPolicy.IsDueForProcessing(
            DeletionRequestStatuses.Pending, true, scheduled, after, true));
    }

    [Fact]
    public void Reminder_is_due_seven_days_before_and_only_once()
    {
        var scheduled = Requested.AddDays(30);
        var remindAt = new DateTimeOffset(scheduled.AddDays(-7), TimeSpan.Zero);

        Assert.True(DeletionPolicy.IsReminderDue(
            DeletionRequestStatuses.Pending, true, scheduled, null, remindAt));
        Assert.False(DeletionPolicy.IsReminderDue(
            DeletionRequestStatuses.Pending, true, scheduled, remindAt.UtcDateTime, remindAt));
        Assert.False(DeletionPolicy.IsReminderDue(
            DeletionRequestStatuses.Unreviewed, false, null, null, remindAt));
    }

    [Fact]
    public void An_active_request_blocks_another_until_it_is_cancelled_or_completed()
    {
        Assert.True(DeletionPolicy.IsActive(DeletionRequestStatuses.Pending));
        Assert.True(DeletionPolicy.IsActive(DeletionRequestStatuses.Failed));
        Assert.False(DeletionPolicy.IsActive(DeletionRequestStatuses.Cancelled));
        Assert.False(DeletionPolicy.IsActive(DeletionRequestStatuses.Unreviewed));
    }

    [Fact]
    public void Retry_resumes_after_the_last_checkpoint()
    {
        Assert.Equal("PersonalData", DeletionPolicy.NextStep(null));
        Assert.Equal("Storage", DeletionPolicy.NextStep("PersonalData"));
        Assert.Null(DeletionPolicy.NextStep("Finalize"));
    }

    [Fact]
    public void Inventory_deletes_profile_data_and_anonymizes_held_records()
    {
        var profile = Assert.Single(DeletionInventory.Items, item => item.Category == "Profile");
        var billing = Assert.Single(DeletionInventory.Items, item => item.Category == "Billing");
        var medical = Assert.Single(DeletionInventory.Items, item => item.Category == "Medical conditions");
        var care = Assert.Single(DeletionInventory.Items, item => item.Category == "Care relationships");
        var backups = Assert.Single(DeletionInventory.Items, item => item.Category == "Backups");

        Assert.Equal(DeletionAction.Delete, profile.ProposedAction);
        Assert.Equal(DeletionAction.Anonymize, billing.ProposedAction);
        Assert.Equal(DeletionAction.Anonymize, medical.ProposedAction);
        Assert.Equal(DeletionAction.Anonymize, care.ProposedAction);
        Assert.Equal(DeletionAction.Retain, backups.ProposedAction);
        Assert.Empty(DeletionInventory.ActivationBlockers);
        Assert.True(DeletionInventory.AllowsPermanentProcessing(true));
        Assert.False(DeletionInventory.AllowsPermanentProcessing(false));
    }

    [Fact]
    public void Reminder_text_has_no_personal_data()
    {
        Assert.DoesNotContain("@", DeletionPolicy.ReminderMessage);
        Assert.Contains("7 days", DeletionPolicy.ReminderMessage);
    }
}

public class DeletionProcessorTests
{
    [Fact]
    public async Task Disabled_flag_does_not_claim_or_delete()
    {
        var queue = new FakeQueue();
        var steps = new RecordingSteps();
        var processor = new DeletionProcessor(new FixedGate(false), queue, steps);

        var result = await processor.RunOnceAsync(DateTimeOffset.Parse("2026-12-01T00:00:00Z"), CancellationToken.None);

        Assert.False(result.Ran);
        Assert.Equal(0, queue.Claims);
        Assert.Empty(steps.Steps);
    }

    [Fact]
    public async Task Due_request_runs_steps_once_and_a_second_claim_is_empty()
    {
        var scheduled = DateTime.Parse("2026-12-01T00:00:00Z").ToUniversalTime();
        var queue = new FakeQueue(new DeletionWorkItem
        {
            DeletionRequestId = Guid.NewGuid(),
            Status = DeletionRequestStatuses.Pending,
            ReviewedForProcessing = true,
            ScheduledDeletionAt = scheduled
        });
        var steps = new RecordingSteps();
        var processor = new DeletionProcessor(new FixedGate(true), queue, steps);
        var now = new DateTimeOffset(scheduled);

        var first = await processor.RunOnceAsync(now, CancellationToken.None);
        var second = await processor.RunOnceAsync(now, CancellationToken.None);

        Assert.Equal(1, first.Completed);
        Assert.Equal(DeletionPolicy.ProcessingSteps, steps.Steps);
        Assert.Equal(0, second.Completed);
    }

    [Fact]
    public async Task Existing_unreviewed_request_is_not_processed()
    {
        var queue = new FakeQueue(new DeletionWorkItem
        {
            DeletionRequestId = Guid.NewGuid(),
            Status = DeletionRequestStatuses.Unreviewed,
            ReviewedForProcessing = false,
            ScheduledDeletionAt = null
        });
        var steps = new RecordingSteps();
        var processor = new DeletionProcessor(new FixedGate(true), queue, steps);

        var result = await processor.RunOnceAsync(DateTimeOffset.Parse("2027-01-01T00:00:00Z"), CancellationToken.None);

        Assert.Equal(0, result.Completed);
        Assert.Empty(steps.Steps);
    }

    [Fact]
    public async Task A_failed_step_is_recorded_and_can_resume()
    {
        var scheduled = DateTime.Parse("2026-12-01T00:00:00Z").ToUniversalTime();
        var id = Guid.NewGuid();
        var queue = new FakeQueue(new DeletionWorkItem
        {
            DeletionRequestId = id,
            Status = DeletionRequestStatuses.Pending,
            ReviewedForProcessing = true,
            ScheduledDeletionAt = scheduled
        });
        var steps = new RecordingSteps { FailOn = "Storage" };
        var processor = new DeletionProcessor(new FixedGate(true), queue, steps);

        var failed = await processor.RunOnceAsync(new DateTimeOffset(scheduled), CancellationToken.None);

        Assert.Equal(1, failed.Failed);
        Assert.Equal("step_failed", queue.FailureCode);
        Assert.Equal("PersonalData", queue.Checkpoint);

        steps.FailOn = null;
        queue.RequeueFailed();
        var resumed = await processor.RunOnceAsync(new DateTimeOffset(scheduled), CancellationToken.None);

        Assert.Equal(1, resumed.Completed);
        Assert.DoesNotContain("PersonalData", steps.Steps.Skip(1));
    }

    [Fact]
    public async Task Reminder_is_sent_once()
    {
        var scheduled = DateTime.Parse("2026-12-01T00:00:00Z").ToUniversalTime();
        var queue = new FakeQueue(new DeletionWorkItem
        {
            DeletionRequestId = Guid.NewGuid(),
            Status = DeletionRequestStatuses.Pending,
            ReviewedForProcessing = true,
            ScheduledDeletionAt = scheduled
        });
        var processor = new DeletionProcessor(new FixedGate(true), queue, new RecordingSteps());
        var remindAt = new DateTimeOffset(scheduled.AddDays(-7));

        var first = await processor.RunOnceAsync(remindAt, CancellationToken.None);
        var second = await processor.RunOnceAsync(remindAt, CancellationToken.None);

        Assert.Equal(1, first.Reminders);
        Assert.Equal(0, second.Reminders);
        Assert.Equal(DeletionPolicy.ReminderMessage, queue.ReminderMessage);
    }

    private sealed class FixedGate : IDeletionProcessingGate
    {
        public FixedGate(bool enabled) => PermanentProcessingEnabled = enabled;
        public bool PermanentProcessingEnabled { get; }
    }

    private sealed class RecordingSteps : IDeletionStepExecutor
    {
        public List<string> Steps { get; } = [];
        public string? FailOn { get; set; }

        public Task ExecuteAsync(string step, DeletionWorkItem item, CancellationToken cancellationToken)
        {
            if (step == FailOn)
            {
                throw new DeletionStepException("step_failed");
            }

            Steps.Add(step);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeQueue : IDeletionWorkQueue
    {
        private DeletionWorkItem? _item;
        private bool _claimed;

        public FakeQueue(DeletionWorkItem? item = null) => _item = item;

        public int Claims { get; private set; }
        public string? FailureCode { get; private set; }
        public string? Checkpoint { get; private set; }
        public string? ReminderMessage { get; private set; }

        public Task<IReadOnlyList<DeletionWorkItem>> ClaimDueAsync(DateTimeOffset now, CancellationToken cancellationToken)
        {
            Claims++;
            if (_claimed || _item is null || !DeletionPolicy.IsDueForProcessing(
                    _item.Status, _item.ReviewedForProcessing, _item.ScheduledDeletionAt, now, true))
            {
                return Task.FromResult<IReadOnlyList<DeletionWorkItem>>([]);
            }

            _claimed = true;
            return Task.FromResult<IReadOnlyList<DeletionWorkItem>>([_item]);
        }

        public Task<IReadOnlyList<DeletionWorkItem>> ReminderCandidatesAsync(DateTimeOffset now, CancellationToken cancellationToken)
        {
            if (_item is null || _item.ReminderSentAt is not null)
            {
                return Task.FromResult<IReadOnlyList<DeletionWorkItem>>([]);
            }

            return Task.FromResult<IReadOnlyList<DeletionWorkItem>>([_item]);
        }

        public Task RecordReminderAsync(Guid deletionRequestId, DateTimeOffset sentAt, CancellationToken cancellationToken)
        {
            if (_item is not null)
            {
                _item = new DeletionWorkItem
                {
                    DeletionRequestId = _item.DeletionRequestId,
                    Status = _item.Status,
                    ReviewedForProcessing = _item.ReviewedForProcessing,
                    ScheduledDeletionAt = _item.ScheduledDeletionAt,
                    ReminderSentAt = sentAt.UtcDateTime,
                    ProgressCheckpoint = _item.ProgressCheckpoint
                };
            }

            ReminderMessage = DeletionPolicy.ReminderMessage;
            return Task.CompletedTask;
        }

        public Task SaveCheckpointAsync(Guid deletionRequestId, string checkpoint, CancellationToken cancellationToken)
        {
            Checkpoint = checkpoint;
            if (_item is not null)
            {
                _item = new DeletionWorkItem
                {
                    DeletionRequestId = _item.DeletionRequestId,
                    Status = _item.Status,
                    ReviewedForProcessing = _item.ReviewedForProcessing,
                    ScheduledDeletionAt = _item.ScheduledDeletionAt,
                    ReminderSentAt = _item.ReminderSentAt,
                    ProgressCheckpoint = checkpoint
                };
            }

            return Task.CompletedTask;
        }

        public Task MarkCompletedAsync(Guid deletionRequestId, DateTimeOffset processedAt, CancellationToken cancellationToken)
        {
            _item = null;
            return Task.CompletedTask;
        }

        public Task MarkFailedAsync(Guid deletionRequestId, string failureCode, DateTimeOffset failedAt, CancellationToken cancellationToken)
        {
            FailureCode = failureCode;
            _claimed = false;
            if (_item is not null)
            {
                _item = new DeletionWorkItem
                {
                    DeletionRequestId = _item.DeletionRequestId,
                    Status = DeletionRequestStatuses.Failed,
                    ReviewedForProcessing = _item.ReviewedForProcessing,
                    ScheduledDeletionAt = _item.ScheduledDeletionAt,
                    ReminderSentAt = _item.ReminderSentAt,
                    ProgressCheckpoint = Checkpoint
                };
            }

            return Task.CompletedTask;
        }

        public void RequeueFailed()
        {
            if (_item is null)
            {
                return;
            }

            _item = new DeletionWorkItem
            {
                DeletionRequestId = _item.DeletionRequestId,
                Status = DeletionRequestStatuses.Pending,
                ReviewedForProcessing = true,
                ScheduledDeletionAt = _item.ScheduledDeletionAt,
                ReminderSentAt = _item.ReminderSentAt,
                ProgressCheckpoint = Checkpoint
            };
        }
    }
}
