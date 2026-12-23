using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Admin;

/// <summary>FR-077 Part 8C request: only the account to make manager. Any other property makes the request invalid (400).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminAssignClinicManagerRequest
{
    public Guid? ManagerUserId { get; init; }
}

/// <summary>
/// FR-077 Part 8C: a System Administrator makes an existing Clinic Administrator the manager of a clinic (replacing the
/// Part 8B placeholder, or another manager).
/// <list type="bullet">
/// <item>Only an existing, active account whose stored role is already ClinicAdmin is eligible. No role is ever
/// changed: anyone else is refused (409), unknown accounts are not found (404).</item>
/// <item>Only <c>Clinics.ManagerUserID</c> changes. The clinic's dietitians, appointments, payments, fee records and
/// BillingStartMonth (FR-071 to FR-075) are untouched; the clinic's fees follow the existing FR-075 rules.</item>
/// <item>The change and its audit entry (clinic.assign_manager, before and after manager) are saved together in one
/// transaction; if the entry cannot be recorded, the manager is not changed.</item>
/// <item>Assignments are serialized with <see cref="AssignmentLockKey"/> and the clinic row is locked.</item>
/// </list>
/// </summary>
public sealed class AdminClinicManagerAssignmentService
{
    public const long AssignmentLockKey = 770603;
    public const string AuditAction = "clinic.assign_manager";

    public static class Messages
    {
        public const string Forbidden = "Only an active System Administrator can assign clinic managers.";
        public const string Invalid = "Choose a clinic and a clinic administrator.";
        public const string ClinicNotFound = "This clinic was not found.";
        public const string UserNotFound = "This account was not found.";
        public const string NotClinicAdmin = "Only an account that already has the Clinic Administrator role can manage a clinic.";
        public const string Suspended = "This clinic administrator's account is suspended.";
        public const string AlreadyManager = "This clinic administrator already manages this clinic.";
        public const string Unavailable = "The clinic manager could not be changed right now. Nothing was changed. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly AdminAuditService _audit;

    public AdminClinicManagerAssignmentService(ITrustedDatabase trusted, AdminAuditService audit)
    {
        _trusted = trusted;
        _audit = audit;
    }

    public async Task<ClinicManagementResult<AdminClinicSummary>> AssignAsync(
        AdminActor actor,
        Guid clinicId,
        AdminAssignClinicManagerRequest? request,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            var relational = db.Database.IsRelational();
            if (relational)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({AssignmentLockKey})", cancellationToken);
            }

            // The role is checked before the input, so a non-admin learns nothing from validation messages.
            if (!await AdminAccountSuspensionService.IsActiveSystemAdminAsync(db, actor.UserId, cancellationToken))
            {
                return Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            if (clinicId == Guid.Empty)
            {
                errors["clinicId"] = ["Choose a clinic."];
            }

            if (request?.ManagerUserId is not { } managerId || managerId == Guid.Empty)
            {
                errors["managerUserId"] = ["Choose a clinic administrator."];
                managerId = Guid.Empty;
            }

            if (errors.Count > 0)
            {
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            var clinic = relational
                ? await db.Clinics.FromSqlInterpolated($"SELECT * FROM public.\"Clinics\" WHERE \"ClinicID\" = {clinicId} FOR UPDATE")
                    .SingleOrDefaultAsync(cancellationToken)
                : await db.Clinics.SingleOrDefaultAsync(item => item.ClinicID == clinicId, cancellationToken);
            if (clinic is null)
            {
                return Fail(ClinicManagementOutcome.NotFound, Messages.ClinicNotFound);
            }

            var target = await db.Users.AsNoTracking()
                .Where(user => user.UserID == managerId)
                .Select(user => new { user.UserID, user.FullName, user.Email, user.Role, user.AccountStatus })
                .SingleOrDefaultAsync(cancellationToken);
            if (target is null)
            {
                return Fail(ClinicManagementOutcome.NotFound, Messages.UserNotFound);
            }

            if (target.Role != DomainRules.Roles.ClinicAdmin)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.NotClinicAdmin);
            }

            if (target.AccountStatus != DomainRules.AccountStatuses.Active)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.Suspended);
            }

            if (clinic.ManagerUserID == target.UserID)
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.AlreadyManager);
            }

            var previousId = clinic.ManagerUserID;
            var previousAssigned = await db.Users.AsNoTracking()
                .AnyAsync(user => user.UserID == previousId && user.Role == DomainRules.Roles.ClinicAdmin, cancellationToken);
            clinic.ManagerUserID = target.UserID;

            // Saves the clinic change and the entry in one SaveChanges, inside this transaction.
            var audit = await _audit.RecordAsync(
                scope,
                actor,
                new AdminAuditEntryRequest(
                    AuditAction,
                    DomainRules.AdminAudit.Clinic,
                    clinic.ClinicID.ToString("D"),
                    new JsonObject
                    {
                        ["ManagerUserID"] = previousId.ToString("D"),
                        ["ManagerStatus"] = previousAssigned ? AdminClinicManagerStatuses.Assigned : AdminClinicManagerStatuses.Unassigned,
                    },
                    new JsonObject
                    {
                        ["ManagerUserID"] = target.UserID.ToString("D"),
                        ["ManagerStatus"] = AdminClinicManagerStatuses.Assigned,
                    }),
                cancellationToken);
            if (audit.Outcome != ClinicManagementOutcome.Ok)
            {
                // Never keep a change without its audit entry: the scope is disposed uncommitted.
                db.Entry(clinic).State = EntityState.Detached;
                return audit.Outcome == ClinicManagementOutcome.Forbidden
                    ? Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden)
                    : Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
            }

            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminClinicSummary>.Ok(new AdminClinicSummary
            {
                ClinicId = clinic.ClinicID,
                Name = clinic.ClinicName,
                Manager = new AdminClinicManager { UserId = target.UserID, DisplayName = target.FullName, Email = target.Email },
                ManagerStatus = AdminClinicManagerStatuses.Assigned,
            });
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException or DbUpdateException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    private static ClinicManagementResult<AdminClinicSummary> Fail(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ClinicManagementResult<AdminClinicSummary>.Fail(outcome, message, errors);
}
