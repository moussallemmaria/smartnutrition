using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Account;

namespace SmartNutrition.Deletion;

public enum DeletionOutcome
{
    Success,
    AccountMissing,
    NotRegularUser,
    NotCancellable
}

public sealed class DeletionResult
{
    private DeletionResult(DeletionOutcome outcome, DeletionResponse? value)
    {
        Outcome = outcome;
        Value = value;
    }

    public DeletionOutcome Outcome { get; }
    public DeletionResponse? Value { get; }

    public static DeletionResult Success(DeletionResponse? value) => new(DeletionOutcome.Success, value);
    public static DeletionResult Fail(DeletionOutcome outcome) => new(outcome, null);
}

// FR-004. The signed-in user submits or cancels a request. This service does not
// delete personal data. That waits on Deletion:PermanentProcessingEnabled.
public sealed class DeletionService
{
    private readonly IUserDatabase _database;
    private readonly TimeProvider _clock;

    public DeletionService(IUserDatabase database, TimeProvider clock)
    {
        _database = database;
        _clock = clock;
    }

    public async Task<DeletionResult> GetActiveAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var user = await RequireUserAsync(scope.Db, userId, cancellationToken);
        if (user.Outcome != DeletionOutcome.Success)
        {
            return DeletionResult.Fail(user.Outcome);
        }

        var active = await ActiveRequestAsync(scope.Db, userId, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return DeletionResult.Success(active is null ? null : ToResponse(active, alreadyRequested: false));
    }

    public async Task<DeletionResult> RequestAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;
        var user = await RequireUserAsync(db, userId, cancellationToken);
        if (user.Outcome != DeletionOutcome.Success)
        {
            return DeletionResult.Fail(user.Outcome);
        }

        var active = await ActiveRequestAsync(db, userId, cancellationToken);
        if (active is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return DeletionResult.Success(ToResponse(active, alreadyRequested: true));
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var incoming = new AccountDeletionRequest
        {
            DeletionRequestID = Guid.NewGuid(),
            UserID = userId,
            RequestedAt = now,
            SubjectFingerprint = DeletionSubjectFingerprint.For(userId),
            Status = DeletionRequestStatuses.Pending,
            ScheduledDeletionAt = DeletionPolicy.ScheduleDeletion(now),
            ReviewedForProcessing = true
        };
        db.AccountDeletionRequests.Add(incoming);
        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return DeletionResult.Success(ToResponse(incoming, alreadyRequested: false));
    }

    public async Task<DeletionResult> CancelAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;
        var user = await RequireUserAsync(db, userId, cancellationToken);
        if (user.Outcome != DeletionOutcome.Success)
        {
            return DeletionResult.Fail(user.Outcome);
        }

        var owned = await db.AccountDeletionRequests
            .Where(request => request.UserID == userId)
            .ToListAsync(cancellationToken);
        var cancellable = DeletionPolicy.SelectCancellable(owned, userId);
        if (cancellable is null)
        {
            var cancelled = owned
                .Where(request => request.Status == DeletionRequestStatuses.Cancelled)
                .OrderByDescending(request => request.CancelledAt)
                .FirstOrDefault();
            await scope.CommitAsync(cancellationToken);
            return cancelled is null
                ? DeletionResult.Fail(DeletionOutcome.NotCancellable)
                : DeletionResult.Success(ToResponse(cancelled, alreadyRequested: true));
        }

        if (!DeletionPolicy.TryCancel(cancellable, _clock.GetUtcNow().UtcDateTime))
        {
            return DeletionResult.Fail(DeletionOutcome.NotCancellable);
        }

        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return DeletionResult.Success(ToResponse(cancellable, alreadyRequested: false));
    }

    private static async Task<DeletionResult> RequireUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            return DeletionResult.Fail(DeletionOutcome.AccountMissing);
        }

        if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return DeletionResult.Fail(DeletionOutcome.NotRegularUser);
        }

        return DeletionResult.Success(new DeletionResponse
        {
            DeletionRequestId = Guid.Empty,
            RequestedAt = DateTime.UnixEpoch,
            Status = DeletionRequestStatuses.Pending
        });
    }

    private static async Task<AccountDeletionRequest?> ActiveRequestAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var active = DeletionRequestStatuses.Active;
        return await db.AccountDeletionRequests
            .Where(request => request.UserID == userId && active.Contains(request.Status))
            .OrderBy(request => request.RequestedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public static DeletionResponse ToResponse(AccountDeletionRequest request, bool alreadyRequested) => new()
    {
        DeletionRequestId = request.DeletionRequestID,
        RequestedAt = request.RequestedAt,
        Status = request.Status,
        ScheduledDeletionAt = request.ScheduledDeletionAt,
        CancelledAt = request.CancelledAt,
        AlreadyRequested = alreadyRequested
    };
}
