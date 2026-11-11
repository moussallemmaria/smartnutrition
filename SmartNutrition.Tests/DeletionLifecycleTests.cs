using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

public class DeletionLifecycleTests
{
    private const string AdminKey = "isolated-server-admin-key";
    private static readonly Uri ProjectUrl = new("https://isolated.example.test/");

    [Fact]
    public void Production_policy_allows_activation_with_anonymized_held_records()
    {
        Assert.False(DeletionRetention.Production.BlocksActivation);
        Assert.Equal(RetentionDisposition.Anonymize, DeletionRetention.Production.For("Medical conditions"));
        Assert.Equal(RetentionDisposition.Anonymize, DeletionRetention.Production.For("Billing"));
        Assert.Equal(RetentionDisposition.Anonymize, DeletionRetention.Production.For("Care relationships"));
        Assert.Equal(RetentionDisposition.ReconcileOnRestore, DeletionRetention.Production.For("Backups"));
        Assert.True(DeletionRetention.Production.AllowAnonymization);
        Assert.Contains("MedicalConditions", DeletionOrder.PostgresRestrictsUserDelete);
        Assert.Contains("Payments", DeletionOrder.PostgresRestrictsUserDelete);
        Assert.Contains("Appointments", DeletionOrder.PostgresRestrictsUserDelete);
        Assert.DoesNotContain("SubscriptionPlans", DeletionOrder.PersonalTables);
        Assert.DoesNotContain("Clinics", DeletionOrder.PersonalTables);
        Assert.DoesNotContain("Dietitians", DeletionOrder.PersonalTables);

        var gate = new ConfigurationDeletionProcessingGate(
            Options.Create(new DeletionProcessingOptions { PermanentProcessingEnabled = true }));
        Assert.True(gate.PermanentProcessingEnabled);
        Assert.False(new ConfigurationDeletionProcessingGate(
            Options.Create(new DeletionProcessingOptions { PermanentProcessingEnabled = false }))
            .PermanentProcessingEnabled);
    }

