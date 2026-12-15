using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;

namespace SmartNutrition.Clinics;

/// <summary>
/// FR-073 Clinic Appointments (read-only). A clinic administrator lists the appointments that belong to a clinic
/// they manage. Ownership is <c>Appointments.ClinicID</c>, recorded by the database when the appointment was
/// booked; the dietitian's current clinic is never used, so a dietitian who joins later does not bring earlier
/// appointments, and a dietitian who leaves keeps their appointments with this clinic (shown as a former
/// dietitian). Appointments booked before ownership was recorded (Unresolved) belong to no clinic and are not
/// listed. Nothing is changed: no cancel, reschedule, contact details, price, deposit or payment data.
/// </summary>
public sealed class ClinicAppointmentService
{
    public const int PageSize = 50;
    public const string UpcomingScope = "upcoming";
    public const string PastScope = "past";

    public static class Messages
    {
        public const string InvalidScope = "Choose upcoming or past appointments.";
        public const string InvalidCursor = "This page link is no longer valid. Reload the appointments.";
        public const string DeletedAccount = "Deleted account";
        public const string UnknownDietitian = "Dietitian";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;

    public ClinicAppointmentService(ITrustedDatabase trusted, TimeProvider clock)
    {
        _trusted = trusted;
        _clock = clock;
    }

    public async Task<ClinicManagementResult<ClinicAppointmentsResponse>> ListAsync(
        Guid viewerId,
        Guid clinicId,
        string? scope,
        Guid? dietitianId,
        string? cursor,
        CancellationToken cancellationToken)
    {
        var normalizedScope = string.IsNullOrWhiteSpace(scope) ? UpcomingScope : scope.Trim().ToLowerInvariant();
        if (normalizedScope is not (UpcomingScope or PastScope))
        {
            return Invalid("scope", Messages.InvalidScope);
        }

        var offset = 0;
        if (!string.IsNullOrWhiteSpace(cursor) && !TryParseCursor(cursor, out offset))
        {
            return Invalid("cursor", Messages.InvalidCursor);
        }

        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<ClinicAppointmentsResponse>.Fail(
                ClinicManagementOutcome.Unavailable, ClinicManagementService.Messages.Unavailable);
        }

        await using var scopeDb = await _trusted.BeginAsync(cancellationToken);
        var db = scopeDb.Db;
        if (!await ClinicManagementService.IsClinicAdminAsync(db, viewerId, cancellationToken))
        {
            await scopeDb.CommitAsync(cancellationToken);
            return ClinicManagementResult<ClinicAppointmentsResponse>.Fail(
                ClinicManagementOutcome.Forbidden, ClinicManagementService.Messages.Forbidden);
        }

        if (!await ClinicManagementService.Owned(db, viewerId).AnyAsync(item => item.ClinicID == clinicId, cancellationToken))
        {
            await scopeDb.CommitAsync(cancellationToken);
            return ClinicManagementResult<ClinicAppointmentsResponse>.Fail(
                ClinicManagementOutcome.NotFound, ClinicManagementService.Messages.NotFound);
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var owned = db.Appointments.AsNoTracking().Where(item => item.ClinicID == clinicId);
        var query = dietitianId is Guid filter ? owned.Where(item => item.DietitianID == filter) : owned;

        if (normalizedScope == UpcomingScope)
        {
            query = query.Where(item => item.StartsAt >= now);
            query = query.OrderBy(item => item.StartsAt).ThenBy(item => item.AppointmentID);
        }
        else
        {
            query = query.Where(item => item.StartsAt < now);
            query = query.OrderByDescending(item => item.StartsAt).ThenByDescending(item => item.AppointmentID);
        }

        var rows = await query
            .Skip(offset)
            .Take(PageSize + 1)
            .Select(item => new
            {
                item.AppointmentID,
                item.StartsAt,
                item.EndsAt,
                item.Mode,
                item.Status,
                item.UserID,
                item.DietitianID,
            })
            .ToListAsync(cancellationToken);
        var page = rows.Take(PageSize).ToList();

        // Filter options: every dietitian with an appointment of this clinic, plus the current dietitians.
        var appointmentDietitians = await owned.Select(item => item.DietitianID).Distinct().ToListAsync(cancellationToken);
        var currentDietitians = await db.Dietitians.AsNoTracking()
            .Where(item => item.ClinicID == clinicId)
            .Select(item => item.DietitianID)
            .ToListAsync(cancellationToken);
        var dietitianIds = appointmentDietitians.Concat(currentDietitians).Distinct().ToList();
        var clientIds = page.Where(item => item.UserID != null).Select(item => item.UserID!.Value).Distinct().ToList();
        var nameIds = dietitianIds.Concat(clientIds).Distinct().ToList();
        var names = nameIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking()
                .Where(item => nameIds.Contains(item.UserID))
                .ToDictionaryAsync(item => item.UserID, item => item.FullName, cancellationToken);
        await scopeDb.CommitAsync(cancellationToken);

        var inClinic = currentDietitians.ToHashSet();
        string NameOf(Guid id, string fallback) =>
            names.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name) ? name.Trim() : fallback;

        var items = page.Select(item => new ClinicAppointmentSummary
        {
            AppointmentId = item.AppointmentID,
            StartsAt = DateTime.SpecifyKind(item.StartsAt, DateTimeKind.Utc),
            EndsAt = DateTime.SpecifyKind(item.EndsAt, DateTimeKind.Utc),
            Mode = item.Mode,
            Status = item.Status,
            IsPast = item.StartsAt < now,
            ClientName = item.UserID is Guid client ? NameOf(client, Messages.DeletedAccount) : Messages.DeletedAccount,
            DietitianId = item.DietitianID,
            DietitianName = NameOf(item.DietitianID, Messages.UnknownDietitian),
            DietitianInClinic = inClinic.Contains(item.DietitianID),
        }).ToList();

        var options = dietitianIds
            .Select(id => new ClinicAppointmentDietitianOption
            {
                DietitianId = id,
                Name = NameOf(id, Messages.UnknownDietitian),
                InClinic = inClinic.Contains(id),
            })
            .OrderByDescending(item => item.InClinic)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.DietitianId)
            .ToList();

        return ClinicManagementResult<ClinicAppointmentsResponse>.Ok(new ClinicAppointmentsResponse
        {
            ClinicId = clinicId,
            Scope = normalizedScope,
            Items = items,
            NextCursor = rows.Count > PageSize ? FormatCursor(offset + PageSize) : null,
            Dietitians = options,
        });
    }

    /// <summary>Largest offset accepted (200 pages); the screen loads pages one at a time.</summary>
    public const int MaxOffset = PageSize * 200;

    // Pages are ordered by start time, then appointment ID, so a page boundary is stable while no appointment
    // of the clinic is added or removed in between. The cursor is the number of rows already shown.
    internal static string FormatCursor(int offset) => offset.ToString(CultureInfo.InvariantCulture);

    internal static bool TryParseCursor(string cursor, out int offset)
    {
        return int.TryParse(cursor.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out offset)
            && offset >= 0
            && offset <= MaxOffset
            && offset % PageSize == 0;
    }

    private static ClinicManagementResult<ClinicAppointmentsResponse> Invalid(string field, string message) =>
        ClinicManagementResult<ClinicAppointmentsResponse>.Fail(
            ClinicManagementOutcome.Invalid,
            message,
            new Dictionary<string, string[]> { [field] = [message] });
}
