using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

// Isolated fixture failures for FR-004. No live Supabase or SMTP.
public class DeletionFailureRecoveryTests
{
    [Fact]
    public async Task Database_unavailable_on_request_surfaces_as_unavailable_exception()
    {
        var service = new DeletionService(new ThrowingUserDatabase(), TimeProvider.System);
        await Assert.ThrowsAsync<UserDatabaseUnavailableException>(() =>
            service.RequestAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task Storage_admin_missing_marks_failed_without_completing()
    {
        var account = Sample();
        var queue = Queue(account);
        var processor = new DeletionProcessor(
            new FixedGate(true),
            queue,
            new RetentionAwareStepExecutor(
                account,
                DeletionRetention.Production,
                new UnconfiguredSupabaseStorageDeletion(),
                new QuietAuth()));

        var result = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, result.Failed);
        Assert.Equal(0, result.Completed);
        Assert.Equal("storage_admin_not_configured", queue.FailureCodeOf(account.RequestId));
        Assert.Equal(DeletionRequestStatuses.Failed, queue.StatusOf(account.RequestId));
        Assert.True(account.AuthUserExists);
    }

    [Fact]
    public async Task Auth_admin_missing_marks_failed_after_prior_checkpoints()
    {
        var account = Sample();
        var queue = Queue(account);
        var processor = new DeletionProcessor(
            new FixedGate(true),
            queue,
            new RetentionAwareStepExecutor(
                account,
                DeletionRetention.Production,
                new QuietStorage(),
                new UnconfiguredSupabaseAuthDeletion()));

        var result = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, result.Failed);
        Assert.Equal("auth_admin_not_configured", queue.FailureCodeOf(account.RequestId));
        Assert.Equal("RetainedRecords", queue.CheckpointOf(account.RequestId));
        Assert.True(account.AuthUserExists);
    }

