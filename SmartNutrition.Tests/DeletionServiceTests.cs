using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Deletion;
using Xunit;

namespace SmartNutrition.Tests;

// FR-004 request/cancel/get lifecycle against an isolated InMemory database.
// These tests never touch a real account or enable permanent processing.
public class DeletionServiceTests
{
    private static readonly DateTimeOffset ClockNow = DateTimeOffset.Parse("2026-11-13T15:00:00Z");

    [Fact]
    public async Task Request_creates_a_pending_row_with_thirty_day_schedule()
    {
        var db = await FakeDeletionDatabase.CreateWithUserAsync();
        var service = CreateService(db);

        var result = await service.RequestAsync(db.UserId, CancellationToken.None);

        Assert.Equal(DeletionOutcome.Success, result.Outcome);
        Assert.NotNull(result.Value);
        Assert.Equal(DeletionRequestStatuses.Pending, result.Value.Status);
        Assert.False(result.Value.AlreadyRequested);
        Assert.Equal(ClockNow.UtcDateTime, result.Value.RequestedAt);
        Assert.Equal(ClockNow.UtcDateTime.AddDays(DeletionPolicy.WaitingDays), result.Value.ScheduledDeletionAt);
        Assert.Null(result.Value.CancelledAt);

        var rows = await db.ListRequestsAsync(db.UserId);
        Assert.Single(rows);
        Assert.Equal(DeletionRequestStatuses.Pending, rows[0].Status);
        Assert.True(rows[0].ReviewedForProcessing);
        Assert.Equal(db.UserId, rows[0].UserID);
    }

    [Fact]
    public async Task Get_returns_the_active_pending_request()
    {
        var db = await FakeDeletionDatabase.CreateWithUserAsync();
        var service = CreateService(db);
        var created = await service.RequestAsync(db.UserId, CancellationToken.None);

        var status = await service.GetActiveAsync(db.UserId, CancellationToken.None);

        Assert.Equal(DeletionOutcome.Success, status.Outcome);
        Assert.NotNull(status.Value);
        Assert.Equal(created.Value!.DeletionRequestId, status.Value.DeletionRequestId);
        Assert.Equal(DeletionRequestStatuses.Pending, status.Value.Status);
        Assert.Equal(created.Value.ScheduledDeletionAt, status.Value.ScheduledDeletionAt);
    }

    [Fact]
    public async Task Cancel_marks_pending_request_cancelled_and_account_stays()
    {
        var db = await FakeDeletionDatabase.CreateWithUserAsync();
        var service = CreateService(db);
        var created = await service.RequestAsync(db.UserId, CancellationToken.None);

        var cancelled = await service.CancelAsync(db.UserId, CancellationToken.None);

        Assert.Equal(DeletionOutcome.Success, cancelled.Outcome);
        Assert.NotNull(cancelled.Value);
        Assert.Equal(created.Value!.DeletionRequestId, cancelled.Value.DeletionRequestId);
        Assert.Equal(DeletionRequestStatuses.Cancelled, cancelled.Value.Status);
        Assert.Equal(ClockNow.UtcDateTime, cancelled.Value.CancelledAt);
        Assert.False(cancelled.Value.AlreadyRequested);

        var active = await service.GetActiveAsync(db.UserId, CancellationToken.None);
        Assert.Equal(DeletionOutcome.Success, active.Outcome);
        Assert.Null(active.Value);

        Assert.True(await db.UserExistsAsync(db.UserId));
        var rows = await db.ListRequestsAsync(db.UserId);
        Assert.Single(rows);
        Assert.Equal(DeletionRequestStatuses.Cancelled, rows[0].Status);
        Assert.Equal(db.UserId, rows[0].UserID);
    }

    [Fact]
    public async Task User_cannot_get_or_cancel_another_users_request()
    {
        var ownerDb = await FakeDeletionDatabase.CreateWithUserAsync();
        var otherDb = await FakeDeletionDatabase.CreateSecondUserAsync(ownerDb);
        var ownerService = CreateService(ownerDb);
        var otherService = CreateService(otherDb);

        var owned = await ownerService.RequestAsync(ownerDb.UserId, CancellationToken.None);
        Assert.Equal(DeletionOutcome.Success, owned.Outcome);

        var otherStatus = await otherService.GetActiveAsync(otherDb.UserId, CancellationToken.None);
        Assert.Equal(DeletionOutcome.Success, otherStatus.Outcome);
        Assert.Null(otherStatus.Value);

        var otherCancel = await otherService.CancelAsync(otherDb.UserId, CancellationToken.None);
        Assert.Equal(DeletionOutcome.NotCancellable, otherCancel.Outcome);

        var stillOwned = await ownerService.GetActiveAsync(ownerDb.UserId, CancellationToken.None);
        Assert.Equal(owned.Value!.DeletionRequestId, stillOwned.Value!.DeletionRequestId);
        Assert.Equal(DeletionRequestStatuses.Pending, stillOwned.Value.Status);

        var ownerRows = await ownerDb.ListRequestsAsync(ownerDb.UserId);
        Assert.Single(ownerRows);
        Assert.Equal(DeletionRequestStatuses.Pending, ownerRows[0].Status);
        Assert.Empty(await otherDb.ListRequestsAsync(otherDb.UserId));
    }