    [Fact]
    public async Task Production_policy_deletes_eligible_data_and_anonymizes_held_records()
    {
        var account = Sample();
        var auth = new RecordingAuth();
        var (processor, _) = Processor(account, DeletionRetention.Production, new RecordingStorage(), auth);

        var result = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, result.Completed);
        Assert.Empty(account.PersonalTables);
        Assert.Null(Assert.Single(account.Medical).UserId);
        Assert.Null(account.Medical[0].DirectIdentifier);
        Assert.Null(Assert.Single(account.Billing).UserId);
        Assert.Null(account.Billing[0].DirectIdentifier);
        Assert.Equal("15.00", account.Billing[0].Amount);
        Assert.Null(Assert.Single(account.ClinicLinks).UserId);
        Assert.False(account.AuthUserExists);
        Assert.False(account.ApplicationUserExists);
        Assert.Null(account.AuditUserId);
        Assert.True(account.AuditRetained);
        Assert.Equal(1, auth.Calls);
    }

    [Fact]
    public async Task Approved_isolated_policy_deletes_eligible_data_and_keeps_a_minimized_audit()
    {
        var account = Sample();
        var auth = new RecordingAuth();
        var policy = DeletionRetention.Isolated(
            RetentionDisposition.Delete,
            RetentionDisposition.Anonymize,
            RetentionDisposition.Delete);
        var (processor, _) = Processor(account, policy, new RecordingStorage(), auth);

        var result = await processor.RunOnceAsync(Due(), CancellationToken.None);
        var again = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, result.Completed);
        Assert.Equal(0, again.Completed);
        Assert.Empty(account.PersonalTables);
        Assert.Empty(account.Medical);
        Assert.Null(Assert.Single(account.Billing).UserId);
        Assert.Null(account.Billing[0].DirectIdentifier);
        Assert.Equal("15.00", account.Billing[0].Amount);
        Assert.True(account.Billing[0].RestrictedAccess);
        Assert.Empty(account.ClinicLinks);
        Assert.Contains("SubscriptionPlans", account.SharedRows);
        Assert.Contains("Clinics", account.SharedRows);
        Assert.Contains("Dietitians", account.SharedRows);
        Assert.Equal(account.UserId + "-other/front.jpg", Assert.Single(account.StorageObjects));
        Assert.False(account.AuthUserExists);
        Assert.False(account.ApplicationUserExists);
        Assert.True(account.AuditRetained);
        Assert.Null(account.AuditUserId);
        Assert.Equal(1, auth.Calls);
        Assert.True(IndexOf(account, "delete:FoodLogItems") < IndexOf(account, "delete:FoodLogs"));
        Assert.True(IndexOf(account, "delete:MealSlots") < IndexOf(account, "delete:PlanDays"));
        Assert.True(IndexOf(account, "delete:UserProfiles") < IndexOf(account, "storage"));
        Assert.True(IndexOf(account, "storage") < IndexOf(account, "auth"));
        Assert.True(IndexOf(account, "auth") < IndexOf(account, "finalize"));
    }

    [Fact]
    public async Task Identifiable_medical_retention_stops_before_auth_deletion()
    {
        var account = Sample();
        var auth = new RecordingAuth();
        var policy = DeletionRetention.Isolated(
            RetentionDisposition.RetainRestricted,
            RetentionDisposition.Delete,
            RetentionDisposition.Delete);
        var (processor, queue) = Processor(account, policy, new RecordingStorage(), auth);

        var result = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, result.Failed);
        Assert.Equal("blocking_retention_reference", queue.FailureCodeOf(account.RequestId));
        Assert.Equal(account.UserId, Assert.Single(account.Medical).UserId);
        Assert.True(account.Medical[0].RestrictedAccess);
        Assert.True(account.AuthUserExists);
        Assert.True(account.ApplicationUserExists);
        Assert.Equal(0, auth.Calls);
    }

    [Fact]
    public async Task Clinic_anonymization_removes_the_user_link_and_keeps_the_clinic()
    {
        var account = Sample();
        var policy = DeletionRetention.Isolated(
            RetentionDisposition.Delete,
            RetentionDisposition.Delete,
            RetentionDisposition.Anonymize);
        var (processor, _) = Processor(account, policy, new RecordingStorage(), new RecordingAuth());

        var result = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, result.Completed);
        Assert.Null(Assert.Single(account.ClinicLinks).UserId);
        Assert.Null(account.ClinicLinks[0].DirectIdentifier);
        Assert.Contains("Clinics", account.SharedRows);
        Assert.Contains("Dietitians", account.SharedRows);
    }

    [Fact]
    public async Task Personal_data_deletion_is_idempotent()
    {
        var account = Sample();
        var executor = new RetentionAwareStepExecutor(
            account,
            DeletionRetention.Isolated(RetentionDisposition.Delete, RetentionDisposition.Delete, RetentionDisposition.Delete),
            new RecordingStorage(),
            new RecordingAuth());
        var item = Item(account);

        await executor.ExecuteAsync("PersonalData", item, CancellationToken.None);
        var operations = account.Operations.Count;
        await executor.ExecuteAsync("PersonalData", item, CancellationToken.None);

        Assert.Empty(account.PersonalTables);
        Assert.Equal(operations, account.Operations.Count);
    }

    [Fact]
    public async Task Storage_failure_retries_without_repeating_personal_deletion()
    {
        var account = Sample();
        var storage = new RecordingStorage { FailuresLeft = 1 };
        var auth = new RecordingAuth();
        var (processor, queue) = Processor(
            account,
            DeletionRetention.Isolated(RetentionDisposition.Delete, RetentionDisposition.Delete, RetentionDisposition.Delete),
            storage,
            auth);

        var failed = await processor.RunOnceAsync(Due(), CancellationToken.None);
        Assert.Equal("storage_failed", queue.FailureCodeOf(account.RequestId));
        var resumed = await processor.RunOnceAsync(Due(), CancellationToken.None);

        Assert.Equal(1, failed.Failed);
        Assert.Equal(1, resumed.Completed);
        Assert.Equal(1, account.Operations.Count(operation => operation == "delete:FoodLogItems"));
        Assert.Equal(1, auth.Calls);
        Assert.False(account.ApplicationUserExists);
    }

    [Fact]
    public async Task Two_workers_cannot_claim_the_same_request()
    {
        var account = Sample();
        var queue = Queue(account);
        var now = Due();

        var claims = await Task.WhenAll(
            queue.ClaimDueAsync(now, CancellationToken.None),
            queue.ClaimDueAsync(now, CancellationToken.None));

        Assert.Equal(1, claims.Sum(claim => claim.Count));
        Assert.Equal(DeletionRequestStatuses.Processing, queue.StatusOf(account.RequestId));
        Assert.False(DeletionPolicy.CanCancel(queue.StatusOf(account.RequestId)));
    }

    [Fact]
    public async Task Legacy_unreviewed_request_is_not_claimed()
    {
        var account = Sample();
        var queue = new AtomicDeletionQueue(
        [
            new QueuedDeletion
            {
                DeletionRequestId = account.RequestId,
                UserId = account.UserId,
                Status = DeletionRequestStatuses.Unreviewed,
                ReviewedForProcessing = false,
                ScheduledDeletionAt = null
            }
        ]);

        var claimed = await queue.ClaimDueAsync(Due(), CancellationToken.None);

        Assert.Empty(claimed);
    }

    [Fact]
    public async Task Auth_delete_accepts_an_already_removed_user_and_hides_the_admin_key()
    {
        var handler = new StubHandler { Status = HttpStatusCode.NotFound };
        var deleter = new SupabaseAuthUserDeleter(handler, ProjectUrl, AdminKey);
        var userId = Guid.NewGuid();

        await deleter.DeleteAsync(userId, CancellationToken.None);

        Assert.Contains(userId.ToString(), handler.Uri?.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(AdminKey, handler.ApiKey);
        Assert.False(PrivilegedDeletionKey.IsServerAdminKey("sb_publishable_abcdefghijklmnopqrstuvwxyz"));
        Assert.Throws<DeletionStepException>(() => new SupabaseAuthUserDeleter(handler, ProjectUrl, "sb_publishable_abcdefghijklmnopqrstuvwxyz"));

        handler.Status = HttpStatusCode.InternalServerError;
        var failure = await Assert.ThrowsAsync<DeletionStepException>(() => deleter.DeleteAsync(userId, CancellationToken.None));
        Assert.Equal("auth_delete_failed", failure.FailureCode);
        Assert.DoesNotContain(AdminKey, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Storage_delete_rejects_another_users_object()
    {
        var handler = new StubHandler();
        var deleter = new SupabaseStorageObjectDeleter(handler, ProjectUrl, AdminKey);
        var userId = Guid.NewGuid();

        await deleter.DeletePrefixAsync(userId, [userId + "/front.jpg"], CancellationToken.None);
        Assert.Contains("/nutrition-photos/" + userId + "/front.jpg", handler.Uri?.AbsolutePath, StringComparison.Ordinal);

        await Assert.ThrowsAsync<DeletionStepException>(() =>
            deleter.DeletePrefixAsync(userId, [Guid.NewGuid() + "/front.jpg"], CancellationToken.None));
    }

    [Fact]
    public async Task Completion_email_is_not_sent_without_a_provider()
    {
        var mailer = new UnconfiguredDeletionCompletionMailer(NullLogger<UnconfiguredDeletionCompletionMailer>.Instance);

        Assert.False(await mailer.TrySendAsync(Guid.NewGuid(), CancellationToken.None));
        await Assert.ThrowsAsync<DeletionStepException>(() =>
            new UnconfiguredSupabaseAuthDeletion().DeleteAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public void Deleted_accounts_and_restored_backups_stay_inaccessible()
    {
        Assert.True(DeletedAccountAccess.AllowsProtectedData(true, DeletionRequestStatuses.Pending));
        Assert.False(DeletedAccountAccess.AllowsProtectedData(true, DeletionRequestStatuses.Processing));
        Assert.False(DeletedAccountAccess.AllowsProtectedData(false, DeletionRequestStatuses.Completed));
        Assert.False(BackupReconciliation.IndividualRecordsVerifiedRemoved);
        Assert.False(BackupReconciliation.MayExposeRestoredAccount(true));
        Assert.True(BackupReconciliation.MayExposeRestoredAccount(false));
    }

    private static (DeletionProcessor Processor, AtomicDeletionQueue Queue) Processor(
        DisposableAccount account,
        RetentionPolicy policy,
        IUserStorageCleanup storage,
        IUserAuthCleanup auth)
    {
        var queue = Queue(account);
        var processor = new DeletionProcessor(
            new FixedGate(true),
            queue,
            new RetentionAwareStepExecutor(account, policy, storage, auth));
        return (processor, queue);
    }

    private static AtomicDeletionQueue Queue(DisposableAccount account) => new(
    [
        new QueuedDeletion
        {
            DeletionRequestId = account.RequestId,
            UserId = account.UserId,
            Status = DeletionRequestStatuses.Pending,
            ReviewedForProcessing = true,
            ScheduledDeletionAt = Due().UtcDateTime
        }
    ]);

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
        account.StorageObjects.Add(userId + "-other/front.jpg");
        return account;
    }

    private static DeletionWorkItem Item(DisposableAccount account) => new()
    {
        DeletionRequestId = account.RequestId,
        Status = DeletionRequestStatuses.Pending,
        ReviewedForProcessing = true,
        ScheduledDeletionAt = Due().UtcDateTime
    };

    private static DateTimeOffset Due() => DateTimeOffset.Parse("2026-12-01T00:00:00Z");

    private static int IndexOf(DisposableAccount account, string operation) =>
        account.Operations.IndexOf(operation);

    private sealed class FixedGate : IDeletionProcessingGate
    {
        public FixedGate(bool enabled) => PermanentProcessingEnabled = enabled;
        public bool PermanentProcessingEnabled { get; }
    }

    private sealed class RecordingAuth : IUserAuthCleanup
    {
        public int Calls { get; private set; }

        public Task DeleteAsync(Guid userId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingStorage : IUserStorageCleanup
    {
        public int FailuresLeft { get; set; }

        public Task DeletePrefixAsync(
            Guid userId,
            IReadOnlyCollection<string> objectPaths,
            CancellationToken cancellationToken)
        {
            if (FailuresLeft > 0)
            {
                FailuresLeft--;
                throw new DeletionStepException("storage_failed");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.NoContent;
        public Uri? Uri { get; private set; }
        public string? ApiKey { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Uri = request.RequestUri;
            ApiKey = request.Headers.TryGetValues("apikey", out var values) ? values.Single() : null;
            return Task.FromResult(new HttpResponseMessage(Status));
        }
    }
}
