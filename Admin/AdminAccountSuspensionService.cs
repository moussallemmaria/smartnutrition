using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.PlatformFees;

namespace SmartNutrition.Admin;

/// <summary>
/// FR-077 Part 6B: whether the suspend and reactivate endpoints are served. Off until Part 6C enforces suspended-account
/// restrictions everywhere; while off both endpoints answer 404 and never reach the database. Set only in Program.cs.
/// </summary>
public sealed record AdminAccountSuspensionGate(bool Enabled);

public sealed record AdminAccountStatusChange(Guid UserId, string Role, string AccountStatus, DateTime? SuspendedAt, Guid? SuspendedByUserId);

/// <summary>
/// FR-077 Part 6A: suspends and reactivates accounts (BR-108 to BR-110) with the self-suspension and
/// last-active-Admin rules. Served by AdminAccountStatusController only when <see cref="AdminAccountSuspensionGate"/> is on.
/// The acting administrator comes only from <see cref="AdminActor"/>; the role is never changed; every change is
/// recorded in the audit log in the same trusted transaction. The database enforces the same rules again
/// (Scripts/ApplyAdminSuspensionSafeguards.sql) with the same advisory lock key.
/// </summary>
public sealed class AdminAccountSuspensionService
{
    /// <summary>The transaction advisory lock that serializes suspensions (same key as the database trigger).</summary>
    public const long SuspensionLockKey = 770601;

    public static class Messages
    {
        public const string Forbidden = "Only an active System Administrator can change account status.";
        public const string NotFound = "That account does not exist.";
        public const string InvalidTarget = "Choose a valid account.";
        public const string Self = "You cannot suspend your own account.";
        public const string LastAdmin = "This is the last active System Administrator; it cannot be suspended.";
        public const string AlreadySuspended = "This account is already suspended.";
        public const string NotSuspended = "This account is not suspended.";
        public const string Busy = "Another account change is in progress. Try again.";
        public const string Unavailable = "Account status is unavailable. Nothing was changed.";
    }

    /// <summary>Database refusal codes (Scripts/ApplyUserAccountSuspension.sql and ApplyAdminSuspensionSafeguards.sql).</summary>
    public static class DatabaseCodes
    {
        public const string Self = "account_cannot_suspend_self";
        public const string LastAdmin = "account_last_active_admin";
        public const string RequiresSystemAdministrator = "account_status_requires_system_administrator";
        public const string Fixed = "account_suspension_is_fixed";
    }

    private const string SerializationFailure = "40001";
    private const string DeadlockDetected = "40P01";

    private readonly ITrustedDatabase _trusted;
    private readonly AdminAuditService _audit;
    private readonly TimeProvider _clock;

    public AdminAccountSuspensionService(ITrustedDatabase trusted, AdminAuditService audit, TimeProvider clock)
    {
        _trusted = trusted;
        _audit = audit;
        _clock = clock;
    }

    public Task<ClinicManagementResult<AdminAccountStatusChange>> SuspendAsync(AdminActor actor, Guid userId, CancellationToken cancellationToken) =>
        ChangeAsync(actor, userId, suspend: true, cancellationToken);

    public Task<ClinicManagementResult<AdminAccountStatusChange>> ReactivateAsync(AdminActor actor, Guid userId, CancellationToken cancellationToken) =>
        ChangeAsync(actor, userId, suspend: false, cancellationToken);

    private async Task<ClinicManagementResult<AdminAccountStatusChange>> ChangeAsync(
        AdminActor actor,
        Guid userId,
        bool suspend,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return ClinicManagementResult<AdminAccountStatusChange>.Fail(
                ClinicManagementOutcome.Invalid,
                Messages.InvalidTarget,
                new Dictionary<string, string[]> { ["userId"] = [Messages.InvalidTarget] });
        }

        if (!_trusted.IsConfigured)
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            var relational = db.Database.IsRelational();

