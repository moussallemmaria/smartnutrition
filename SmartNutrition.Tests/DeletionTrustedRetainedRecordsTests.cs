using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

// FR-004 blocker fix: the RetainedRecords step (payment, subscription, appointment anonymisation) runs on the
// trusted backend session, because payment and appointment writes require the trusted login. No database.
public class DeletionTrustedRetainedRecordsTests
{
    private static readonly Guid UserId = Guid.Parse("4d2a7c1e-0b55-4f3a-9a61-2f0d8e1c5b77");

    [Fact]
    public async Task Anonymisation_with_payment_records_runs_every_billing_write_on_the_trusted_session_and_commits()
    {
        var session = new RecordingSession(isTrusted: true);
        var executor = Executor(new FakeRetainedRecords(session));

        await executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None);

        Assert.True(session.IsTrusted);
        Assert.Equal(1, session.Commits);
        Assert.True(session.Disposed);
        Assert.Equal(DeletionSql.AnonymizeStatements, session.WritesBeforeCommit);
        Assert.Contains(
            session.WritesBeforeCommit,
            statement => statement.Contains("public.\"Payments\"", StringComparison.Ordinal)
                && statement.Contains("\"ProviderReference\" = NULL", StringComparison.Ordinal));
        Assert.Contains(session.WritesBeforeCommit, statement => statement.Contains("public.\"Subscriptions\"", StringComparison.Ordinal));
        Assert.Contains(session.WritesBeforeCommit, statement => statement.Contains("public.\"Appointments\"", StringComparison.Ordinal));
        // The unresolved-payment check runs first, inside the same transaction as the writes.
        Assert.Equal(DeletionSql.UnresolvedDepositCount, session.Log[0]);
        // The blocking-reference check runs after the commit, on the same session.
        Assert.Equal(DeletionSql.BlockingReferenceCounts, session.CountsAfterCommit);
    }

    [Fact]
    public async Task Anonymisation_without_payment_records_completes_with_the_same_statements()
    {
        // No payment rows: every count is zero and the idempotent statements simply match no rows.
        var session = new RecordingSession(isTrusted: true);
        var executor = Executor(new FakeRetainedRecords(session));

        await executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None);

        Assert.Equal(1, session.Commits);
        Assert.Equal(DeletionSql.AnonymizeStatements, session.WritesBeforeCommit);
        Assert.All(session.WritesBeforeCommit, statement => Assert.Contains("@userId", statement, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unresolved_payment_stops_before_any_write_and_commits_nothing()
    {
        var session = new RecordingSession(isTrusted: true);
        session.Counts[DeletionSql.UnresolvedDepositCount] = 1;
        var executor = Executor(new FakeRetainedRecords(session));

        var failure = await Assert.ThrowsAsync<DeletionStepException>(
            () => executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None));

        Assert.Equal("payment_reversal_pending", failure.FailureCode);
        Assert.Empty(session.WritesBeforeCommit);
        Assert.Equal(0, session.Commits);
        Assert.True(session.Disposed);
    }

    [Fact]
    public async Task Retry_after_unresolved_payment_anonymises_once_the_payment_is_resolved()
    {
        var first = new RecordingSession(isTrusted: true);
        first.Counts[DeletionSql.UnresolvedDepositCount] = 1;
        var second = new RecordingSession(isTrusted: true);
        var executor = Executor(new FakeRetainedRecords(first, second));

        await Assert.ThrowsAsync<DeletionStepException>(
            () => executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None));
        await executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None);

        Assert.Equal(0, first.Commits);
        Assert.Empty(first.WritesBeforeCommit);
        Assert.Equal(1, second.Commits);
        Assert.Equal(DeletionSql.AnonymizeStatements, second.WritesBeforeCommit);
    }

    [Fact]
    public async Task Failed_write_rolls_back_the_whole_step_and_a_retry_applies_it_again()
    {
        // A refused payment write (for example the trigger's payment_writes_require_trusted_backend) fails the
        // step without committing any of its statements; the queue retries the request later.
        var failing = new RecordingSession(isTrusted: true)
        {
            FailOn = statement => statement.Contains("public.\"Payments\"", StringComparison.Ordinal)
        };
        var retry = new RecordingSession(isTrusted: true);
        var executor = Executor(new FakeRetainedRecords(failing, retry));

        var failure = await Assert.ThrowsAsync<DeletionStepException>(
            () => executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None));
        await executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None);

        Assert.Equal("deletion_step_failed", failure.FailureCode);
        Assert.Equal(0, failing.Commits);
        Assert.True(failing.Disposed);
        Assert.Equal(1, retry.Commits);
        Assert.Equal(DeletionSql.AnonymizeStatements, retry.WritesBeforeCommit);
    }

    [Fact]
    public async Task Unavailable_trusted_database_fails_the_step_for_a_later_retry()
    {
        var executor = Executor(new ThrowingRetainedRecords(new UserDatabaseUnavailableException("unavailable")));

        var failure = await Assert.ThrowsAsync<DeletionStepException>(
            () => executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None));

        Assert.Equal("deletion_step_failed", failure.FailureCode);
    }

    [Fact]
    public async Task Blocking_reference_after_anonymisation_fails_the_step()
    {
        var session = new RecordingSession(isTrusted: true);
        session.Counts[DeletionSql.BlockingReferenceCounts[^1]] = 1;
        var executor = Executor(new FakeRetainedRecords(session));

        var failure = await Assert.ThrowsAsync<DeletionStepException>(
            () => executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None));

        Assert.Equal("blocking_retention_reference", failure.FailureCode);
    }

    // ------------------------------------------------------------------ FR-083 (proposed) subscription payments

    [Fact]
    public void Pending_and_refund_pending_subscription_payments_count_as_unresolved_and_resolved_ones_do_not()
    {
        var sql = DeletionSql.UnresolvedDepositCount;
        Assert.Contains("\"Purpose\" IN ('AppointmentDeposit', 'Subscription')", sql, StringComparison.Ordinal);
        Assert.Contains("\"Status\" IN ('Pending', 'RefundPending')", sql, StringComparison.Ordinal);
        Assert.Contains("\"UserID\" = @userId", sql, StringComparison.Ordinal);
        foreach (var resolved in new[] { "Succeeded", "Failed", "Reversed", "Refunded" })
        {
            Assert.DoesNotContain("'" + resolved + "'", sql, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("RefundPending")]
    public async Task Unresolved_subscription_payment_blocks_deletion_before_any_anonymisation(string status)
    {
        // The session reports one unresolved payment for the check above (the subscription payment in this status).
        var session = new RecordingSession(isTrusted: true);
        session.Counts[DeletionSql.UnresolvedDepositCount] = 1;
        var executor = Executor(new FakeRetainedRecords(session));

        var failure = await Assert.ThrowsAsync<DeletionStepException>(
            () => executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None));

        Assert.Equal("payment_reversal_pending", failure.FailureCode);
        Assert.True(session.IsTrusted);
        Assert.Empty(session.WritesBeforeCommit);
        Assert.Equal(0, session.Commits);
        Assert.Contains(status, DeletionSql.UnresolvedDepositCount, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolved_subscription_payments_are_anonymised_and_subscription_periods_are_retained()
    {
        // Approved rule (D13 / FR-004): billing records are kept for retention without the user; the payment loses
        // its user and provider references, the subscription its user, and the period (no personal column) stays.
        Assert.Contains(
            """UPDATE public."Payments" SET "UserID" = NULL, "ProviderReference" = NULL, "ReversalReference" = NULL WHERE "UserID" = @userId""",
            DeletionSql.AnonymizeStatements);
        Assert.Contains("""UPDATE public."Subscriptions" SET "UserID" = NULL WHERE "UserID" = @userId""", DeletionSql.AnonymizeStatements);
        Assert.DoesNotContain(DeletionSql.AnonymizeStatements, statement => statement.Contains("SubscriptionPeriods", StringComparison.Ordinal));
        Assert.DoesNotContain(DeletionSql.PersonalStatements, statement => statement.Contains("SubscriptionPeriods", StringComparison.Ordinal));
    }

    [Fact]
    public void Held_record_deletion_removes_subscription_periods_before_their_payments_and_subscriptions()
    {
        var statements = DeletionSql.DeleteHeldStatements.ToList();
        var periods = statements.FindIndex(s => s.StartsWith("DELETE FROM public.\"SubscriptionPeriods\"", StringComparison.Ordinal));
        var payments = statements.FindIndex(s => s.StartsWith("DELETE FROM public.\"Payments\"", StringComparison.Ordinal));
        var subscriptions = statements.FindIndex(s => s.StartsWith("DELETE FROM public.\"Subscriptions\"", StringComparison.Ordinal));

        Assert.True(periods >= 0);
        Assert.True(periods < payments);
        Assert.True(payments < subscriptions);
        Assert.Contains("SELECT \"SubscriptionID\" FROM public.\"Subscriptions\" WHERE \"UserID\" = @userId", statements[periods], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Administrator_who_granted_premium_blocks_their_own_deletion_after_anonymisation()
    {
        const string granted = "SELECT COUNT(*) FROM public.\"SubscriptionPeriods\" WHERE \"GrantedByUserID\" = @userId";
        var session = new RecordingSession(isTrusted: true);
        session.Counts[granted] = 1;
        var executor = Executor(new FakeRetainedRecords(session));

        var failure = await Assert.ThrowsAsync<DeletionStepException>(
            () => executor.ExecuteAsync("RetainedRecords", Item(), CancellationToken.None));

        Assert.Equal("blocking_retention_reference", failure.FailureCode);
        Assert.Contains(granted, session.CountsAfterCommit);
        Assert.DoesNotContain(DeletionSql.AnonymizeStatements, statement => statement.Contains("GrantedByUserID", StringComparison.Ordinal));
    }

    [Fact]
    public void Proposed_subscription_payment_trigger_allows_anonymisation_only_after_the_payment_is_resolved()
    {
        // Read-only check of the proposed (not executed) FR-083 script against the deletion statements above.
        var sql = File.ReadAllText(Path.Combine(RepositoryRoot(), "Scripts", "ProposedFr083SubscriptionManagement.sql"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("(NEW.\"UserID\" IS DISTINCT FROM OLD.\"UserID\" AND NEW.\"UserID\" IS NOT NULL)", sql, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'payment_reference_required_until_resolved'", sql, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'payment_unresolved_cannot_be_deleted'", sql, StringComparison.Ordinal);
        Assert.Contains("RAISE EXCEPTION 'subscription_payment_requires_provider_verification'", sql, StringComparison.Ordinal);
        Assert.Contains("(OLD.\"Status\" = 'RefundPending' AND NEW.\"Status\" = 'Reversed')", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Configured_trusted_connection_is_used_for_retained_records()
    {
        var trusted = new SentinelTrustedDatabase();
        await using var fallback = InMemoryDb();
        var database = new TrustedRetainedRecordsDatabase(
            trusted,
            fallback,
            NullLogger<TrustedRetainedRecordsDatabase>.Instance);

        await Assert.ThrowsAsync<SentinelException>(() => database.BeginAsync(CancellationToken.None));
        Assert.Equal(1, trusted.BeginCalls);
    }

    [Fact]
    public void Trusted_login_check_rejects_any_other_login()
    {
        // Payment writes stay restricted to the trusted backend login; the API login and postgres are refused.
        NpgsqlTrustedDatabase.EnsureTrustedLogin("smartnutrition_trusted.oyfkgluxjnflnppkijyb");
        Assert.Throws<InvalidOperationException>(() => NpgsqlTrustedDatabase.EnsureTrustedLogin("smartnutrition_api.project"));
        Assert.Throws<InvalidOperationException>(() => NpgsqlTrustedDatabase.EnsureTrustedLogin("postgres.project"));
        Assert.Throws<InvalidOperationException>(() => NpgsqlTrustedDatabase.EnsureTrustedLogin(null));
    }

    [Fact]
    public void Payment_trigger_still_refuses_writes_from_any_session_but_the_trusted_backend()
    {
        // The fix changes only which login runs the step; the database rule itself is unchanged.
        var sql = File.ReadAllText(Path.Combine(RepositoryRoot(), "Scripts", "ApplyPaymentRecordLost.sql"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        var body = sql[sql.IndexOf("CREATE OR REPLACE FUNCTION public.protect_payment_write()", StringComparison.Ordinal)..];
        var check = body.IndexOf("IF NOT public.is_trusted_backend() THEN\n        RAISE EXCEPTION 'payment_writes_require_trusted_backend';", StringComparison.Ordinal);
        Assert.True(check > 0);
        Assert.True(check < body.IndexOf("TG_OP = 'DELETE'", StringComparison.Ordinal));
    }

    private static PostgresDeletionStepExecutor Executor(IRetainedRecordsDatabase retained) =>
        new(
            InMemoryDb(),
            RetentionPolicy.Production,
            new NoStorage(),
            new NoAuth(),
            retained,
            NullLogger<PostgresDeletionStepExecutor>.Instance);

    private static ApplicationDbContext InMemoryDb() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase("fr004-trusted-" + Guid.NewGuid())
            .Options);

    private static DeletionWorkItem Item() => new()
    {
        DeletionRequestId = Guid.Parse("9c1f3b2a-6d4e-4a8b-b2c7-1e5f0a9d3c11"),
        UserId = UserId,
        Status = "Processing",
        ReviewedForProcessing = true
    };

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SmartNutrition.csproj")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    private sealed class RecordingSession : IDeletionSqlSession
    {
        public RecordingSession(bool isTrusted) => IsTrusted = isTrusted;

        public bool IsTrusted { get; }
        public Dictionary<string, long> Counts { get; } = new(StringComparer.Ordinal);
        public Func<string, bool>? FailOn { get; init; }
        public List<string> Log { get; } = [];
        public List<string> WritesBeforeCommit { get; } = [];
        public List<string> CountsAfterCommit { get; } = [];
        public int Commits { get; private set; }
        public bool Disposed { get; private set; }

        public Task<long> CountAsync(string statement, Guid userId, CancellationToken cancellationToken)
        {
            Assert.Equal(UserId, userId);
            Log.Add(statement);
            if (Commits > 0)
            {
                CountsAfterCommit.Add(statement);
            }

            return Task.FromResult(Counts.TryGetValue(statement, out var count) ? count : 0);
        }

        public Task ExecuteAsync(string statement, Guid userId, CancellationToken cancellationToken)
        {
            Assert.Equal(UserId, userId);
            Assert.Equal(0, Commits);
            Log.Add(statement);
            if (FailOn?.Invoke(statement) == true)
            {
                throw new InvalidOperationException("payment_writes_require_trusted_backend");
            }

            WritesBeforeCommit.Add(statement);
            return Task.CompletedTask;
        }

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            Commits++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            if (Commits == 0)
            {
                // Rolled back: nothing from this attempt counts as written.
                WritesBeforeCommit.Clear();
            }

            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeRetainedRecords : IRetainedRecordsDatabase
    {
        private readonly Queue<RecordingSession> _sessions;

        public FakeRetainedRecords(params RecordingSession[] sessions) => _sessions = new(sessions);

        public Task<IDeletionSqlSession> BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IDeletionSqlSession>(_sessions.Dequeue());
    }

    private sealed class ThrowingRetainedRecords : IRetainedRecordsDatabase
    {
        private readonly Exception _exception;

        public ThrowingRetainedRecords(Exception exception) => _exception = exception;

        public Task<IDeletionSqlSession> BeginAsync(CancellationToken cancellationToken) => throw _exception;
    }

    private sealed class SentinelException : Exception;

    private sealed class SentinelTrustedDatabase : ITrustedDatabase
    {
        public int BeginCalls { get; private set; }

        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken)
        {
            BeginCalls++;
            throw new SentinelException();
        }
    }

    private sealed class NoStorage : IUserStorageCleanup
    {
        public Task DeletePrefixAsync(Guid userId, IReadOnlyCollection<string> objectPaths, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Storage is not part of RetainedRecords.");
    }

    private sealed class NoAuth : IUserAuthCleanup
    {
        public Task DeleteAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Auth is not part of RetainedRecords.");
    }
}