    [Fact]
    public async Task Auth_admin_failure_can_retry_from_checkpoint_without_repeating_personal_delete()
    {
        var account = Sample();
        var auth = new FlakyAuth { FailuresLeft = 1 };
        var queue = Queue(account);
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
                auth));

        var failed = await processor.RunOnceAsync(Due(), CancellationToken.None);
        var personalDeletes = account.Operations.Count(operation => operation.StartsWith("delete:", StringComparison.Ordinal));
        var resumed = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, failed.Failed);
        Assert.Equal("auth_delete_failed", queue.FailureCodeOf(account.RequestId));
        Assert.Equal(1, resumed.Completed);
        Assert.Equal(
            personalDeletes,
            account.Operations.Count(operation => operation.StartsWith("delete:", StringComparison.Ordinal)));
        Assert.False(account.AuthUserExists);
        Assert.Equal(DeletionRequestStatuses.Completed, queue.StatusOf(account.RequestId));
    }

    [Fact]
    public async Task Email_failure_does_not_block_completion_or_rerun_destructive_steps()
    {
        var account = Sample();
        var queue = Queue(account);
        var mailer = new CountingFalseMailer();
        var processor = new DeletionProcessor(
            new FixedGate(true),
            queue,
            new RetentionAwareStepExecutor(
                account,
                DeletionRetention.Production,
                new QuietStorage(),
                new QuietAuth()),
            mailer,
            new FixedRecipientLookup("dispose@example.test"));

        var first = await processor.RunOnceAsync(Due(), CancellationToken.None);
        var second = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, first.Completed);
        Assert.Equal(0, second.Completed);
        Assert.Equal(1, mailer.Calls);
        Assert.Equal(DeletionRequestStatuses.Completed, queue.StatusOf(account.RequestId));
    }

    [Fact]
    public async Task Processor_interruption_resumes_from_saved_checkpoint()
    {
        var account = Sample();
        var queue = Queue(account);
        var steps = new InterruptibleSteps(account);
        var processor = new DeletionProcessor(new FixedGate(true), queue, steps);

        var failed = await processor.RunOnceAsync(Due(), CancellationToken.None);
        Assert.Equal(1, failed.Failed);
        Assert.Equal("PersonalData", queue.CheckpointOf(account.RequestId));

        steps.AllowAll = true;
        var resumed = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, resumed.Completed);
        Assert.Contains("PersonalData", steps.Executed);
        Assert.Contains("Finalize", steps.Executed);
        Assert.Equal(1, steps.Executed.Count(step => step == "PersonalData"));
    }

    [Fact]
    public async Task Cancelled_requests_are_never_claimed()
    {
        var account = Sample();
        var queue = new AtomicDeletionQueue(
        [
            new QueuedDeletion
            {
                DeletionRequestId = account.RequestId,
                UserId = account.UserId,
                Status = DeletionRequestStatuses.Cancelled,
                ReviewedForProcessing = true,
                ScheduledDeletionAt = DateTime.UtcNow.AddMinutes(-1)
            }
        ]);

        Assert.Empty(await queue.ClaimDueAsync(Due(), CancellationToken.None));
    }

    [Fact]
    public async Task Duplicate_active_request_returns_existing_without_inserting()
    {
        var userId = Guid.NewGuid();
        var database = await FakeUsers.CreateAsync(userId);
        var clock = new FixedClock(DateTimeOffset.Parse("2026-11-13T17:00:00Z"));
        var service = new DeletionService(database, clock);

        var first = await service.RequestAsync(userId, CancellationToken.None);
        var second = await service.RequestAsync(userId, CancellationToken.None);
        var rows = await database.ListRequestsAsync(userId);

        Assert.False(first.Value!.AlreadyRequested);
        Assert.True(second.Value!.AlreadyRequested);
        Assert.Equal(first.Value.DeletionRequestId, second.Value.DeletionRequestId);
        Assert.Single(rows);
    }

    [Fact]
    public async Task Missing_email_configuration_still_completes()
    {
        var account = Sample();
        var queue = Queue(account);
        var mailer = new UnconfiguredDeletionCompletionMailer(
            NullLogger<UnconfiguredDeletionCompletionMailer>.Instance);
        var processor = new DeletionProcessor(
            new FixedGate(true),
            queue,
            new RetentionAwareStepExecutor(
                account,
                DeletionRetention.Production,
                new QuietStorage(),
                new QuietAuth()),
            mailer,
            new FixedRecipientLookup("dispose@example.test"));

        var result = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, result.Completed);
        Assert.Equal(DeletionRequestStatuses.Completed, queue.StatusOf(account.RequestId));
    }

    [Fact]
    public void Invalid_admin_key_shapes_are_rejected()
    {
        Assert.False(PrivilegedDeletionKey.IsServerAdminKey(null));
        Assert.False(PrivilegedDeletionKey.IsServerAdminKey(""));
        Assert.False(PrivilegedDeletionKey.IsServerAdminKey("sb_publishable_abcdefghijklmnopqrstuvwxyz"));
        Assert.True(PrivilegedDeletionKey.IsServerAdminKey("isolated-server-admin-key-value"));
    }

    [Fact]
    public async Task Unexpected_errors_mark_Failed_instead_of_leaving_Processing()
    {
        var account = Sample();
        var queue = Queue(account);
        var mailer = new CountingFalseMailer();
        var processor = new DeletionProcessor(
            new FixedGate(true),
            queue,
            new ThrowingNonStepExecutor(),
            mailer);

        var result = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, result.Failed);
        Assert.Equal("processing_interrupted", queue.FailureCodeOf(account.RequestId));
        Assert.Equal(DeletionRequestStatuses.Failed, queue.StatusOf(account.RequestId));
        Assert.Equal(0, mailer.Calls);
    }

    [Fact]
    public async Task Stale_Processing_rows_are_reclaimed_after_one_hour()
    {
        var account = Sample();
        var now = Due();
        var queue = new AtomicDeletionQueue(
        [
            new QueuedDeletion
            {
                DeletionRequestId = account.RequestId,
                UserId = account.UserId,
                Status = DeletionRequestStatuses.Processing,
                ReviewedForProcessing = true,
                ScheduledDeletionAt = now.UtcDateTime.AddMinutes(-1),
                ProcessingStartedAt = now.UtcDateTime.AddHours(-2),
                ProgressCheckpoint = "PersonalData"
            }
        ]);

        var claimed = await queue.ClaimDueAsync(now, CancellationToken.None);
        var fresh = await new AtomicDeletionQueue(
        [
            new QueuedDeletion
            {
                DeletionRequestId = Guid.NewGuid(),
                UserId = account.UserId,
                Status = DeletionRequestStatuses.Processing,
                ReviewedForProcessing = true,
                ScheduledDeletionAt = now.UtcDateTime.AddMinutes(-1),
                ProcessingStartedAt = now.UtcDateTime.AddMinutes(-5),
                ProgressCheckpoint = "PersonalData"
            }
        ]).ClaimDueAsync(now, CancellationToken.None);

        Assert.Single(claimed);
        Assert.Empty(fresh);
    }

    [Fact]
    public async Task Step_failure_does_not_send_completion_email()
    {
        var account = Sample();
        var queue = Queue(account);
        var mailer = new CountingFalseMailer();
        var processor = new DeletionProcessor(
            new FixedGate(true),
            queue,
            new RetentionAwareStepExecutor(
                account,
                DeletionRetention.Production,
                new UnconfiguredSupabaseStorageDeletion(),
                new QuietAuth()),
            mailer,
            new FixedRecipientLookup("dispose@example.test"));

        var result = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, result.Failed);
        Assert.Equal(0, mailer.Calls);
    }

    [Fact]
    public async Task Storage_folder_delete_accepts_nested_relative_paths_and_paginates_past_1000()
    {
        var handler = new NestedListHandler();
        var deleter = new SupabaseStorageObjectDeleter(
            handler,
            new Uri("https://isolated.example.test/"),
            "isolated-server-admin-key-value");
        var userId = Guid.NewGuid();

        await deleter.DeleteUserFolderAsync(userId, CancellationToken.None);

        Assert.Contains(userId + "/nested/deep.jpg", handler.DeletedPaths, StringComparer.Ordinal);
        Assert.True(handler.ListCalls >= 11);
        Assert.True(handler.DeletedPaths.Count >= 1001);
    }

    private static DisposableAccount Sample()
    {
        var userId = Guid.NewGuid();
        var account = new DisposableAccount
        {
            RequestId = Guid.NewGuid(),
            UserId = userId,
            AuditUserId = userId
        };
        account.Medical.Add(new HeldRecord
        {
            Table = "MedicalConditions",
            UserId = userId,
            DirectIdentifier = "condition-name"
        });
        account.Billing.Add(new HeldRecord
        {
            Table = "Payments",
            UserId = userId,
            DirectIdentifier = "provider-reference",
            Amount = "15.00"
        });
        account.ClinicLinks.Add(new HeldRecord
        {
            Table = "Appointments",
            UserId = userId,
            DirectIdentifier = "client-name"
        });
        account.StorageObjects.Add(userId + "/front.jpg");
        return account;
    }

    private static AtomicDeletionQueue Queue(DisposableAccount account) =>
        new(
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

    private static DateTimeOffset Due() => DateTimeOffset.UtcNow;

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

    private sealed class FlakyAuth : IUserAuthCleanup
    {
        public int FailuresLeft { get; set; }

        public Task DeleteAsync(Guid userId, CancellationToken cancellationToken)
        {
            if (FailuresLeft > 0)
            {
                FailuresLeft--;
                throw new DeletionStepException("auth_delete_failed");
            }

            return Task.CompletedTask;
        }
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

        public Task<bool> TrySendAsync(Guid deletionRequestId, string? recipientEmail, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(false);
        }
    }

    private sealed class InterruptibleSteps : IDeletionStepExecutor
    {
        private readonly DisposableAccount _account;
        public bool AllowAll { get; set; }
        public List<string> Executed { get; } = [];

        public InterruptibleSteps(DisposableAccount account) => _account = account;

        public Task ExecuteAsync(string step, DeletionWorkItem item, CancellationToken cancellationToken)
        {
            Executed.Add(step);
            if (!AllowAll && step == "Storage")
            {
                throw new DeletionStepException("processor_interrupted");
            }

            if (step == "Finalize")
            {
                _account.ApplicationUserExists = false;
                _account.AuthUserExists = false;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _now;
        public FixedClock(DateTimeOffset now) => _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class ThrowingUserDatabase : IUserDatabase
    {
        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new UserDatabaseUnavailableException(
                "The user database session could not be established.",
                new InvalidOperationException("down"));
    }

    private sealed class ThrowingNonStepExecutor : IDeletionStepExecutor
    {
        public Task ExecuteAsync(string step, DeletionWorkItem item, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("boom");
    }

    private sealed class NestedListHandler : HttpMessageHandler
    {
        public int ListCalls { get; private set; }
        public List<string> DeletedPaths { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                ListCalls++;
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                var offsetMatch = System.Text.RegularExpressions.Regex.Match(body, "\"offset\":(\\d+)");
                var offset = offsetMatch.Success ? int.Parse(offsetMatch.Groups[1].Value) : 0;
                var nestedList = body.Contains("nested/", StringComparison.Ordinal);
                var names = new List<object>();
                if (nestedList)
                {
                    if (offset == 0)
                    {
                        names.Add(new { name = "deep.jpg" });
                    }
                }
                else if (offset == 0)
                {
                    names.Add(new { name = "nested/" });
                    for (var i = 0; i < 99; i++)
                    {
                        names.Add(new { name = $"file-{i}.jpg" });
                    }
                }
                else if (offset < 1000)
                {
                    for (var i = 0; i < 100; i++)
                    {
                        names.Add(new { name = $"file-{offset + i}.jpg" });
                    }
                }
                else if (offset == 1000)
                {
                    names.Add(new { name = "file-1000.jpg" });
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        System.Text.Json.JsonSerializer.Serialize(names),
                        Encoding.UTF8,
                        "application/json")
                };
            }

            DeletedPaths.Add(Uri.UnescapeDataString(request.RequestUri!.AbsolutePath)
                .Replace("/storage/v1/object/nutrition-photos/", "", StringComparison.Ordinal));
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }

    private sealed class FakeUsers : IUserDatabase
    {
        private readonly string _name;

        private FakeUsers(string name) => _name = name;

        public bool IsConfigured => true;

        public static async Task<FakeUsers> CreateAsync(Guid userId)
        {
            var database = new FakeUsers(Guid.NewGuid().ToString("N"));
            await using var db = database.Create();
            db.Users.Add(new User
            {
                UserID = userId,
                FullName = "Dispose",
                Email = "dispose@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return database;
        }

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(Create()));

        public async Task<List<AccountDeletionRequest>> ListRequestsAsync(Guid userId)
        {
            await using var db = Create();
            return await db.AccountDeletionRequests.AsNoTracking()
                .Where(request => request.UserID == userId)
                .ToListAsync();
        }

        private ApplicationDbContext Create()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_name)
                .Options;
            return new ApplicationDbContext(options);
        }
    }
}
