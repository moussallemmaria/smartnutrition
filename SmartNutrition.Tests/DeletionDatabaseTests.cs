using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

public class DeletionDatabaseTests
{
    [Fact]
    public void Claim_sql_locks_one_due_request_and_skips_unreviewed_rows()
    {
        Assert.Contains("FOR UPDATE SKIP LOCKED", DeletionSql.Claim, StringComparison.Ordinal);
        Assert.Contains("'Pending'", DeletionSql.Claim, StringComparison.Ordinal);
        Assert.Contains("'Failed'", DeletionSql.Claim, StringComparison.Ordinal);
        Assert.Contains("'Processing'", DeletionSql.Claim, StringComparison.Ordinal);
        Assert.Contains("INTERVAL '1 hour'", DeletionSql.Claim, StringComparison.Ordinal);
        Assert.DoesNotContain("Unreviewed", DeletionSql.Claim, StringComparison.Ordinal);
        Assert.Contains("\"UserID\" IS NOT NULL", DeletionSql.Claim, StringComparison.Ordinal);
    }

    [Fact]
    public void Delete_statements_remove_children_before_parents_and_leave_shared_rows()
    {
        var personal = string.Join('\n', DeletionSql.PersonalStatements);
        int At(string table) => personal.IndexOf("DELETE FROM public.\"" + table + "\"", StringComparison.Ordinal);
        Assert.True(At("FoodPhotoAnalyses") < At("FoodLogs"));
        Assert.True(At("PlanQuestionnaires") < At("MealPlans"));
        Assert.True(At("FoodLogItems") < At("FoodLogs"));
        var storageRows = string.Join('\n', DeletionSql.StorageRowStatements);
        int StorageAt(string table) => storageRows.IndexOf("DELETE FROM public.\"" + table + "\"", StringComparison.Ordinal);
        Assert.True(StorageAt("MediaFiles") < StorageAt("BodyPhotoStorageCleanups"));
        Assert.True(StorageAt("BodyPhotoStorageCleanups") < StorageAt("BodyAssessments"));
        Assert.Contains("BodyPhotoStorageCleanups", DeletionOrder.PersonalTables, StringComparer.Ordinal);
        Assert.DoesNotContain("SubscriptionPlans", personal, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Clinics\"", personal, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Dietitians\"", personal, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Foods\"", personal, StringComparison.Ordinal);
        Assert.Contains("\"ProviderReference\" = NULL", DeletionSql.AnonymizeStatements[1], StringComparison.Ordinal);
        Assert.Contains("MedicalConditions", DeletionSql.DeleteHeldStatements[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Billing_anonymisation_clears_every_payment_reference_and_waits_for_unresolved_deposits()
    {
        // FR-069 decision 1: UserID, ProviderReference and ReversalReference are all cleared.
        var payments = Assert.Single(
            DeletionSql.AnonymizeStatements,
            statement => statement.Contains("public.\"Payments\"", StringComparison.Ordinal));
        Assert.Contains("\"UserID\" = NULL", payments, StringComparison.Ordinal);
        Assert.Contains("\"ProviderReference\" = NULL", payments, StringComparison.Ordinal);
        Assert.Contains("\"ReversalReference\" = NULL", payments, StringComparison.Ordinal);

        // FR-069 decision 2: Pending and RefundPending appointment deposits of this user block it.
        var unresolved = DeletionSql.UnresolvedDepositCount;
        Assert.StartsWith("SELECT COUNT(*) FROM public.\"Payments\"", unresolved, StringComparison.Ordinal);
        Assert.Contains("\"UserID\" = @userId", unresolved, StringComparison.Ordinal);
        // FR-083: Pending or RefundPending subscription payments block it too.
        Assert.Contains("\"Purpose\" IN ('AppointmentDeposit', 'Subscription')", unresolved, StringComparison.Ordinal);
        Assert.Contains("\"Status\" IN ('Pending', 'RefundPending')", unresolved, StringComparison.Ordinal);
        Assert.DoesNotContain("UPDATE", unresolved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DELETE", unresolved, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Fingerprint_does_not_store_the_user_id()
    {
        var userId = Guid.Parse("11111111-1111-1111-1111-111111111111");

        var fingerprint = DeletionSubjectFingerprint.For(userId);

        Assert.Equal(64, fingerprint.Length);
        Assert.Equal(fingerprint, DeletionSubjectFingerprint.For(userId));
        Assert.DoesNotContain(userId.ToString(), fingerprint, StringComparison.OrdinalIgnoreCase);
        Assert.False(DeletedAccountAccess.AllowsProtectedData(true, DeletionRequestStatuses.Completed));
        Assert.True(DeletedAccountAccess.AllowsProtectedData(true, DeletionRequestStatuses.Pending));
    }

    [Fact]
    public async Task Disabled_gate_does_not_open_a_database_connection()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused")
            .Options;
        await using var database = new ApplicationDbContext(options);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Deletion:PermanentProcessingEnabled"] = "false"
        }).Build();
        var queue = new PostgresDeletionWorkQueue(
            database,
            new ConfigurationDeletionProcessingGate(
                Options.Create(new DeletionProcessingOptions { PermanentProcessingEnabled = false }),
                configuration,
                new HostEnvironmentStub("Development")));

        var claimed = await queue.ClaimDueAsync(DateTimeOffset.Parse("2026-12-01T00:00:00Z"), CancellationToken.None);

        Assert.Empty(claimed);
    }

    [Fact]
    public async Task Storage_folder_delete_removes_only_the_listed_user_objects()
    {
        var handler = new ListHandler();
        var userId = Guid.NewGuid();
        var deleter = new SupabaseStorageObjectDeleter(handler, new Uri("https://isolated.example.test/"), "isolated-server-admin-key");

        await deleter.DeleteUserFolderAsync(userId, CancellationToken.None);

        Assert.Equal(userId + "/front.jpg", handler.DeletedPath);
    }

    [Fact]
    public async Task Completion_mailer_runs_before_the_request_is_marked_completed()
    {
        var mailer = new CountingMailer();
        var account = new DisposableAccount { RequestId = Guid.NewGuid(), UserId = Guid.NewGuid(), AuditUserId = Guid.NewGuid() };
        var queue = new AtomicDeletionQueue(
        [
            new QueuedDeletion
            {
                DeletionRequestId = account.RequestId,
                UserId = account.UserId,
                Status = DeletionRequestStatuses.Pending,
                ReviewedForProcessing = true,
                ScheduledDeletionAt = DateTime.Parse("2026-12-01T00:00:00Z").ToUniversalTime()
            }
        ]);
        var processor = new DeletionProcessor(
            new OpenGate(),
            queue,
            new RetentionAwareStepExecutor(
                account,
                DeletionRetention.Isolated(RetentionDisposition.Delete, RetentionDisposition.Delete, RetentionDisposition.Delete),
                new QuietStorage(),
                new QuietAuth()),
            mailer);

        var result = await processor.RunOnceAsync(DateTimeOffset.Parse("2026-12-01T00:00:00Z"), CancellationToken.None);

        Assert.Equal(1, result.Completed);
        Assert.Equal(1, mailer.Calls);
        Assert.False(mailer.Sent);
        Assert.Equal(DeletionRequestStatuses.Completed, queue.StatusOf(account.RequestId));
    }

    private sealed class OpenGate : IDeletionProcessingGate
    {
        public bool PermanentProcessingEnabled => true;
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

    private sealed class CountingMailer : IDeletionCompletionMailer
    {
        public int Calls { get; private set; }
        public bool Sent { get; private set; }

        public Task<bool> TrySendAsync(Guid deletionRequestId, string? recipientEmail, CancellationToken cancellationToken)
        {
            Calls++;
            Sent = false;
            return Task.FromResult(false);
        }
    }

    private sealed class ListHandler : HttpMessageHandler
    {
        public string? DeletedPath { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[{\"name\":\"front.jpg\"}]", Encoding.UTF8, "application/json")
                });
            }

            DeletedPath = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath)
                .Replace("/storage/v1/object/nutrition-photos/", "", StringComparison.Ordinal);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }

    private sealed class HostEnvironmentStub : IHostEnvironment
    {
        public HostEnvironmentStub(string name) => EnvironmentName = name;
        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