            // One suspension or reactivation at a time, platform-wide; the database trigger takes the same lock.
            if (relational)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({SuspensionLockKey})", cancellationToken);
            }

            if (!await IsActiveSystemAdminAsync(db, actor.UserId, cancellationToken))
            {
                return Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            if (suspend && userId == actor.UserId)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.Self);
            }

            var target = await db.Users.SingleOrDefaultAsync(user => user.UserID == userId, cancellationToken);
            if (target is null)
            {
                return Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
            }

            var before = target.AccountStatus;
            if (suspend && before == DomainRules.AccountStatuses.Suspended)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.AlreadySuspended);
            }

            if (!suspend && before != DomainRules.AccountStatuses.Suspended)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.NotSuspended);
            }

            if (suspend && target.Role == DomainRules.Roles.Admin
                && await CountOtherActiveAdminsAsync(db, target.UserID, relational, cancellationToken) == 0)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.LastAdmin);
            }

            await PlatformFeeActorSession.DeclareSystemAdminAsync(db, actor.UserId, cancellationToken);
            var role = target.Role;
            if (suspend)
            {
                // The database replaces both with now() and the declared actor.
                target.AccountStatus = DomainRules.AccountStatuses.Suspended;
                target.SuspendedAt = _clock.GetUtcNow().UtcDateTime;
                target.SuspendedByUserID = actor.UserId;
            }
            else
            {
                target.AccountStatus = DomainRules.AccountStatuses.Active;
                target.SuspendedAt = null;
                target.SuspendedByUserID = null;
            }

            await db.SaveChangesAsync(cancellationToken);
            if (relational)
            {
                await db.Entry(target).ReloadAsync(cancellationToken);
            }

            var audit = await _audit.RecordAsync(
                scope,
                actor,
                new AdminAuditEntryRequest(
                    suspend ? "user.suspend" : "user.reactivate",
                    DomainRules.AdminAudit.User,
                    target.UserID.ToString("D"),
                    new JsonObject { ["AccountStatus"] = before, ["Role"] = role },
                    new JsonObject { ["AccountStatus"] = target.AccountStatus, ["Role"] = target.Role }),
                cancellationToken);
            if (audit.Outcome != ClinicManagementOutcome.Ok)
            {
                // Never keep a change without its audit entry: the scope is disposed uncommitted.
                return Fail(audit.Outcome == ClinicManagementOutcome.Forbidden ? ClinicManagementOutcome.Forbidden : ClinicManagementOutcome.Unavailable,
                    audit.Outcome == ClinicManagementOutcome.Forbidden ? Messages.Forbidden : Messages.Unavailable);
            }

            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminAccountStatusChange>.Ok(new AdminAccountStatusChange(
                target.UserID, target.Role, target.AccountStatus,
                target.SuspendedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null,
                target.SuspendedByUserID));
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException postgres)
        {
            return FromDatabase(postgres);
        }
        catch (PostgresException postgres)
        {
            return FromDatabase(postgres);
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException)
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    /// <summary>The stored role is Admin and the account is not suspended (a suspended Admin cannot act).</summary>
    internal static Task<bool> IsActiveSystemAdminAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().AnyAsync(
            user => user.UserID == userId
                && user.Role == DomainRules.Roles.Admin
                && user.AccountStatus == DomainRules.AccountStatuses.Active,
            cancellationToken);

    internal static async Task<int> CountOtherActiveAdminsAsync(ApplicationDbContext db, Guid targetId, bool relational, CancellationToken cancellationToken)
    {
        if (!relational)
        {
            return await db.Users.AsNoTracking().CountAsync(
                user => user.Role == DomainRules.Roles.Admin && user.AccountStatus == DomainRules.AccountStatuses.Active && user.UserID != targetId,
                cancellationToken);
        }

        // Row-lock the other active administrators so a concurrent suspension of one of them waits (or, under
        // REPEATABLE READ, fails) instead of both succeeding.
        var locked = await db.Database.SqlQuery<Guid>(
                $"""SELECT "UserID" AS "Value" FROM public."Users" WHERE "Role" = 'Admin' AND "AccountStatus" = 'Active' AND "UserID" <> {targetId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return locked.Count;
    }

    private static ClinicManagementResult<AdminAccountStatusChange> FromDatabase(PostgresException postgres) => postgres switch
    {
        { MessageText: DatabaseCodes.Self } => Fail(ClinicManagementOutcome.Conflict, Messages.Self),
        { MessageText: DatabaseCodes.LastAdmin } => Fail(ClinicManagementOutcome.Conflict, Messages.LastAdmin),
        { MessageText: DatabaseCodes.Fixed } => Fail(ClinicManagementOutcome.Conflict, Messages.AlreadySuspended),
        { MessageText: DatabaseCodes.RequiresSystemAdministrator } => Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden),
        { SqlState: SerializationFailure or DeadlockDetected } => Fail(ClinicManagementOutcome.Conflict, Messages.Busy),
        _ => Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable),
    };

    private static ClinicManagementResult<AdminAccountStatusChange> Fail(ClinicManagementOutcome outcome, string message) =>
        ClinicManagementResult<AdminAccountStatusChange>.Fail(outcome, message);
}
