using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;

using SmartNutrition.Models.Clinics;

namespace SmartNutrition.Clinics;

public enum ClinicManagementOutcome
{
    Ok,
    Invalid,
    Forbidden,
    NotFound,
    Unavailable,

    /// <summary>FR-072: the request conflicts with the current state (already in the clinic, or removal blocked).</summary>
    Conflict,
}

public sealed record ClinicManagementResult<T>(ClinicManagementOutcome Outcome, T? Value, string? Message, IReadOnlyDictionary<string, string[]>? Errors = null)
    where T : class
{
    public static ClinicManagementResult<T> Ok(T value) => new(ClinicManagementOutcome.Ok, value, null);

    public static ClinicManagementResult<T> Fail(ClinicManagementOutcome outcome, string message, IReadOnlyDictionary<string, string[]>? errors = null) =>
        new(outcome, null, message, errors);
}

/// <summary>
/// FR-071 Clinic Management. A clinic administrator (stored role <c>ClinicAdmin</c>) sees and edits only the clinics
/// whose <c>ManagerUserID</c> is their own account. Every query is filtered by that owner in the backend; a clinic
/// that is not theirs gets the same 404 as one that does not exist. Other roles are refused. Reads and writes use
/// the trusted login, as FR-070 does, with the ownership filter in every statement.
/// </summary>
public sealed class ClinicManagementService
{
    public const int NameMinLength = 2;
    public const int NameMaxLength = 160;
    public const int AddressMaxLength = 300;
    public const int MaxClients = 200;

    public static class Messages
    {
        public const string Forbidden = "Clinic management is available to clinic administrators.";
        public const string NotFound = "This clinic was not found.";
        public const string Invalid = "Check the clinic details.";
        public const string Unavailable = "Clinic management is temporarily unavailable. Please try again shortly.";
        public const string NameRequired = "Enter the clinic name.";
        public const string NameLength = "The clinic name must be 2 to 160 characters.";
        public const string AddressLength = "The address can be at most 300 characters.";
        public const string ControlCharacters = "Remove line breaks and special control characters.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;

    public ClinicManagementService(ITrustedDatabase trusted, TimeProvider clock)
    {
        _trusted = trusted;
        _clock = clock;
    }

