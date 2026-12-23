using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;
using SmartNutrition.PlatformFees;

namespace SmartNutrition.Admin;

/// <summary>
/// FR-077 Part 8B request: only the clinic name and optional address. Any other property (ClinicID, ManagerUserID,
/// BillingStartMonth, fee or ownership fields) makes the request invalid (400) instead of being ignored.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminCreateClinicRequest
{
    public string? Name { get; init; }
    public string? Address { get; init; }
}

/// <summary>
/// The created clinic: what the clinic directory shows, plus the address and the billing start the database set. A new
/// clinic is always <see cref="AdminClinicManagerStatuses.Unassigned"/> (no manager is shown) until Part 8C assigns an
/// existing ClinicAdmin.
/// </summary>
public sealed class AdminClinicCreated
{
    public Guid ClinicId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Address { get; init; }

    /// <summary>Set by the database (FR-075, BR-081: the month after creation); never taken from the client.</summary>
    public DateOnly BillingStartMonth { get; init; }

    /// <summary>Always null for a new clinic: the placeholder administrator is not shown as its manager.</summary>
    public AdminClinicManager? Manager { get; init; }

    public string ManagerStatus { get; init; } = AdminClinicManagerStatuses.Unassigned;
}

/// <summary>
/// FR-077 Part 8B: a System Administrator creates a platform clinic through the trusted backend.
/// <list type="bullet">
/// <item>The name and address follow the FR-071 rules (<see cref="ClinicManagementService.Validate"/>).</item>
/// <item>A clinic whose normalized name AND normalized address both match an existing clinic is refused with 409
/// (<see cref="Normalize"/>; two missing addresses match), which also stops a repeated submission. Identical names at
/// different addresses are allowed. Creations are serialized with <see cref="CreationLockKey"/> so two requests cannot
/// both pass.</item>
/// <item>The server sets the ID. <c>ManagerUserID</c> is required by the schema (FR-071); until manager assignment
/// (Part 8C) it holds the acting System Administrator as a placeholder, and the clinic is shown as Unassigned. No role
/// is changed: an Admin is not a ClinicAdmin, so the FR-071 to FR-074 clinic screens and the FR-073
/// dietitian-assignment rules give nobody clinic access through it (the manager-based database policies already
/// admit every Admin through is_admin()).</item>
/// <item>BillingStartMonth is set by the FR-075 database trigger; fee records follow the existing FR-075 rules.</item>
/// <item>The clinic and its audit entry (clinic.create) are saved together in one transaction; if the entry cannot be
/// recorded, the clinic is not created.</item>
/// </list>
/// </summary>
public sealed class AdminClinicCreationService
{
    public const long CreationLockKey = 770602;
    public const string AuditAction = "clinic.create";

    public static class Messages
    {
        public const string Forbidden = "Only an active System Administrator can create clinics.";
        public const string Invalid = ClinicManagementService.Messages.Invalid;
        public const string Duplicate = "A clinic with this name and address already exists.";
        public const string Unavailable = "The clinic could not be created right now. Nothing was changed. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly AdminAuditService _audit;

    public AdminClinicCreationService(ITrustedDatabase trusted, AdminAuditService audit)
    {
        _trusted = trusted;
        _audit = audit;
    }

    public async Task<ClinicManagementResult<AdminClinicCreated>> CreateAsync(
        AdminActor actor,
        AdminCreateClinicRequest? request,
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
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({CreationLockKey})", cancellationToken);
            }

            // The role is checked before the input, so a non-admin learns nothing from validation messages.
            var admin = await db.Users.AsNoTracking()
                .Where(user => user.UserID == actor.UserId
                    && user.Role == DomainRules.Roles.Admin
                    && user.AccountStatus == DomainRules.AccountStatuses.Active)
                .Select(user => new { user.UserID })
                .SingleOrDefaultAsync(cancellationToken);
            if (admin is null)
            {
                return Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            var errors = ClinicManagementService.Validate(
                new UpdateClinicRequest { Name = request?.Name, Address = request?.Address }, out var name, out var address);
            if (errors.Count > 0)
            {
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            // Compared in the backend under the lock (two short columns per clinic), with the same normalization.
            var key = (Normalize(name), Normalize(address));
            var existing = await db.Clinics.AsNoTracking()
                .Select(clinic => new { clinic.ClinicName, clinic.Address })
                .ToListAsync(cancellationToken);
            if (existing.Any(clinic => (Normalize(clinic.ClinicName), Normalize(clinic.Address)) == key))
            {
                return Fail(ClinicManagementOutcome.Conflict, Messages.Duplicate);
            }

            var clinic = new Clinic { ClinicID = Guid.NewGuid(), ClinicName = name, Address = address, ManagerUserID = admin.UserID };
            db.Clinics.Add(clinic);

            // Saves the clinic and the entry in one SaveChanges, inside this transaction.
            var audit = await _audit.RecordAsync(
                scope,
                actor,
                new AdminAuditEntryRequest(
                    AuditAction,
                    DomainRules.AdminAudit.Clinic,
                    clinic.ClinicID.ToString("D"),
                    null,
                    new JsonObject
                    {
                        ["Name"] = name,
                        ["Address"] = address,
                        ["ManagerStatus"] = AdminClinicManagerStatuses.Unassigned,
                        ["PlaceholderManagerUserID"] = admin.UserID.ToString("D"),
                    }),
                cancellationToken);
            if (audit.Outcome != ClinicManagementOutcome.Ok)
            {
                // Never keep a clinic without its audit entry: the scope is disposed uncommitted.
                db.Entry(clinic).State = EntityState.Detached;
                return audit.Outcome == ClinicManagementOutcome.Forbidden
                    ? Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden)
                    : Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
            }

            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminClinicCreated>.Ok(new AdminClinicCreated
            {
                ClinicId = clinic.ClinicID,
                Name = clinic.ClinicName,
                Address = clinic.Address,
                BillingStartMonth = clinic.BillingStartMonth,
                Manager = null,
                ManagerStatus = AdminClinicManagerStatuses.Unassigned,
            });
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException or DbUpdateException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>Duplicate key: trimmed, inner whitespace collapsed to one space, case-insensitive; missing is empty.</summary>
    internal static string Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : Spaces.Replace(value.Trim(), " ").ToLower(CultureInfo.InvariantCulture);

    private static ClinicManagementResult<AdminClinicCreated> Fail(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ClinicManagementResult<AdminClinicCreated>.Fail(outcome, message, errors);
}