    [Fact]
    public async Task Repeated_cancel_is_safe_and_idempotent()
    {
        var db = await FakeDeletionDatabase.CreateWithUserAsync();
        var service = CreateService(db);
        var created = await service.RequestAsync(db.UserId, CancellationToken.None);

        var first = await service.CancelAsync(db.UserId, CancellationToken.None);
        var second = await service.CancelAsync(db.UserId, CancellationToken.None);

        Assert.Equal(DeletionOutcome.Success, first.Outcome);
        Assert.Equal(DeletionOutcome.Success, second.Outcome);
        Assert.Equal(created.Value!.DeletionRequestId, second.Value!.DeletionRequestId);
        Assert.Equal(DeletionRequestStatuses.Cancelled, second.Value.Status);
        Assert.True(second.Value.AlreadyRequested);
        Assert.Single(await db.ListRequestsAsync(db.UserId));
        Assert.Null((await service.GetActiveAsync(db.UserId, CancellationToken.None)).Value);
    }

    [Fact]
    public async Task Repeated_request_returns_existing_pending_without_a_second_row()
    {
        var db = await FakeDeletionDatabase.CreateWithUserAsync();
        var service = CreateService(db);

        var first = await service.RequestAsync(db.UserId, CancellationToken.None);
        var second = await service.RequestAsync(db.UserId, CancellationToken.None);

        Assert.Equal(DeletionOutcome.Success, first.Outcome);
        Assert.Equal(DeletionOutcome.Success, second.Outcome);
        Assert.Equal(first.Value!.DeletionRequestId, second.Value!.DeletionRequestId);
        Assert.True(second.Value.AlreadyRequested);
        Assert.Equal(DeletionRequestStatuses.Pending, second.Value.Status);
        Assert.Equal(first.Value.ScheduledDeletionAt, second.Value.ScheduledDeletionAt);
        Assert.Single(await db.ListRequestsAsync(db.UserId));
    }

    [Fact]
    public async Task After_cancel_a_new_request_starts_a_fresh_thirty_day_schedule()
    {
        var db = await FakeDeletionDatabase.CreateWithUserAsync();
        var firstClock = new FixedTimeProvider(ClockNow);
        var firstService = new DeletionService(db, firstClock);
        var first = await firstService.RequestAsync(db.UserId, CancellationToken.None);
        await firstService.CancelAsync(db.UserId, CancellationToken.None);

        var later = ClockNow.AddDays(2);
        var secondService = new DeletionService(db, new FixedTimeProvider(later));
        var second = await secondService.RequestAsync(db.UserId, CancellationToken.None);

        Assert.Equal(DeletionOutcome.Success, second.Outcome);
        Assert.False(second.Value!.AlreadyRequested);
        Assert.NotEqual(first.Value!.DeletionRequestId, second.Value.DeletionRequestId);
        Assert.Equal(later.UtcDateTime, second.Value.RequestedAt);
        Assert.Equal(later.UtcDateTime.AddDays(30), second.Value.ScheduledDeletionAt);
        Assert.Equal(2, (await db.ListRequestsAsync(db.UserId)).Count);
        Assert.Equal(
            DeletionRequestStatuses.Pending,
            (await secondService.GetActiveAsync(db.UserId, CancellationToken.None)).Value!.Status);
    }

    [Fact]
    public async Task Cancel_without_an_active_request_is_not_cancellable()
    {
        var db = await FakeDeletionDatabase.CreateWithUserAsync();
        var service = CreateService(db);

        var result = await service.CancelAsync(db.UserId, CancellationToken.None);

        Assert.Equal(DeletionOutcome.NotCancellable, result.Outcome);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Missing_account_cannot_request_deletion()
    {
        var db = await FakeDeletionDatabase.CreateEmptyAsync();
        var service = CreateService(db);

        var result = await service.RequestAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(DeletionOutcome.AccountMissing, result.Outcome);
    }

    private static DeletionService CreateService(FakeDeletionDatabase database) =>
        new(database, new FixedTimeProvider(ClockNow));

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class FakeDeletionDatabase : IUserDatabase
    {
        private readonly string _databaseName;

        private FakeDeletionDatabase(string databaseName) => _databaseName = databaseName;

        public Guid UserId { get; private set; }
        public bool IsConfigured => true;

        public static async Task<FakeDeletionDatabase> CreateWithUserAsync()
        {
            var database = new FakeDeletionDatabase(Guid.NewGuid().ToString("N"))
            {
                UserId = Guid.NewGuid()
            };
            await using var db = database.CreateContext();
            db.Users.Add(new User
            {
                UserID = database.UserId,
                FullName = "Deletion Tester",
                Email = "deletion@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return database;
        }

        public static async Task<FakeDeletionDatabase> CreateSecondUserAsync(FakeDeletionDatabase shared)
        {
            // Share the same InMemory store so ownership boundaries are asserted in one database.
            var other = new FakeDeletionDatabase(shared._databaseName)
            {
                UserId = Guid.NewGuid()
            };

            await using var db = other.CreateContext();
            db.Users.Add(new User
            {
                UserID = other.UserId,
                FullName = "Other Tester",
                Email = "other-deletion@example.test",
                Role = "User",
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return other;
        }

        public static Task<FakeDeletionDatabase> CreateEmptyAsync() =>
            Task.FromResult(new FakeDeletionDatabase(Guid.NewGuid().ToString("N"))
            {
                UserId = Guid.NewGuid()
            });

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public async Task<bool> UserExistsAsync(Guid userId)
        {
            await using var db = CreateContext();
            return await db.Users.AsNoTracking().AnyAsync(user => user.UserID == userId);
        }

        public async Task<List<AccountDeletionRequest>> ListRequestsAsync(Guid userId)
        {
            await using var db = CreateContext();
            return await db.AccountDeletionRequests.AsNoTracking()
                .Where(request => request.UserID == userId)
                .OrderBy(request => request.RequestedAt)
                .ToListAsync();
        }

        private ApplicationDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_databaseName)
                .Options;
            return new ApplicationDbContext(options);
        }
    }
}
