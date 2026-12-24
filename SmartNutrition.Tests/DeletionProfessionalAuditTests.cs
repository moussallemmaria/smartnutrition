using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-073 (D12): an account recorded as an actor in the professional audit histories (DietitianClinicChanges,
/// DietitianAvailabilityChanges) stops with the existing blocking_retention_reference result before Auth or the
/// Users row is touched, and the audit rows are never changed. Regular-user deletion is unchanged. No database is
/// contacted: the SQL is checked as text and the lifecycle runs on the in-memory account model.
/// </summary>
public sealed class DeletionProfessionalAuditTests
{
    private const string ClinicHistoryCount =
        "SELECT COUNT(*) FROM public.\"DietitianClinicChanges\" WHERE \"ChangedByUserID\" = @userId";
    private const string AvailabilityHistoryCount =
        "SELECT COUNT(*) FROM public.\"DietitianAvailabilityChanges\" WHERE \"ActorUserID\" = @userId";

    [Fact]
    public void Audit_actor_references_are_blocking_counts_and_never_anonymised_or_deleted()
    {
        Assert.Contains(ClinicHistoryCount, DeletionSql.BlockingReferenceCounts);
        Assert.Contains(AvailabilityHistoryCount, DeletionSql.BlockingReferenceCounts);
        // The existing checks are kept, in their order, ahead of the new ones (FR-075 appends three after FR-073's,
        // FR-076 one after FR-075's, FR-077's two after FR-076's, FR-083's GrantedByUserID check between FR-077's two).
        Assert.Equal(17, DeletionSql.BlockingReferenceCounts.Count);
        Assert.Contains("SELECT COUNT(*) FROM public.\"SubscriptionPeriods\" WHERE \"GrantedByUserID\" = @userId",
            DeletionSql.BlockingReferenceCounts);
        Assert.Equal("SELECT COUNT(*) FROM public.\"Clinics\" WHERE \"ManagerUserID\" = @userId", DeletionSql.BlockingReferenceCounts[6]);
        Assert.Equal("SELECT COUNT(*) FROM public.\"Dietitians\" WHERE \"DietitianID\" = @userId", DeletionSql.BlockingReferenceCounts[7]);

        // No deletion statement of any step writes to the audit histories.
        var writes = DeletionSql.PersonalStatements
            .Concat(DeletionSql.StorageRowStatements)
            .Concat(DeletionSql.AnonymizeStatements)
            .Concat(DeletionSql.DeleteHeldStatements)
            .Append(DeletionSql.DeleteUser);
        Assert.DoesNotContain(writes, statement => statement.Contains("DietitianClinicChanges", StringComparison.Ordinal)
            || statement.Contains("DietitianAvailabilityChanges", StringComparison.Ordinal));
        Assert.DoesNotContain("DietitianClinicChanges", DeletionOrder.PersonalTables);
        Assert.DoesNotContain("DietitianAvailabilityChanges", DeletionOrder.PersonalTables);
    }

    [Fact]
    public void The_executor_checks_blocking_references_before_auth_and_before_the_users_row_is_deleted()
    {
        var source = File.ReadAllText(FindFile("Deletion", "PostgresDeletionStepExecutor.cs")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var auth = source.IndexOf("case \"AuthAccount\":", StringComparison.Ordinal);
        var finalize = source.IndexOf("case \"Finalize\":", StringComparison.Ordinal);

        Assert.Contains("case \"AuthAccount\":\n                    await RequireNoBlockingReferenceAsync(item.UserId.Value, cancellationToken);\n                    await _auth.DeleteAsync(", source[auth..], StringComparison.Ordinal);
        Assert.Contains("case \"Finalize\":\n                    await RequireNoBlockingReferenceAsync(item.UserId.Value, cancellationToken);\n                    await ExecuteAsync(DeletionSql.DeleteUser,", source[finalize..], StringComparison.Ordinal);
        // RetainedRecords also ends with the check, so a blocked account never reaches the Auth step.
        var retention = source[source.IndexOf("private async Task ApplyRetentionAsync(", StringComparison.Ordinal)..];
        retention = retention[..retention.IndexOf("private static async Task ApplyOneAsync(", StringComparison.Ordinal)];
        // FR-004 fix: the step runs on the trusted retained-records session, so the check uses that session.
        Assert.EndsWith("await RequireNoBlockingReferenceAsync(session, userId, cancellationToken);\n    }\n\n    ", retention, StringComparison.Ordinal);
        Assert.Contains("foreach (var statement in DeletionSql.BlockingReferenceCounts)", source, StringComparison.Ordinal);
        Assert.Contains("throw new DeletionStepException(\"blocking_retention_reference\");", source, StringComparison.Ordinal);
    }

    [Fact]
    public void The_inventory_retains_the_professional_audit_and_marks_it_blocking()
    {
        var audit = Assert.Single(DeletionInventory.Items, item => item.Category == "Professional audit");

        Assert.Equal(DeletionAction.Retain, audit.ProposedAction);
        Assert.True(audit.BlocksDeletion);
        Assert.True(audit.PersonalOrSensitive);
        Assert.Contains("DietitianClinicChanges (ChangedByUserID)", audit.Location, StringComparison.Ordinal);
        Assert.Contains("DietitianAvailabilityChanges (ActorUserID)", audit.Location, StringComparison.Ordinal);
        // Only the new entry blocks; the existing categories and the activation rule are unchanged.
        Assert.Equal(["Professional audit"], DeletionInventory.Items.Where(item => item.BlocksDeletion).Select(item => item.Category));
        Assert.Empty(DeletionInventory.ActivationBlockers);
        Assert.True(DeletionInventory.AllowsPermanentProcessing(true));
    }

    [Theory]
    [InlineData("DietitianClinicChanges")]
    [InlineData("DietitianAvailabilityChanges")]
    public async Task An_audit_actor_gets_the_clean_blocking_result_and_auth_and_the_user_row_are_kept(string table)
    {
        var account = Account();
        var audit = new HeldRecord { Table = table, UserId = account.UserId, DirectIdentifier = "audit-row" };
        account.ProfessionalAudit.Add(audit);
        var auth = new CountingAuth();
        var (processor, queue) = Processor(account, auth);

        var first = await processor.RunOnceAsync(Due, CancellationToken.None);

        Assert.Equal((0, 1), (first.Completed, first.Failed));
        Assert.Equal(DeletionRequestStatuses.Failed, queue.StatusOf(account.RequestId));
        Assert.Equal("blocking_retention_reference", queue.FailureCodeOf(account.RequestId));
        // Stopped at the retention check: no Auth deletion, no Users delete, so no foreign-key failure.
        Assert.Equal(0, auth.Calls);
        Assert.True(account.AuthUserExists);
        Assert.True(account.ApplicationUserExists);
        Assert.DoesNotContain("auth", account.Operations);
        Assert.DoesNotContain("finalize", account.Operations);
        // The audit row is intact.
        Assert.Equal((account.UserId, "audit-row", false), (audit.UserId, audit.DirectIdentifier, audit.RestrictedAccess));

        // A later run (the existing queue re-evaluates Failed requests) stops at the same check, with the same
        // code, and still never reaches Auth, the Users row or a foreign-key failure.
        var again = await processor.RunOnceAsync(Due, CancellationToken.None);

        Assert.Equal((0, 1), (again.Completed, again.Failed));
        Assert.Equal("blocking_retention_reference", queue.FailureCodeOf(account.RequestId));
        Assert.Equal(0, auth.Calls);
        Assert.True(account.ApplicationUserExists);
        Assert.Equal((account.UserId, "audit-row"), (audit.UserId, audit.DirectIdentifier));
    }

    [Fact]
    public async Task A_regular_user_without_audit_references_is_still_deleted_and_anonymised_as_before()
    {
        var account = Account();
        // Audit rows of other people do not block this account and are left alone.
        var other = new HeldRecord { Table = "DietitianAvailabilityChanges", UserId = Guid.NewGuid(), DirectIdentifier = "someone-else" };
        account.ProfessionalAudit.Add(other);
        var auth = new CountingAuth();
        var (processor, queue) = Processor(account, auth);

        var result = await processor.RunOnceAsync(Due, CancellationToken.None);

        Assert.Equal((1, 0), (result.Completed, result.Failed));
        Assert.Equal(DeletionRequestStatuses.Completed, queue.StatusOf(account.RequestId));
        Assert.Empty(account.PersonalTables);
        // Production retention: held records are anonymised, not deleted.
        Assert.Null(Assert.Single(account.Medical).UserId);
        Assert.Null(Assert.Single(account.Billing).UserId);
        Assert.Null(Assert.Single(account.ClinicLinks).UserId);
        Assert.Equal(1, auth.Calls);
        Assert.False(account.ApplicationUserExists);
        Assert.Equal((other.UserId, "someone-else"), (other.UserId, other.DirectIdentifier));
        Assert.Equal(["auth", "finalize"], account.Operations.Where(operation => operation is "auth" or "finalize"));
    }

    private static readonly DateTimeOffset Due = DateTimeOffset.Parse("2026-12-01T00:00:00Z");

    private static DisposableAccount Account()
    {
        var userId = Guid.NewGuid();
        var account = new DisposableAccount { RequestId = Guid.NewGuid(), UserId = userId, AuditUserId = userId };
        account.Medical.Add(new HeldRecord { Table = "MedicalConditions", UserId = userId, DirectIdentifier = "condition" });
        account.Billing.Add(new HeldRecord { Table = "Payments", UserId = userId, DirectIdentifier = "reference", Amount = "15.00" });
        account.ClinicLinks.Add(new HeldRecord { Table = "Appointments", UserId = userId, DirectIdentifier = "client" });
        return account;
    }

    private static (DeletionProcessor Processor, AtomicDeletionQueue Queue) Processor(DisposableAccount account, CountingAuth auth)
    {
        var queue = new AtomicDeletionQueue(
        [
            new QueuedDeletion
            {
                DeletionRequestId = account.RequestId,
                UserId = account.UserId,
                Status = DeletionRequestStatuses.Pending,
                ReviewedForProcessing = true,
                ScheduledDeletionAt = Due.UtcDateTime,
            },
        ]);
        var processor = new DeletionProcessor(
            new OpenGate(),
            queue,
            new RetentionAwareStepExecutor(account, DeletionRetention.Production, new NoStorage(), auth));
        return (processor, queue);
    }

    private sealed class OpenGate : IDeletionProcessingGate
    {
        public bool PermanentProcessingEnabled => true;
    }

    private sealed class NoStorage : IUserStorageCleanup
    {
        public Task DeletePrefixAsync(Guid userId, IReadOnlyCollection<string> objectPaths, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class CountingAuth : IUserAuthCleanup
    {
        public int Calls { get; private set; }

        public Task DeleteAsync(Guid userId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    private static string FindFile(string folder, string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, folder, fileName);
            if (File.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "SmartNutrition.csproj")))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(fileName);
    }
}