    /// <summary>The clinics this administrator manages (possibly none), ordered by name.</summary>
    public async Task<ClinicManagementResult<ManagedClinicsResponse>> ListAsync(Guid viewerId, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<ManagedClinicsResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        if (!await IsClinicAdminAsync(db, viewerId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<ManagedClinicsResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
        }

        var clinics = await Owned(db, viewerId)
            .OrderBy(item => item.ClinicName)
            .ThenBy(item => item.ClinicID)
            .Select(item => new ManagedClinicSummary { ClinicId = item.ClinicID, Name = item.ClinicName, Address = item.Address })
            .ToListAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<ManagedClinicsResponse>.Ok(new ManagedClinicsResponse { Clinics = clinics });
    }

    /// <summary>One managed clinic with its overview counts, all computed from stored records.</summary>
    public async Task<ClinicManagementResult<ClinicDashboardResponse>> GetAsync(Guid viewerId, Guid clinicId, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<ClinicDashboardResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        if (!await IsClinicAdminAsync(db, viewerId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<ClinicDashboardResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
        }

        var clinic = await Owned(db, viewerId).FirstOrDefaultAsync(item => item.ClinicID == clinicId, cancellationToken);
        if (clinic is null)
        {
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<ClinicDashboardResponse>.Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
        }

        var overview = await OverviewAsync(db, clinic.ClinicID, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<ClinicDashboardResponse>.Ok(new ClinicDashboardResponse
        {
            Clinic = Info(clinic),
            Overview = overview,
        });
    }

    /// <summary>
    /// The clinic's clients: accounts with an appointment recorded for this clinic (FR-073 stored ownership), or
    /// an active assignment with a dietitian currently in the clinic (a current relationship, flagged separately). Names and appointment counts only; no email, profile or health data is returned.
    /// </summary>
    public async Task<ClinicManagementResult<ClinicClientsResponse>> ListClientsAsync(Guid viewerId, Guid clinicId, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<ClinicClientsResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        if (!await IsClinicAdminAsync(db, viewerId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<ClinicClientsResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
        }

        if (!await Owned(db, viewerId).AnyAsync(item => item.ClinicID == clinicId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<ClinicClientsResponse>.Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
        }

        var dietitianIds = await db.Dietitians.AsNoTracking()
            .Where(item => item.ClinicID == clinicId)
            .Select(item => item.DietitianID)
            .ToListAsync(cancellationToken);
        // FR-073: appointments by the clinic recorded at booking, never by the dietitian's current clinic.
        // Unresolved appointments (booked before ownership was recorded) belong to no clinic.
        var appointments = await db.Appointments.AsNoTracking()
            .Where(item => item.UserID != null && item.ClinicID == clinicId)
            .Select(item => new { UserID = item.UserID!.Value, item.DietitianID, item.StartsAt, item.Status })
            .ToListAsync(cancellationToken);
        // Current relationships: active assignments with dietitians who are in the clinic now.
        var assignments = dietitianIds.Count == 0
            ? []
            : await db.ClientAssignments.AsNoTracking()
                .Where(item => item.Status == "Active" && dietitianIds.Contains(item.DietitianID))
                .Select(item => new { item.UserID, item.DietitianID })
                .ToListAsync(cancellationToken);

        var clientIds = appointments.Select(item => item.UserID).Concat(assignments.Select(item => item.UserID)).Distinct().ToList();
        var nameIds = clientIds.Concat(dietitianIds).Concat(appointments.Select(item => item.DietitianID)).Distinct().ToList();
        var names = nameIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking()
                .Where(item => nameIds.Contains(item.UserID))
                .ToDictionaryAsync(item => item.UserID, item => item.FullName, cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var now = _clock.GetUtcNow().UtcDateTime;
        var items = clientIds
            .Where(names.ContainsKey)
            .Select(id =>
            {
                var own = appointments.Where(item => item.UserID == id).ToList();
                var dietitians = own.Select(item => item.DietitianID)
                    .Concat(assignments.Where(item => item.UserID == id).Select(item => item.DietitianID))
                    .Distinct()
                    .Select(dietitian => names.GetValueOrDefault(dietitian))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name!)
                    .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                var assigned = assignments.Where(item => item.UserID == id)
                    .Select(item => names.GetValueOrDefault(item.DietitianID))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name!)
                    .Distinct()
                    .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
                var upcoming = own.Where(item => item.Status == "Booked" && item.StartsAt >= now).ToList();
                var past = own.Where(item => item.StartsAt < now).ToList();
                return new ClinicClientSummary
                {
                    ClientId = id,
                    Name = names[id],
                    DietitianNames = dietitians,
                    AssignedDietitianNames = assigned,
                    HasCurrentAssignment = assigned.Count > 0,
                    AppointmentCount = own.Count,
                    UpcomingBookedAppointmentCount = upcoming.Count,
                    NextAppointmentAt = upcoming.Count == 0 ? null : upcoming.Min(item => item.StartsAt),
                    LastAppointmentAt = past.Count == 0 ? null : past.Max(item => item.StartsAt),
                };
            })
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.ClientId)
            .ToList();

        return ClinicManagementResult<ClinicClientsResponse>.Ok(new ClinicClientsResponse
        {
            ClinicId = clinicId,
            Items = items.Take(MaxClients).ToList(),
            Truncated = items.Count > MaxClients,
        });
    }

    /// <summary>Changes the name and address of a managed clinic. The manager cannot be changed here.</summary>
    public async Task<ClinicManagementResult<ClinicInfoResponse>> UpdateAsync(
        Guid viewerId,
        Guid clinicId,
        UpdateClinicRequest? request,
        CancellationToken cancellationToken)
    {
        var errors = Validate(request, out var name, out var address);
        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<ClinicInfoResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        // Role and ownership come first, so a caller who may not manage the clinic learns nothing from validation.
        if (!await IsClinicAdminAsync(db, viewerId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<ClinicInfoResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
        }

        var clinic = await db.Clinics
            .FirstOrDefaultAsync(item => item.ClinicID == clinicId && item.ManagerUserID == viewerId, cancellationToken);
        if (clinic is null)
        {
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<ClinicInfoResponse>.Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
        }

        if (errors.Count > 0)
        {
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<ClinicInfoResponse>.Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
        }

        clinic.ClinicName = name!;
        clinic.Address = address;
        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<ClinicInfoResponse>.Ok(Info(clinic));
    }

    /// <summary>Trims the values and checks them; returns field errors keyed by the request property name.</summary>
    public static Dictionary<string, string[]> Validate(UpdateClinicRequest? request, out string? name, out string? address)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        name = request?.Name?.Trim();
        address = string.IsNullOrWhiteSpace(request?.Address) ? null : request!.Address!.Trim();

        if (string.IsNullOrEmpty(name))
        {
            errors["name"] = [Messages.NameRequired];
        }
        else if (name.Length < NameMinLength || name.Length > NameMaxLength)
        {
            errors["name"] = [Messages.NameLength];
        }
        else if (name.Any(char.IsControl))
        {
            errors["name"] = [Messages.ControlCharacters];
        }

        if (address is not null)
        {
            if (address.Length > AddressMaxLength)
            {
                errors["address"] = [Messages.AddressLength];
            }
            else if (address.Any(char.IsControl))
            {
                errors["address"] = [Messages.ControlCharacters];
            }
        }

        return errors;
    }

    internal static async Task<bool> IsClinicAdminAsync(ApplicationDbContext db, Guid viewerId, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .AnyAsync(item => item.UserID == viewerId && item.Role == DomainRules.Roles.ClinicAdmin, cancellationToken);

    internal static IQueryable<Clinic> Owned(ApplicationDbContext db, Guid viewerId) =>
        db.Clinics.AsNoTracking().Where(item => item.ManagerUserID == viewerId);

    private async Task<ClinicOverview> OverviewAsync(ApplicationDbContext db, Guid clinicId, CancellationToken cancellationToken)
    {
        var dietitians = await db.Dietitians.AsNoTracking()
            .Where(item => item.ClinicID == clinicId)
            .Select(item => new { item.DietitianID, item.VerificationStatus })
            .ToListAsync(cancellationToken);
        var now = _clock.GetUtcNow().UtcDateTime;
        // FR-073: by the clinic recorded on each appointment (also those of former dietitians); Unresolved
        // appointments belong to no clinic and are not counted.
        var upcoming = await db.Appointments.AsNoTracking()
            .CountAsync(
                item => item.ClinicID == clinicId && item.Status == "Booked" && item.StartsAt >= now,
                cancellationToken);

        return new ClinicOverview
        {
            DietitianCount = dietitians.Count,
            VerifiedDietitianCount = dietitians.Count(item => item.VerificationStatus == "Verified"),
            UpcomingBookedAppointmentCount = upcoming,
            AsOf = now,
        };
    }

    private static ClinicInfoResponse Info(Clinic clinic) => new()
    {
        ClinicId = clinic.ClinicID,
        Name = clinic.ClinicName,
        Address = clinic.Address,
    };
}
