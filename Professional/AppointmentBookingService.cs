using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;

namespace SmartNutrition.Professional;

public sealed class AppointmentBookingOptions
{
    public const string SectionName = "AppointmentBooking";

    /// <summary>When true (or Fr060Isolated), IsolatedTestSettle may record a Succeeded deposit.</summary>
    public bool IsolatedTestDepositsEnabled { get; set; }

    // FR-068: the deposit hold is fixed at 30 minutes (BR-052, AppointmentHold.Duration) and is no
    // longer configurable, so the application and the database trigger always use the same rule.
}

/// <summary>
/// FR-063 Appointment Booking. Regular Users create PendingDeposit appointments against
/// Open availability, then settle the required half-price deposit through the trusted
/// backend. Never trusts client-supplied prices, user ids, or payment success flags
/// without IsolatedTestSettle in an allowed environment.
/// </summary>
public sealed class AppointmentBookingService
{
    /// <summary>FR-065 rule 2: a Regular User may cancel a Booked appointment up to 24 hours before it starts.</summary>
    public static readonly TimeSpan UserCancellationNotice = TimeSpan.FromHours(24);

    private const string BookedStatus = "Booked";
    private const string CancelledStatus = "Cancelled";
    private const string RescheduledStatus = "Rescheduled";
    private const string CompletedStatus = "Completed";
    private const string SucceededPaymentStatus = "Succeeded";
    private const string RefundedPaymentStatus = "Refunded";
    private const string StartedMessage = "This appointment has already started and can no longer be changed.";
    private const string StaleAppointmentMessage =
        "This appointment was changed by another request. Reload it and try again.";

    private readonly IUserDatabase _database;
    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;
    private readonly IHostEnvironment _environment;
    private readonly AppointmentBookingOptions _options;
    private readonly SmartNutrition.Payments.DepositPaymentService? _payments;

    public AppointmentBookingService(
        IUserDatabase database,
        ITrustedDatabase trusted,
        TimeProvider clock,
        IHostEnvironment environment,
        IOptions<AppointmentBookingOptions>? options = null,
        SmartNutrition.Payments.DepositPaymentService? payments = null)
    {
        _payments = payments;
        _database = database;
        _trusted = trusted;
        _clock = clock;
        _environment = environment;
        _options = options?.Value ?? new AppointmentBookingOptions();
    }

    public async Task<MealPlanResult<BookableAvailabilityListResponse>> ListBookableAsync(
        Guid userId,
        Guid dietitianId,
        string? mode,
        CancellationToken cancellationToken,
        Guid? rescheduleAppointmentId = null)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureRegularUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BookableAvailabilityListResponse>.Fail(gate.Value);
        }

        // FR-065: while choosing a new time, the caller's own Booked original does not block.
        Guid? excludeFromBlocking = null;
        Appointment? rescheduleOriginal = null;
        if (rescheduleAppointmentId is Guid rescheduleId)
        {
            var original = await db.Appointments.AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.AppointmentID == rescheduleId
                        && item.UserID == userId
                        && item.DietitianID == dietitianId,
                    cancellationToken);
            if (original is null)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<BookableAvailabilityListResponse>.Fail(
                    MealPlanOutcome.NotFound,
                    "That appointment was not found.");
            }

            if (string.Equals(original.Status, BookedStatus, StringComparison.Ordinal))
            {
                excludeFromBlocking = original.AppointmentID;
            }

            rescheduleOriginal = original;
        }

        var appointmentMode = NormalizeAppointmentMode(mode);
        if (appointmentMode is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BookableAvailabilityListResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Appointment type must be Online or InPerson.");
        }

        var dietitian = await db.Dietitians.AsNoTracking()
            .FirstOrDefaultAsync(item => item.DietitianID == dietitianId, cancellationToken);
        if (dietitian is null
            || !string.Equals(dietitian.VerificationStatus, "Verified", StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BookableAvailabilityListResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That dietitian was not found.");
        }

        if (!ModeOffered(dietitian, appointmentMode))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BookableAvailabilityListResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                $"This dietitian does not offer {appointmentMode} appointments.");
        }

        // FR-067: a reschedule keeps the original appointment's stored price and deposit (FR-065),
        // so it shows those and does not depend on the dietitian's current (possibly cleared) price.
        // A new booking needs a current price above zero, the same rule CreateAsync applies.
        var price = rescheduleOriginal is not null
            ? (Price: (decimal?)rescheduleOriginal.ConsultationPriceSnapshot,
                Currency: (string?)rescheduleOriginal.ConsultationCurrency.Trim().ToUpperInvariant())
            : PublicPrice(dietitian.ConsultationPrice, dietitian.ConsultationCurrency);
        if (price.Price is null || price.Currency is null || price.Price <= 0)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BookableAvailabilityListResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This dietitian does not have a consultation price configured.");
        }

        var requiredDeposit = rescheduleOriginal is { RequiredDepositAmount: > 0 }
            ? rescheduleOriginal.RequiredDepositAmount
            : DepositOf(price.Price.Value);

        var now = _clock.GetUtcNow().UtcDateTime;
        var open = OpenStatus();
        var windows = await db.DietitianAvailability.AsNoTracking()
            .Where(item =>
                item.DietitianID == dietitianId
                && item.Status == open
                && item.EndsAt > now
                && item.StartsAt >= now)
            .OrderBy(item => item.StartsAt)
            .ToListAsync(cancellationToken);

        var blocking = await AvailabilityEligibility.LoadBlockingIntervalsForEligibilityAsync(
            _trusted, db, dietitianId, now, cancellationToken, excludeFromBlocking);
        var items = new List<BookableAvailabilitySlotResponse>();
        foreach (var window in windows)
        {
            if (!AvailabilityEligibility.IsEligibleOpenWindow(
                    window.Status,
                    window.StartsAt,
                    window.EndsAt,
                    now,
                    blocking,
                    window.Mode,
                    appointmentMode))
            {
                continue;
            }

            // FR-065: the original's own time with the same appointment type is not a new time;
            // RescheduleAsync refuses it ("Choose a different time or appointment type."), so it is not
            // offered. The same window with the other appointment type is a real change and stays.
            if (rescheduleOriginal is not null
                && window.StartsAt == rescheduleOriginal.StartsAt
                && window.EndsAt == rescheduleOriginal.EndsAt
                && string.Equals(appointmentMode, rescheduleOriginal.Mode, StringComparison.Ordinal))
            {
                continue;
            }

            items.Add(new BookableAvailabilitySlotResponse
            {
                AvailabilityId = window.AvailabilityID,
                StartsAt = ToOffset(window.StartsAt),
                EndsAt = ToOffset(window.EndsAt),
                WindowMode = window.Mode,
                AppointmentMode = appointmentMode,
            });
        }

        string? clinicAddress = null;
        if (dietitian.ClinicID is Guid clinicId)
        {
            var clinic = await db.Clinics.AsNoTracking()
                .FirstOrDefaultAsync(item => item.ClinicID == clinicId, cancellationToken);
            clinicAddress = EmptyToNull(clinic?.Address);
        }

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<BookableAvailabilityListResponse>.Ok(new BookableAvailabilityListResponse
        {
            DietitianId = dietitianId,
            Mode = appointmentMode,
            OffersOnline = dietitian.OffersOnline,
            OffersInPerson = dietitian.OffersInPerson,
            ClinicAddress = clinicAddress,
            ConsultationPrice = price.Price,
            ConsultationCurrency = price.Currency,
            RequiredDepositAmount = requiredDeposit,
            Items = items,
        });
    }

    public async Task<MealPlanResult<AppointmentBookingResponse>> CreateAsync(
        Guid userId,
        CreateAppointmentBookingRequest request,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureRegularUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(gate.Value);
        }

        if (request.DietitianId == Guid.Empty || request.AvailabilityId == Guid.Empty)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Dietitian and availability are required.");
        }

        var appointmentMode = NormalizeAppointmentMode(request.Mode);
        if (appointmentMode is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Appointment type must be Online or InPerson.");
        }

        // FR-068: the caller's own expired holds become Cancelled (allowed for the owner under RLS).
        await AppointmentHold.ReleaseExpiredAsync(db, UtcNow(), cancellationToken, userId: userId);

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var target = await ResolveIdempotentTargetAsync(
                db, userId, request.DietitianId, request.IdempotencyKey, UtcNow(), cancellationToken);
            if (target.Replay is not null)
            {
                var mapped = await MapAppointmentAsync(db, target.Replay, forDietitian: false, cancellationToken);
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Ok(mapped);
            }
        }

        // FR-073: a clinic administrator or the dietitian cannot edit or remove the window while this
        // booking is being made (they take the same per-dietitian lock).
        await AvailabilityRules.LockDietitianAsync(db, request.DietitianId, cancellationToken);

        var dietitian = await db.Dietitians.AsNoTracking()
            .FirstOrDefaultAsync(item => item.DietitianID == request.DietitianId, cancellationToken);
        if (dietitian is null
            || !string.Equals(dietitian.VerificationStatus, "Verified", StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That dietitian was not found.");
        }

        if (!ModeOffered(dietitian, appointmentMode))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                $"This dietitian does not offer {appointmentMode} appointments.");
        }

        var price = PublicPrice(dietitian.ConsultationPrice, dietitian.ConsultationCurrency);
        if (price.Price is null || price.Currency is null || price.Price <= 0)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This dietitian does not have a consultation price configured.");
        }

        var open = OpenStatus();
        var now = _clock.GetUtcNow().UtcDateTime;
        var window = await db.DietitianAvailability.AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.AvailabilityID == request.AvailabilityId
                    && item.DietitianID == request.DietitianId
                    && item.Status == open,
                cancellationToken);
        if (window is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That availability slot was not found.");
        }

        if (window.StartsAt < now || window.EndsAt <= now)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "That availability is in the past.");
        }

        if (!AvailabilityEligibility.WindowSupportsMode(window.Mode, appointmentMode))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "That availability does not support the selected appointment type.");
        }

        var blocking = await AvailabilityEligibility.LoadBlockingIntervalsForEligibilityAsync(
            _trusted, db, request.DietitianId, now, cancellationToken);
        if (!AvailabilityEligibility.IsEligibleOpenWindow(
                window.Status,
                window.StartsAt,
                window.EndsAt,
                now,
                blocking,
                window.Mode,
                appointmentMode))
        {
            // The blocker may be a concurrent duplicate of this same request that just committed.
            var duplicate = await ReplayDuplicateAsync(db, userId, request, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return duplicate is not null
                ? MealPlanResult<AppointmentBookingResponse>.Ok(duplicate)
                : MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "That time is no longer available.");
        }

        var appointment = new Appointment
        {
            AppointmentID = Guid.NewGuid(),
            UserID = userId,
            DietitianID = request.DietitianId,
            StartsAt = window.StartsAt,
            EndsAt = window.EndsAt,
            Mode = appointmentMode,
            Status = PendingDepositStatus(),
            ConsultationPriceSnapshot = price.Price.Value,
            ConsultationCurrency = price.Currency,
            RequiredDepositAmount = DepositOf(price.Price.Value),
            // FR-068: starts the 30-minute hold. PostgreSQL replaces it with clock_timestamp() on insert.
            CreatedAt = now,
            // FR-073: the database trigger appointments_clinic_ownership sets both values from the
            // dietitian's clinic at insert time and ignores these; they keep non-relational tests faithful.
            ClinicID = dietitian.ClinicID,
            ClinicAttribution = dietitian.ClinicID is null
                ? DomainRules.ClinicAttributions.Independent
                : DomainRules.ClinicAttributions.Booking,
        };

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            // Idempotency is carried by a deterministic AppointmentID derived from user + key, so two
            // concurrent duplicates collide on the primary key and only one row is ever inserted.
            var target = await ResolveIdempotentTargetAsync(
                db, userId, request.DietitianId, request.IdempotencyKey, now, cancellationToken);
            if (target.ForeignConflict)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "That booking request conflicts with an existing appointment.");
            }

            if (target.Replay is not null)
            {
                var mappedPrior = await MapAppointmentAsync(db, target.Replay, forDietitian: false, cancellationToken);
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Ok(mappedPrior);
            }

            appointment.AppointmentID = target.NewAppointmentId;
        }

        // FR-068: an expired hold (any user's) on this time no longer counts, but the database overlap
        // constraint still sees it until it is Cancelled, so release it first (trusted, conditional).
        await ReleaseExpiredOverlappingAsync(request.DietitianId, window.StartsAt, window.EndsAt, cancellationToken);

        // Re-check blockers immediately before insert. Prefer trusted (cross-user) visibility;
        // without a DB exclusion constraint this remains best-effort under true races.
        var blockingAgain = await AvailabilityEligibility.LoadBlockingIntervalsForEligibilityAsync(
            _trusted, db, request.DietitianId, UtcNow(), cancellationToken);
        if (AvailabilityEligibility.OverlapsAnyBlocking(window.StartsAt, window.EndsAt, blockingAgain))
        {
            var duplicate = await ReplayDuplicateAsync(db, userId, request, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return duplicate is not null
                ? MealPlanResult<AppointmentBookingResponse>.Ok(duplicate)
                : MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "That time is no longer available.");
        }

        db.Appointments.Add(appointment);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await scope.CommitAsync(cancellationToken);
            // A concurrent duplicate of the same request may have inserted this id first:
            // answer with that appointment instead of a misleading "time no longer available".
            if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
            {
                var winner = await ReplayAfterInsertRaceAsync(userId, request, cancellationToken);
                if (winner is not null)
                {
                    return MealPlanResult<AppointmentBookingResponse>.Ok(winner);
                }
            }

            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That time is no longer available.");
        }

        if (db.Database.IsRelational())
        {
            // FR-068: read back the database-assigned CreatedAt so the reported hold expiry is exact.
            await db.Entry(appointment).ReloadAsync(cancellationToken);
        }

        var response = await MapAppointmentAsync(db, appointment, forDietitian: false, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingResponse>.Ok(response);
    }

    public async Task<MealPlanResult<AppointmentBookingListResponse>> ListMineAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureRegularUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingListResponse>.Fail(gate.Value);
        }

        var rows = await db.Appointments.AsNoTracking()
            .Where(item => item.UserID == userId)
            .OrderByDescending(item => item.StartsAt)
            .ToListAsync(cancellationToken);

        // One query per lookup for the whole list (not per appointment), in the same user transaction.
        var items = await MapAppointmentListAsync(db, rows, cancellationToken);

        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingListResponse>.Ok(
            new AppointmentBookingListResponse { Items = items });
    }

    /// <summary>
    /// FR-063 dietitian inbox: appointments where the caller is the DietitianID.
    /// Does not require an Active client assignment. Never returns another dietitian's rows.
    /// </summary>
    public async Task<MealPlanResult<AppointmentBookingListResponse>> ListForDietitianAsync(
        Guid dietitianId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        // NFR-002: every lookup only needs the caller's id, so all go in one message, under the same RLS.
        var own = db.Appointments.AsNoTracking().Where(item => item.DietitianID == dietitianId);
        var batch = new QueryBatch(db);
        var roleRead = batch.Add(
            db.Users.AsNoTracking().Where(user => user.UserID == dietitianId).Select(user => user.Role),
            row => row.GetString(0));
        var rowsRead = batch.Add(own.OrderByDescending(item => item.StartsAt));
        // Names hidden by users_select are simply not returned.
        var namesRead = batch.Add(
            db.Users.AsNoTracking()
                .Where(user => own.Any(item => item.UserID == user.UserID))
                .Select(user => new { user.UserID, user.FullName }),
            row => new { UserID = row.GetGuid(0), FullName = row.GetString(1) });
        var clinicAddressRead = batch.Add(
            db.Clinics.AsNoTracking()
                .Where(clinic => db.Dietitians.Any(item => item.DietitianID == dietitianId && item.ClinicID == clinic.ClinicID))
                .Select(clinic => clinic.Address),
            row => row.IsDBNull(0) ? null : row.GetString(0));
        var replacementsRead = batch.Add(
            db.Appointments.AsNoTracking()
                .Where(item => own.Any(old =>
                    old.Status == RescheduledStatus && item.RescheduledFromAppointmentID == old.AppointmentID))
                .Select(item => new { From = item.RescheduledFromAppointmentID!.Value, item.AppointmentID }),
            row => new { From = row.GetGuid(0), AppointmentID = row.GetGuid(1) });
        await batch.ExecuteAsync(cancellationToken);

        var gate = DietitianGate(roleRead.Rows.SingleOrDefault());
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingListResponse>.Fail(gate.Value);
        }

        var rows = rowsRead.Rows;
        var names = namesRead.Rows.ToDictionary(item => item.UserID, item => EmptyToNull(item.FullName));
        var clinicAddress = EmptyToNull(clinicAddressRead.Rows.SingleOrDefault());
        var replacements = new Dictionary<Guid, Guid>();
        foreach (var link in replacementsRead.Rows)
        {
            replacements.TryAdd(link.From, link.AppointmentID);
        }

        var depositStatuses = await DepositStatusesForDietitianOutcomeAsync(db, rows, cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var items = rows.Select(row => BuildAppointmentResponse(
            row,
            forDietitian: true,
            payment: null,
            dietitianName: null,
            clientName: row.UserID is Guid clientId ? names.GetValueOrDefault(clientId) : null,
            clinicAddress,
            rescheduledTo: replacements.TryGetValue(row.AppointmentID, out var replacementId) ? replacementId : null,
            depositStatuses.GetValueOrDefault(row.AppointmentID))).ToList();
        return MealPlanResult<AppointmentBookingListResponse>.Ok(
            new AppointmentBookingListResponse { Items = items });
    }

    public async Task<MealPlanResult<AppointmentBookingResponse>> GetMineAsync(
        Guid userId,
        Guid appointmentId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureRegularUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(gate.Value);
        }

        var row = await db.Appointments.AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.AppointmentID == appointmentId && item.UserID == userId,
                cancellationToken);
        if (row is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That appointment was not found.");
        }

        var response = await MapAppointmentAsync(db, row, forDietitian: false, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingResponse>.Ok(response);
    }

    /// <summary>
    /// FR-064 dietitian detail: a single appointment owned by the authenticated dietitian.
    /// Never returns another dietitian's appointment.
    /// </summary>
    public async Task<MealPlanResult<AppointmentBookingResponse>> GetForDietitianAsync(
        Guid dietitianId,
        Guid appointmentId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(dietitianId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(gate.Value);
        }

        var row = await db.Appointments.AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.AppointmentID == appointmentId && item.DietitianID == dietitianId,
                cancellationToken);
        if (row is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That appointment was not found.");
        }

        var response = await MapAppointmentAsync(db, row, forDietitian: true, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingResponse>.Ok(response);
    }

    /// <summary>
    /// FR-065 Regular User cancellation. PendingDeposit: any time before the start (BR rule 1).
    /// Booked: at least 24 hours before the start (rule 2); the deposit is non-refundable
    /// and stays Succeeded (rule 3). The status change is guarded so a concurrent change wins once.
    /// </summary>
    public async Task<MealPlanResult<AppointmentBookingResponse>> CancelAsync(
        Guid userId,
        Guid appointmentId,
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureRegularUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(gate.Value);
        }

        var row = await db.Appointments
            .FirstOrDefaultAsync(
                item => item.AppointmentID == appointmentId && item.UserID == userId,
                cancellationToken);
        if (row is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.NotFound,
                "That appointment was not found.");
        }

        var refusal = UserCancelRefusal(row, UtcNow());
        if (refusal is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(MealPlanOutcome.Conflict, refusal);
        }

        var wasAwaitingDeposit = string.Equals(row.Status, PendingDepositStatus(), StringComparison.Ordinal);
        if (!await TryTransitionStatusAsync(db, row, row.Status, CancelledStatus, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.Conflict,
                StaleAppointmentMessage);
        }

        await scope.CommitAsync(cancellationToken);

        // FR-069: an unpaid appointment's open payment attempt is closed with its provider
        // (AppointmentCancelled). A checkout paid meanwhile is recorded for reversal, never confirmed.
        // The cancellation itself is already committed; a provider outage leaves the attempt to expire.
        if (wasAwaitingDeposit && _payments is not null)
        {
            try
            {
                await _payments.CloseAttemptsForCancelledAppointmentAsync(appointmentId, cancellationToken);
            }
            catch (SmartNutrition.Payments.PaymentProviderUnavailableException)
            {
            }
        }

        await using var after = await _database.BeginAsync(userId, cancellationToken);
        var fresh = await after.Db.Appointments.AsNoTracking()
            .FirstAsync(item => item.AppointmentID == appointmentId, cancellationToken);
        var response = await MapAppointmentAsync(after.Db, fresh, forDietitian: false, cancellationToken);
        await after.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingResponse>.Ok(response);
    }

    /// <summary>
    /// FR-065 dietitian cancellation of the dietitian's own Booked appointment (rule 4).
    /// The settled deposit is recorded as Refunded (rule 5). That is a database record in the
    /// current test-payment implementation only; no payment provider is called and no money moves.
    /// Appointment and payment change in one trusted transaction: Cancelled first, then Refunded,
    /// which is the order the proposed payment trigger requires.
    /// </summary>
    public async Task<MealPlanResult<AppointmentBookingResponse>> CancelForDietitianAsync(
        Guid dietitianId,
        Guid appointmentId,
        CancellationToken cancellationToken)
    {
        // Ownership check under the dietitian's own scope first.
        await using (var userScope = await _database.BeginAsync(dietitianId, cancellationToken))
        {
            var gate = await EnsureDietitianAsync(userScope.Db, dietitianId, cancellationToken);
            if (gate is not null)
            {
                await userScope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(gate.Value);
            }

            var owned = await userScope.Db.Appointments.AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.AppointmentID == appointmentId && item.DietitianID == dietitianId,
                    cancellationToken);
            await userScope.CommitAsync(cancellationToken);
            if (owned is null)
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.NotFound,
                    "That appointment was not found.");
            }

            var refusal = DietitianCancelRefusal(owned, UtcNow());
            if (refusal is not null)
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(MealPlanOutcome.Conflict, refusal);
            }
        }

        if (!_trusted.IsConfigured)
        {
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.Blocked,
                "Appointment cancellation is temporarily unavailable.");
        }

        await using (var trusted = await _trusted.BeginAsync(cancellationToken))
        {
            var db = trusted.Db;
            var row = await db.Appointments
                .FirstOrDefaultAsync(
                    item => item.AppointmentID == appointmentId && item.DietitianID == dietitianId,
                    cancellationToken);
            if (row is null)
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.NotFound,
                    "That appointment was not found.");
            }

            var refusal = DietitianCancelRefusal(row, UtcNow());
            if (refusal is not null)
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(MealPlanOutcome.Conflict, refusal);
            }

            try
            {
                if (!await TryTransitionStatusAsync(db, row, BookedStatus, CancelledStatus, cancellationToken))
                {
                    return MealPlanResult<AppointmentBookingResponse>.Fail(
                        MealPlanOutcome.Conflict,
                        StaleAppointmentMessage);
                }

                var deposit = await db.Payments
                    .FirstOrDefaultAsync(
                        item => item.AppointmentID == appointmentId
                            && item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit
                            && item.Status == SucceededPaymentStatus,
                        cancellationToken);
                if (deposit is not null)
                {
                    deposit.Status = RefundedPaymentStatus;
                    await db.SaveChangesAsync(cancellationToken);
                }

                await trusted.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception)
            {
                // Disposing the scope without commit rolls back both changes.
                var detail = DescribeDbFailure(exception);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    string.IsNullOrWhiteSpace(detail)
                        ? "The appointment could not be cancelled."
                        : $"The appointment could not be cancelled ({detail}).");
            }
        }

        await using var after = await _database.BeginAsync(dietitianId, cancellationToken);
        var fresh = await after.Db.Appointments.AsNoTracking()
            .FirstAsync(item => item.AppointmentID == appointmentId, cancellationToken);
        var response = await MapAppointmentAsync(after.Db, fresh, forDietitian: true, cancellationToken);
        await after.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingResponse>.Ok(response);
    }

    /// <summary>
    /// FR-065 rescheduling. A Booked appointment that is not itself a replacement (rule 6:
    /// once only) moves to another Open window of the same dietitian. The original becomes
    /// Rescheduled, a new appointment links back to it through RescheduledFromAppointmentID,
    /// keeps the original stored price and currency (rule 8), and receives the existing
    /// Succeeded deposit (rule 7, no second charge). All of it happens in one trusted
    /// transaction. The replacement id is derived from the original id, so a second
    /// reschedule of the same booking can never insert a second replacement.
    /// </summary>
    public async Task<MealPlanResult<AppointmentBookingResponse>> RescheduleAsync(
        Guid userId,
        Guid appointmentId,
        RescheduleAppointmentRequest request,
        CancellationToken cancellationToken)
    {
        if (request.AvailabilityId == Guid.Empty)
        {
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Choose a new available time.");
        }

        var now = UtcNow();
        Appointment original;
        DietitianAvailability? window;
        string? appointmentMode;
        await using (var scope = await _database.BeginAsync(userId, cancellationToken))
        {
            var db = scope.Db;
            var gate = await EnsureRegularUserAsync(db, userId, cancellationToken);
            if (gate is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(gate.Value);
            }

            var found = await db.Appointments.AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.AppointmentID == appointmentId && item.UserID == userId,
                    cancellationToken);
            if (found is null)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.NotFound,
                    "That appointment was not found.");
            }

            original = found;
            appointmentMode = NormalizeAppointmentMode(
                string.IsNullOrWhiteSpace(request.Mode) ? original.Mode : request.Mode);
            window = await db.DietitianAvailability.AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.AvailabilityID == request.AvailabilityId
                        && item.DietitianID == original.DietitianID,
                    cancellationToken);

            // A repeated request after success returns the same replacement instead of failing.
            if (string.Equals(original.Status, RescheduledStatus, StringComparison.Ordinal))
            {
                var replacement = await db.Appointments.AsNoTracking()
                    .FirstOrDefaultAsync(
                        item => item.RescheduledFromAppointmentID == original.AppointmentID
                            && item.UserID == userId,
                        cancellationToken);
                if (replacement is not null
                    && window is not null
                    && replacement.StartsAt == window.StartsAt
                    && replacement.EndsAt == window.EndsAt
                    && string.Equals(replacement.Mode, appointmentMode, StringComparison.Ordinal))
                {
                    var replay = await MapAppointmentAsync(db, replacement, forDietitian: false, cancellationToken);
                    await scope.CommitAsync(cancellationToken);
                    return MealPlanResult<AppointmentBookingResponse>.Ok(replay);
                }
            }

            var refusal = RescheduleRefusal(original, now);
            if (refusal is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(MealPlanOutcome.Conflict, refusal);
            }

            if (window is null || !AvailabilityEligibility.IsOpenStatus(window.Status))
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.NotFound,
                    "That availability slot was not found.");
            }

            if (appointmentMode is null)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    "Appointment type must be Online or InPerson.");
            }

            var dietitian = await db.Dietitians.AsNoTracking()
                .FirstOrDefaultAsync(item => item.DietitianID == original.DietitianID, cancellationToken);
            if (dietitian is null
                || !string.Equals(dietitian.VerificationStatus, "Verified", StringComparison.Ordinal))
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.NotFound,
                    "That dietitian is not available for booking.");
            }

            if (!ModeOffered(dietitian, appointmentMode))
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    $"This dietitian does not offer {appointmentMode} appointments.");
            }

            if (window.StartsAt < now || window.EndsAt <= now)
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    "That availability is in the past.");
            }

            if (!AvailabilityEligibility.WindowSupportsMode(window.Mode, appointmentMode))
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    "That availability does not support the selected appointment type.");
            }

            if (window.StartsAt == original.StartsAt
                && window.EndsAt == original.EndsAt
                && string.Equals(appointmentMode, original.Mode, StringComparison.Ordinal))
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    "Choose a different time or appointment type.");
            }

            var blocking = await AvailabilityEligibility.LoadBlockingIntervalsForEligibilityAsync(
                _trusted, db, original.DietitianID, now, cancellationToken, original.AppointmentID);
            if (AvailabilityEligibility.OverlapsAnyBlocking(window.StartsAt, window.EndsAt, blocking))
            {
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "That time is no longer available.");
            }

            await scope.CommitAsync(cancellationToken);
        }

        if (!_trusted.IsConfigured)
        {
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.Blocked,
                "Rescheduling is temporarily unavailable.");
        }

        var replacementId = DeterministicId(original.AppointmentID, "fr065-reschedule");
        await using (var trusted = await _trusted.BeginAsync(cancellationToken))
        {
            var db = trusted.Db;
            var current = await db.Appointments
                .FirstOrDefaultAsync(
                    item => item.AppointmentID == appointmentId && item.UserID == userId,
                    cancellationToken);
            if (current is null)
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.NotFound,
                    "That appointment was not found.");
            }

            var refusal = RescheduleRefusal(current, now);
            if (refusal is not null)
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(MealPlanOutcome.Conflict, refusal);
            }

            var deposit = await db.Payments
                .FirstOrDefaultAsync(
                    item => item.AppointmentID == appointmentId
                        && item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit
                        && item.Status == SucceededPaymentStatus,
                    cancellationToken);
            if (deposit is null)
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "No settled deposit was found for this appointment, so it cannot be moved.");
            }

            if (await db.Appointments.AsNoTracking()
                    .AnyAsync(item => item.AppointmentID == replacementId, cancellationToken))
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "A booking can be rescheduled only once.");
            }

            // FR-073: hold the per-dietitian availability lock and confirm the chosen window is still open
            // and unchanged; a clinic administrator or the dietitian may have edited or removed it.
            await AvailabilityRules.LockDietitianAsync(db, current.DietitianID, cancellationToken);
            var openStatus = AvailabilityRules.OpenStatus();
            if (!await db.DietitianAvailability.AsNoTracking().AnyAsync(
                    item => item.AvailabilityID == window.AvailabilityID
                        && item.DietitianID == current.DietitianID
                        && item.Status == openStatus
                        && item.StartsAt == window.StartsAt
                        && item.EndsAt == window.EndsAt,
                    cancellationToken))
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "That time is no longer available.");
            }

            // FR-068: release any expired hold on the new time first (same transaction), then re-check.
            await AppointmentHold.ReleaseExpiredAsync(
                db, UtcNow(), cancellationToken, current.DietitianID, window.StartsAt, window.EndsAt);

            // Re-check inside the transaction. Where the proposed exclusion constraint is applied
            // it is authoritative; otherwise this is best-effort, as in CreateAsync.
            var blockingAgain = await AvailabilityEligibility.LoadBlockingIntervalsAsync(
                db, current.DietitianID, UtcNow(), cancellationToken, current.AppointmentID);
            if (AvailabilityEligibility.OverlapsAnyBlocking(window.StartsAt, window.EndsAt, blockingAgain))
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "That time is no longer available.");
            }

            try
            {
                // 1. Release the original first so it no longer occupies the dietitian's time.
                if (!await TryTransitionStatusAsync(db, current, BookedStatus, RescheduledStatus, cancellationToken))
                {
                    return MealPlanResult<AppointmentBookingResponse>.Fail(
                        MealPlanOutcome.Conflict,
                        StaleAppointmentMessage);
                }

                // 2. Insert the replacement as PendingDeposit with the original stored price.
                var replacement = new Appointment
                {
                    AppointmentID = replacementId,
                    UserID = userId,
                    DietitianID = current.DietitianID,
                    StartsAt = window.StartsAt,
                    EndsAt = window.EndsAt,
                    Mode = appointmentMode,
                    Status = PendingDepositStatus(),
                    ConsultationPriceSnapshot = current.ConsultationPriceSnapshot,
                    ConsultationCurrency = current.ConsultationCurrency,
                    RequiredDepositAmount = current.RequiredDepositAmount > 0
                        ? current.RequiredDepositAmount
                        : DepositOf(current.ConsultationPriceSnapshot),
                    RescheduledFromAppointmentID = current.AppointmentID,
                    CreatedAt = UtcNow(),
                    // FR-073: a replacement keeps the original's clinic and attribution (also Unresolved).
                    // The database trigger copies them from the original row and ignores these values.
                    ClinicID = current.ClinicID,
                    ClinicAttribution = current.ClinicAttribution,
                };

                // FR-073 (D1): the trigger accepts a replacement only from this trusted transaction, for the
                // original named here, which step 1 has just moved to Rescheduled.
                await AppointmentRescheduleSession.DeclareAsync(db, current.AppointmentID, cancellationToken);
                db.Appointments.Add(replacement);
                await db.SaveChangesAsync(cancellationToken);
                if (db.Database.IsRelational())
                {
                    // FR-073 (D11): read back the trigger-assigned ownership (and FR-068 CreatedAt).
                    await db.Entry(replacement).ReloadAsync(cancellationToken);
                }

                // 3. Transfer the settled deposit (no new charge), then confirm the replacement.
                deposit.AppointmentID = replacementId;
                await db.SaveChangesAsync(cancellationToken);
                replacement.Status = BookedStatus;
                await db.SaveChangesAsync(cancellationToken);

                await trusted.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception)
            {
                // Disposing the scope without commit rolls back every step above.
                var detail = DescribeDbFailure(exception);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    string.IsNullOrWhiteSpace(detail)
                        ? "That time is no longer available."
                        : $"The appointment could not be rescheduled ({detail}).");
            }
        }

        await using var after = await _database.BeginAsync(userId, cancellationToken);
        var fresh = await after.Db.Appointments.AsNoTracking()
            .FirstAsync(item => item.AppointmentID == replacementId, cancellationToken);
        var response = await MapAppointmentAsync(after.Db, fresh, forDietitian: false, cancellationToken);
        await after.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingResponse>.Ok(response);
    }

    /// <summary>FR-065 rule 1–2 eligibility for a Regular User. Null means allowed.</summary>
    public static string? UserCancelRefusal(Appointment row, DateTime nowUtc)
    {
        switch (row.Status)
        {
            case "PendingDeposit":
                return row.StartsAt <= nowUtc ? StartedMessage : null;
            case BookedStatus:
                if (row.StartsAt <= nowUtc)
                {
                    return StartedMessage;
                }

                return row.StartsAt - nowUtc < UserCancellationNotice
                    ? "Booked appointments can only be cancelled at least 24 hours before they start."
                    : null;
            default:
                return NotActiveMessage(row.Status);
        }
    }

    /// <summary>FR-065 rule 4 eligibility for the owning dietitian. Null means allowed.</summary>
    public static string? DietitianCancelRefusal(Appointment row, DateTime nowUtc)
    {
        switch (row.Status)
        {
            case BookedStatus:
                return row.StartsAt <= nowUtc ? StartedMessage : null;
            case "PendingDeposit":
                return "Only confirmed (Booked) appointments can be cancelled by the dietitian.";
            default:
                return NotActiveMessage(row.Status);
        }
    }

    /// <summary>FR-065 rule 6 eligibility: Booked, not started, and not already a replacement.</summary>
    public static string? RescheduleRefusal(Appointment row, DateTime nowUtc)
    {
        if (row.RescheduledFromAppointmentID is not null
            || string.Equals(row.Status, RescheduledStatus, StringComparison.Ordinal))
        {
            return "A booking can be rescheduled only once.";
        }

        switch (row.Status)
        {
            case BookedStatus:
                return row.StartsAt <= nowUtc ? StartedMessage : null;
            case "PendingDeposit":
                return "Only confirmed (Booked) appointments can be rescheduled. Cancel this unpaid booking and book a new time instead.";
            default:
                return NotActiveMessage(row.Status);
        }
    }

    private static string NotActiveMessage(string status) => status switch
    {
        CancelledStatus => "This appointment is already cancelled.",
        RescheduledStatus => "This appointment was rescheduled. Use the replacement appointment instead.",
        CompletedStatus => "Completed appointments cannot be changed.",
        _ => "This appointment cannot be changed.",
    };

    /// <summary>
    /// Changes Status only if it still equals <paramref name="expected"/>. On PostgreSQL this is a
    /// conditional UPDATE, so of two concurrent requests only one changes the row. The in-memory
    /// test provider falls back to a tracked update.
    /// </summary>
    internal static async Task<bool> TryTransitionStatusAsync(
        ApplicationDbContext db,
        Appointment tracked,
        string expected,
        string next,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(tracked.Status, expected, StringComparison.Ordinal))
        {
            return false;
        }

        if (db.Database.IsRelational())
        {
            var id = tracked.AppointmentID;
            var changed = await db.Appointments
                .Where(item => item.AppointmentID == id && item.Status == expected)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, next), cancellationToken);
            if (changed != 1)
            {
                return false;
            }

            var status = db.Entry(tracked).Property(item => item.Status);
            status.CurrentValue = next;
            status.OriginalValue = next;
            return true;
        }

        // Non-relational (in-memory tests): behave like the conditional UPDATE above by re-reading
        // the stored status, so a change committed by another context in the meantime wins.
        var storedId = tracked.AppointmentID;
        var stored = await db.Appointments.AsNoTracking()
            .Where(item => item.AppointmentID == storedId)
            .Select(item => item.Status)
            .FirstOrDefaultAsync(cancellationToken);
        if (!string.Equals(stored, expected, StringComparison.Ordinal))
        {
            return false;
        }

        tracked.Status = next;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<MealPlanResult<AppointmentBookingResponse>> PayDepositAsync(
        Guid userId,
        Guid appointmentId,
        PayAppointmentDepositRequest request,
        CancellationToken cancellationToken)
    {
        var method = NormalizePaymentMethod(request.Method);
        if (method is null)
        {
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Payment method must be Card, Whish, or OMT.");
        }

        // FR-069 decision 5: the isolated test deposit and the simulated online payment are never active
        // together. While any simulated method is enabled, deposits go through payment attempts only.
        if (_payments?.SimulatedMethodsEnabled == true)
        {
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                SmartNutrition.Payments.DepositPaymentMessages.TestDepositsDisabled);
        }

        // FR-068 / BR-054: no payment provider exists yet (FR-069). Deposits are recorded only as
        // test settlements, and only in an environment that allows them. No money is charged.
        if (!IsolatedTestDepositsAllowed())
        {
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Deposit payments are not available yet. Online payment has not been set up in this version of SmartNutrition.");
        }

        if (!request.IsolatedTestSettle)
        {
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Only test deposits are accepted in this environment. No real payment can be taken.");
        }

        if (!_trusted.IsConfigured)
        {
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.Blocked,
                "Trusted payment settlement is temporarily unavailable.");
        }

        // Ownership check under user RLS first.
        await using (var userScope = await _database.BeginAsync(userId, cancellationToken))
        {
            var gate = await EnsureRegularUserAsync(userScope.Db, userId, cancellationToken);
            if (gate is not null)
            {
                await userScope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(gate.Value);
            }

            var owned = await userScope.Db.Appointments.AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.AppointmentID == appointmentId && item.UserID == userId,
                    cancellationToken);
            await userScope.CommitAsync(cancellationToken);
            if (owned is null)
            {
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.NotFound,
                    "That appointment was not found.");
            }

            if (!string.Equals(owned.Status, PendingDepositStatus(), StringComparison.Ordinal))
            {
                if (string.Equals(owned.Status, BookedStatus, StringComparison.Ordinal))
                {
                    return await AlreadyBookedAsync(userId, appointmentId, cancellationToken);
                }

                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "That appointment is not awaiting a deposit.");
            }
        }

        // FR-068: lock, then check. On PostgreSQL the appointment row is locked first, so the hold
        // sweeper, another booking's release, or a second payment for the same appointment waits
        // for this transaction and then re-checks. The database trigger repeats the expiry check
        // with clock_timestamp() when the row becomes Booked.
        await using (var trusted = await _trusted.BeginAsync(cancellationToken))
        {
            var db = trusted.Db;
            if (db.Database.IsRelational())
            {
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM public.\"Appointments\" WHERE \"AppointmentID\" = {appointmentId} FOR UPDATE",
                    cancellationToken);
            }

            var appointment = await db.Appointments
                .FirstOrDefaultAsync(
                    item => item.AppointmentID == appointmentId && item.UserID == userId,
                    cancellationToken);
            if (appointment is null)
            {
                await trusted.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.NotFound,
                    "That appointment was not found.");
            }

            if (string.Equals(appointment.Status, BookedStatus, StringComparison.Ordinal))
            {
                await trusted.CommitAsync(cancellationToken);
                return await AlreadyBookedAsync(userId, appointmentId, cancellationToken);
            }

            if (!string.Equals(appointment.Status, PendingDepositStatus(), StringComparison.Ordinal))
            {
                await trusted.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "That appointment is not awaiting a deposit.");
            }

            if (AppointmentHold.IsExpired(appointment, UtcNow()))
            {
                // BR-052: an expired hold is cancelled and its slot released; it is never paid.
                await TryTransitionStatusAsync(
                    db, appointment, PendingDepositStatus(), CancelledStatus, cancellationToken);
                await trusted.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    AppointmentHold.ExpiredMessage);
            }

            // BR-050: 50% of the frozen price, in the frozen currency.
            var deposit = DepositOf(appointment.ConsultationPriceSnapshot);
            if (deposit <= 0)
            {
                await trusted.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.InvalidRequest,
                    "A positive deposit amount is required.");
            }

            var existingSucceeded = await db.Payments.AsNoTracking()
                .AnyAsync(
                    item => item.AppointmentID == appointmentId
                        && item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit
                        && item.Status == SucceededPaymentStatus,
                    cancellationToken);
            try
            {
                // Triggers require Succeeded deposit to exist before Status becomes Booked (BR-051).
                if (!existingSucceeded)
                {
                    db.Payments.Add(new Payment
                    {
                        PaymentID = Guid.NewGuid(),
                        UserID = userId,
                        AppointmentID = appointmentId,
                        Amount = deposit,
                        Currency = appointment.ConsultationCurrency,
                        Method = method,
                        Purpose = DomainRules.PaymentPurposes.AppointmentDeposit,
                        Provider = "IsolatedTest",
                        ProviderReference = $"fr063-isolated-test:{appointmentId:N}",
                        Status = SucceededPaymentStatus,
                        CreatedAt = _clock.GetUtcNow().UtcDateTime,
                    });
                    await db.SaveChangesAsync(cancellationToken);
                }

                // Guarded transition: only a row that is still PendingDeposit becomes Booked.
                if (!await TryTransitionStatusAsync(
                        db, appointment, PendingDepositStatus(), BookedStatus, cancellationToken))
                {
                    // Not committed: the deposit row above is rolled back with the transaction.
                    return await AfterLostPaymentRaceAsync(userId, appointmentId, cancellationToken);
                }

                await trusted.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception)
            {
                var detail = DescribeDbFailure(exception);
                if (string.Equals(detail, "deposit_hold_expired", StringComparison.Ordinal))
                {
                    return MealPlanResult<AppointmentBookingResponse>.Fail(
                        MealPlanOutcome.Conflict,
                        AppointmentHold.ExpiredMessage);
                }

                if (string.Equals(detail, "UX_Payments_OneSucceededDeposit", StringComparison.Ordinal)
                    || string.Equals(detail, "deposit_already_settled", StringComparison.Ordinal))
                {
                    // A concurrent payment for the same appointment won (BR-053): answer with it.
                    return await AfterLostPaymentRaceAsync(userId, appointmentId, cancellationToken);
                }

                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    string.IsNullOrWhiteSpace(detail)
                        ? "The deposit could not be settled for that appointment."
                        : $"The deposit could not be settled for that appointment ({detail}).");
            }
        }

        await using var after = await _database.BeginAsync(userId, cancellationToken);
        var fresh = await after.Db.Appointments.AsNoTracking()
            .FirstAsync(item => item.AppointmentID == appointmentId, cancellationToken);
        var response = await MapAppointmentAsync(after.Db, fresh, forDietitian: false, cancellationToken);
        await after.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingResponse>.Ok(response with { IsolatedTestDeposit = true });
    }

    /// <summary>BR-053: paying an already confirmed appointment returns that confirmation; nothing is charged again.</summary>
    private async Task<MealPlanResult<AppointmentBookingResponse>> AlreadyBookedAsync(
        Guid userId,
        Guid appointmentId,
        CancellationToken cancellationToken)
    {
        await using var read = await _database.BeginAsync(userId, cancellationToken);
        var row = await read.Db.Appointments.AsNoTracking()
            .FirstAsync(item => item.AppointmentID == appointmentId, cancellationToken);
        var mapped = await MapAppointmentAsync(read.Db, row, forDietitian: false, cancellationToken);
        await read.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingResponse>.Ok(mapped with { IsolatedTestDeposit = true });
    }

    /// <summary>
    /// This payment did not confirm the appointment because a concurrent request changed it first:
    /// another payment (then it is Booked and that confirmation is returned) or expiry/cancellation.
    /// </summary>
    private async Task<MealPlanResult<AppointmentBookingResponse>> AfterLostPaymentRaceAsync(
        Guid userId,
        Guid appointmentId,
        CancellationToken cancellationToken)
    {
        await using var read = await _database.BeginAsync(userId, cancellationToken);
        var row = await read.Db.Appointments.AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.AppointmentID == appointmentId && item.UserID == userId,
                cancellationToken);
        await read.CommitAsync(cancellationToken);
        if (row is not null && string.Equals(row.Status, BookedStatus, StringComparison.Ordinal))
        {
            return await AlreadyBookedAsync(userId, appointmentId, cancellationToken);
        }

        var holdEnded = row is not null
            && string.Equals(row.Status, CancelledStatus, StringComparison.Ordinal)
            && UtcNow() >= AppointmentHold.ExpiresAt(row.CreatedAt, row.StartsAt);
        return MealPlanResult<AppointmentBookingResponse>.Fail(
            MealPlanOutcome.Conflict,
            holdEnded ? AppointmentHold.ExpiredMessage : "That appointment is not awaiting a deposit.");
    }

    private bool IsolatedTestDepositsAllowed() =>
        _options.IsolatedTestDepositsEnabled
        || string.Equals(_environment.EnvironmentName, "Fr060Isolated", StringComparison.Ordinal);

    /// <summary>
    /// FR-068: cancels expired holds (any user's) that overlap a time about to be booked. Needs the
    /// trusted login because RLS hides and protects other users' rows; without it, only the
    /// caller's own holds were released and the database overlap constraint decides.
    /// </summary>
    private async Task ReleaseExpiredOverlappingAsync(
        Guid dietitianId,
        DateTime startsAt,
        DateTime endsAt,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return;
        }

        await using var trusted = await _trusted.BeginAsync(cancellationToken);
        await AppointmentHold.ReleaseExpiredAsync(
            trusted.Db, UtcNow(), cancellationToken, dietitianId, startsAt, endsAt);
        await trusted.CommitAsync(cancellationToken);
    }

    private const int MaxIdempotencyChain = 32;

    /// <summary>The caller's in-progress appointment for this exact request, if one now exists.</summary>
    private async Task<AppointmentBookingResponse?> ReplayDuplicateAsync(
        ApplicationDbContext db,
        Guid userId,
        CreateAppointmentBookingRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return null;
        }

        var target = await ResolveIdempotentTargetAsync(
            db, userId, request.DietitianId, request.IdempotencyKey, UtcNow(), cancellationToken);
        return target.Replay is null
            ? null
            : await MapAppointmentAsync(db, target.Replay, forDietitian: false, cancellationToken);
    }

    private async Task<AppointmentBookingResponse?> ReplayAfterInsertRaceAsync(
        Guid userId,
        CreateAppointmentBookingRequest request,
        CancellationToken cancellationToken)
    {
        await using var retry = await _database.BeginAsync(userId, cancellationToken);
        var target = await ResolveIdempotentTargetAsync(
            retry.Db, userId, request.DietitianId, request.IdempotencyKey!, UtcNow(), cancellationToken);
        AppointmentBookingResponse? mapped = null;
        if (target.Replay is not null)
        {
            mapped = await MapAppointmentAsync(retry.Db, target.Replay, forDietitian: false, cancellationToken);
        }

        await retry.CommitAsync(cancellationToken);
        return mapped;
    }

    private sealed record IdempotentTarget(Appointment? Replay, Guid NewAppointmentId, bool ForeignConflict);

    /// <summary>
    /// FR-063 duplicate protection, corrected 2026-12-12 for FR-067 verification. The key maps to a
    /// deterministic AppointmentID. That appointment is replayed only while it is the same request
    /// still in progress (same dietitian, PendingDeposit or Booked). A Cancelled, Rescheduled or
    /// Completed appointment is history, never a "new" booking: the next id in a deterministic chain
    /// (derived from the old appointment's id) is used instead, so the new booking gets a fresh id
    /// and the current price, while concurrent duplicates of that new attempt still collide on one id.
    /// </summary>
    private static async Task<IdempotentTarget> ResolveIdempotentTargetAsync(
        ApplicationDbContext db,
        Guid userId,
        Guid dietitianId,
        string key,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var trimmed = key.Trim();
        var id = DeterministicId(userId, trimmed);
        for (var step = 0; step < MaxIdempotencyChain; step++)
        {
            var row = await db.Appointments.AsNoTracking()
                .FirstOrDefaultAsync(item => item.AppointmentID == id, cancellationToken);
            if (row is null)
            {
                return new IdempotentTarget(null, id, false);
            }

            if (row.UserID != userId)
            {
                return new IdempotentTarget(null, id, true);
            }

            if (IsReplayableBooking(row, dietitianId, nowUtc))
            {
                return new IdempotentTarget(row, id, false);
            }

            id = DeterministicId(userId, $"{trimmed}#after:{row.AppointmentID:N}");
        }

        // Pathological reuse of one key: fall back to a fresh id (no replay possible).
        return new IdempotentTarget(null, Guid.NewGuid(), false);
    }

    // FR-068: an expired hold is not "the same request still in progress"; it is never replayed.
    private static bool IsReplayableBooking(Appointment row, Guid dietitianId, DateTime nowUtc) =>
        row.DietitianID == dietitianId
        && ((string.Equals(row.Status, PendingDepositStatus(), StringComparison.Ordinal)
                && !AppointmentHold.IsExpired(row, nowUtc))
            || string.Equals(row.Status, BookedStatus, StringComparison.Ordinal));

    private static Guid DeterministicId(Guid userId, string key)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{userId:N}:{key}"));
        Span<byte> guid = stackalloc byte[16];
        bytes.AsSpan(0, 16).CopyTo(guid);
        return new Guid(guid);
    }

    private async Task<AppointmentBookingResponse> MapAppointmentAsync(
        ApplicationDbContext db,
        Appointment row,
        bool forDietitian,
        CancellationToken cancellationToken)
    {
        // Dietitians never receive payment records (payments_access RLS hides them, and the
        // response must not leak them either). Clients read their own deposit row as before.
        var payment = forDietitian
            ? null
            : await db.Payments.AsNoTracking()
                .Where(item =>
                    item.AppointmentID == row.AppointmentID
                    && item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit)
                .OrderByDescending(SettledFirst)
                .ThenByDescending(item => item.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);

        string? dietitianName = null;
        string? clientName = null;
        // Display names may be blocked by users_select; leave null when unseen.
        try
        {
            if (!forDietitian)
            {
                var dietitian = await db.Users.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.UserID == row.DietitianID, cancellationToken);
                dietitianName = EmptyToNull(dietitian?.FullName);
            }
            else
            {
                var client = await db.Users.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.UserID == row.UserID, cancellationToken);
                clientName = EmptyToNull(client?.FullName);
            }
        }
        catch
        {
            dietitianName = null;
            clientName = null;
        }

        string? clinicAddress = null;
        try
        {
            var dietitian = await db.Dietitians.AsNoTracking()
                .FirstOrDefaultAsync(item => item.DietitianID == row.DietitianID, cancellationToken);
            if (dietitian?.ClinicID is Guid clinicId)
            {
                var clinic = await db.Clinics.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.ClinicID == clinicId, cancellationToken);
                clinicAddress = EmptyToNull(clinic?.Address);
            }
        }
        catch
        {
            clinicAddress = null;
        }

        // FR-065 relationship, eligibility, and deposit-record outcome.
        Guid? rescheduledTo = null;
        if (string.Equals(row.Status, RescheduledStatus, StringComparison.Ordinal))
        {
            rescheduledTo = await db.Appointments.AsNoTracking()
                .Where(item => item.RescheduledFromAppointmentID == row.AppointmentID)
                .Select(item => (Guid?)item.AppointmentID)
                .FirstOrDefaultAsync(cancellationToken);
        }

        // FR-065: the dietitian gets only the appointment-level outcome (for example
        // RefundRecorded), derived server-side from the deposit status. No payment data is returned.
        var depositStatus = forDietitian
            ? await DepositStatusForDietitianOutcomeAsync(db, row, cancellationToken)
            : payment?.Status;

        return BuildAppointmentResponse(
            row, forDietitian, payment, dietitianName, clientName, clinicAddress, rescheduledTo, depositStatus);
    }

    /// <summary>
    /// The user's appointment list. Same responses as <see cref="MapAppointmentAsync"/> for each
    /// row, but each lookup is one query for the whole list, so the number of database round trips no longer
    /// grows with the number of appointments. Runs in the caller's user transaction, under the same RLS.
    /// </summary>
    private async Task<List<AppointmentBookingResponse>> MapAppointmentListAsync(
        ApplicationDbContext db,
        IReadOnlyList<Appointment> rows,
        CancellationToken cancellationToken)
    {
        var items = new List<AppointmentBookingResponse>(rows.Count);
        if (rows.Count == 0)
        {
            return items;
        }

        var appointmentIds = rows.Select(item => item.AppointmentID).Distinct().ToList();

        // Clients read their own deposit rows.
        var paymentKeys = appointmentIds.Select(id => (Guid?)id).ToList();
        var paymentRows = await db.Payments.AsNoTracking()
            .Where(item =>
                item.AppointmentID != null
                && paymentKeys.Contains(item.AppointmentID)
                && item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit)
            .ToListAsync(cancellationToken);
        var payments = PickDepositPerAppointment(paymentRows);

        // Display names may be blocked by users_select; leave null when unseen.
        var names = new Dictionary<Guid, string?>();
        try
        {
            var nameIds = rows.Select(item => item.DietitianID).Distinct().ToList();
            names = await db.Users.AsNoTracking()
                .Where(item => nameIds.Contains(item.UserID))
                .ToDictionaryAsync(item => item.UserID, item => EmptyToNull(item.FullName), cancellationToken);
        }
        catch
        {
            names = new Dictionary<Guid, string?>();
        }

        var clinicAddresses = new Dictionary<Guid, string?>();
        try
        {
            var dietitianIds = rows.Select(item => item.DietitianID).Distinct().ToList();
            var dietitianClinics = await db.Dietitians.AsNoTracking()
                .Where(item => dietitianIds.Contains(item.DietitianID) && item.ClinicID != null)
                .Select(item => new { item.DietitianID, ClinicID = item.ClinicID!.Value })
                .ToListAsync(cancellationToken);
            if (dietitianClinics.Count > 0)
            {
                var clinicIds = dietitianClinics.Select(item => item.ClinicID).Distinct().ToList();
                var addresses = await db.Clinics.AsNoTracking()
                    .Where(item => clinicIds.Contains(item.ClinicID))
                    .ToDictionaryAsync(item => item.ClinicID, item => EmptyToNull(item.Address), cancellationToken);
                foreach (var link in dietitianClinics)
                {
                    clinicAddresses[link.DietitianID] = addresses.GetValueOrDefault(link.ClinicID);
                }
            }
        }
        catch
        {
            clinicAddresses = new Dictionary<Guid, string?>();
        }

        var rescheduledIds = rows
            .Where(item => string.Equals(item.Status, RescheduledStatus, StringComparison.Ordinal))
            .Select(item => item.AppointmentID)
            .ToList();
        var replacements = new Dictionary<Guid, Guid>();
        if (rescheduledIds.Count > 0)
        {
            var rescheduledKeys = rescheduledIds.Select(id => (Guid?)id).ToList();
            var links = await db.Appointments.AsNoTracking()
                .Where(item =>
                    item.RescheduledFromAppointmentID != null
                    && rescheduledKeys.Contains(item.RescheduledFromAppointmentID))
                .Select(item => new { From = item.RescheduledFromAppointmentID!.Value, item.AppointmentID })
                .ToListAsync(cancellationToken);
            foreach (var link in links)
            {
                replacements.TryAdd(link.From, link.AppointmentID);
            }
        }

        foreach (var row in rows)
        {
            var payment = payments.GetValueOrDefault(row.AppointmentID);
            Guid? rescheduledTo = replacements.TryGetValue(row.AppointmentID, out var replacementId)
                ? replacementId
                : null;
            items.Add(BuildAppointmentResponse(
                row,
                forDietitian: false,
                payment,
                names.GetValueOrDefault(row.DietitianID),
                clientName: null,
                clinicAddresses.GetValueOrDefault(row.DietitianID),
                rescheduledTo,
                payment?.Status));
        }

        return items;
    }

    /// <summary>The deposit shown for each appointment: the same choice as the per-appointment query.</summary>
    private static Dictionary<Guid, Payment> PickDepositPerAppointment(IEnumerable<Payment> payments)
    {
        var settledFirst = SettledFirst.Compile();
        return payments
            .Where(item => item.AppointmentID is not null)
            .GroupBy(item => item.AppointmentID!.Value)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderByDescending(settledFirst)
                    .ThenByDescending(item => item.CreatedAt)
                    .First());
    }

    /// <summary>
    /// FR-065, batched form of <see cref="DepositStatusForDietitianOutcomeAsync"/>: the deposit status of each
    /// Cancelled row and replacement, read in one query on the same login the per-row lookup uses.
    /// </summary>
    private async Task<Dictionary<Guid, string?>> DepositStatusesForDietitianOutcomeAsync(
        ApplicationDbContext userDb,
        IReadOnlyList<Appointment> rows,
        CancellationToken cancellationToken)
    {
        var neededIds = rows
            .Where(row => string.Equals(row.Status, CancelledStatus, StringComparison.Ordinal)
                || row.RescheduledFromAppointmentID is not null)
            .Select(row => row.AppointmentID)
            .Distinct()
            .ToList();
        if (neededIds.Count == 0)
        {
            return new Dictionary<Guid, string?>();
        }

        if (!_trusted.IsConfigured)
        {
            return await DepositStatusesAsync(userDb, neededIds, cancellationToken);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var statuses = await DepositStatusesAsync(scope.Db, neededIds, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return statuses;
    }

    private static async Task<Dictionary<Guid, string?>> DepositStatusesAsync(
        ApplicationDbContext db,
        IReadOnlyCollection<Guid> appointmentIds,
        CancellationToken cancellationToken)
    {
        var paymentKeys = appointmentIds.Select(id => (Guid?)id).ToList();
        var paymentRows = await db.Payments.AsNoTracking()
            .Where(item =>
                item.AppointmentID != null
                && paymentKeys.Contains(item.AppointmentID)
                && item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit)
            .ToListAsync(cancellationToken);
        return PickDepositPerAppointment(paymentRows)
            .ToDictionary(pair => pair.Key, pair => (string?)pair.Value.Status);
    }

    /// <summary>Builds one appointment response from its already-loaded lookups (shared by both paths).</summary>
    private AppointmentBookingResponse BuildAppointmentResponse(
        Appointment row,
        bool forDietitian,
        Payment? payment,
        string? dietitianName,
        string? clientName,
        string? clinicAddress,
        Guid? rescheduledTo,
        string? depositStatus)
    {
        var deposit = row.RequiredDepositAmount > 0
            ? row.RequiredDepositAmount
            : DepositOf(row.ConsultationPriceSnapshot);

        var isInPerson = string.Equals(row.Mode, "InPerson", StringComparison.OrdinalIgnoreCase);
        // FR-064: only expose clinic address when the persisted appointment is InPerson.
        var applicableClinic = isInPerson ? clinicAddress : null;
        var consultationDetail = BuildConsultationDetail(row.Mode, applicableClinic);

        var now = UtcNow();
        var canCancel = forDietitian
            ? DietitianCancelRefusal(row, now) is null
            : UserCancelRefusal(row, now) is null;
        var canReschedule = !forDietitian && RescheduleRefusal(row, now) is null;
        DateTimeOffset? cancellationCutoff =
            !forDietitian && string.Equals(row.Status, BookedStatus, StringComparison.Ordinal)
                ? ToOffset(row.StartsAt - UserCancellationNotice)
                : null;
        var depositOutcome = DescribeDepositOutcome(row, depositStatus);

        return new AppointmentBookingResponse
        {
            AppointmentId = row.AppointmentID,
            DietitianId = row.DietitianID,
            DietitianDisplayName = dietitianName,
            ClientUserId = forDietitian ? row.UserID : null,
            ClientDisplayName = forDietitian ? clientName : null,
            StartsAt = ToOffset(row.StartsAt),
            EndsAt = ToOffset(row.EndsAt),
            Mode = row.Mode,
            Status = row.Status,
            ConsultationPriceSnapshot = row.ConsultationPriceSnapshot,
            ConsultationCurrency = row.ConsultationCurrency,
            RequiredDepositAmount = deposit,
            PaymentId = payment?.PaymentID,
            PaymentStatus = payment?.Status,
            PaymentMethod = payment?.Method,
            IsolatedTestDeposit = string.Equals(payment?.Provider, "IsolatedTest", StringComparison.Ordinal),
            ClinicAddress = applicableClinic,
            ConsultationDetail = consultationDetail,
            RescheduledFromAppointmentId = row.RescheduledFromAppointmentID,
            RescheduledToAppointmentId = rescheduledTo,
            CanCancel = canCancel,
            CanReschedule = canReschedule,
            CancellationCutoffAt = cancellationCutoff,
            DepositOutcome = depositOutcome,
            HoldExpiresAt = AppointmentHold.IsPendingDeposit(row)
                ? ToOffset(AppointmentHold.ExpiresAt(row.CreatedAt, row.StartsAt))
                : null,
            HoldExpired = AppointmentHold.IsExpired(row, now),
        };
    }

    private static string? DescribeDepositOutcome(Appointment row, string? paymentStatus)
    {
        if (string.Equals(row.Status, RescheduledStatus, StringComparison.Ordinal))
        {
            return "TransferredToReplacement";
        }

        if (string.Equals(row.Status, CancelledStatus, StringComparison.Ordinal))
        {
            return paymentStatus switch
            {
                RefundedPaymentStatus => "RefundRecorded",
                SucceededPaymentStatus => "Retained",
                _ => null,
            };
        }

        if (row.RescheduledFromAppointmentID is not null
            && string.Equals(paymentStatus, SucceededPaymentStatus, StringComparison.Ordinal))
        {
            return "TransferredFromOriginal";
        }

        return null;
    }

    /// <summary>
    /// FR-065. Status of the appointment's deposit, read only to describe the outcome to the
    /// dietitian. Only needed for Cancelled rows and replacements. Uses the trusted login
    /// (SELECT only) because payments_access RLS hides client payments from dietitians; the
    /// value never leaves the server except as <see cref="AppointmentBookingResponse.DepositOutcome"/>.
    /// </summary>
    private async Task<string?> DepositStatusForDietitianOutcomeAsync(
        ApplicationDbContext userDb,
        Appointment row,
        CancellationToken cancellationToken)
    {
        var needed = string.Equals(row.Status, CancelledStatus, StringComparison.Ordinal)
            || row.RescheduledFromAppointmentID is not null;
        if (!needed)
        {
            return null;
        }

        if (!_trusted.IsConfigured)
        {
            return await DepositStatusAsync(userDb, row.AppointmentID, cancellationToken);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var status = await DepositStatusAsync(scope.Db, row.AppointmentID, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return status;
    }

    private static Task<string?> DepositStatusAsync(
        ApplicationDbContext db,
        Guid appointmentId,
        CancellationToken cancellationToken) =>
        db.Payments.AsNoTracking()
            .Where(item =>
                item.AppointmentID == appointmentId
                && item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit)
            .OrderByDescending(SettledFirst)
            .ThenByDescending(item => item.CreatedAt)
            .Select(item => (string?)item.Status)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// FR-069: the settled deposit (Succeeded, or Refunded after a dietitian cancellation) is the one shown,
    /// even when a later failed or late attempt exists. Otherwise the newest attempt.
    /// </summary>
    private static readonly System.Linq.Expressions.Expression<Func<Payment, bool>> SettledFirst =
        item => item.Status == "Succeeded" || item.Status == "Refunded";

    private DateTime UtcNow() => _clock.GetUtcNow().UtcDateTime;

    /// <summary>FR-064 consultation detail from persisted mode. Never invents meeting links.</summary>
    private static string? BuildConsultationDetail(string? mode, string? clinicAddress)
    {
        if (string.Equals(mode, "Online", StringComparison.OrdinalIgnoreCase))
        {
            return "Online consultation";
        }

        if (string.Equals(mode, "InPerson", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrWhiteSpace(clinicAddress)
                ? "In-person consultation"
                : $"In-person consultation · {clinicAddress.Trim()}";
        }

        return null;
    }

    private static bool ModeOffered(Dietitian dietitian, string appointmentMode) =>
        appointmentMode switch
        {
            "Online" => dietitian.OffersOnline,
            "InPerson" => dietitian.OffersInPerson,
            _ => false,
        };

    private static string? NormalizeAppointmentMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return null;
        }

        var trimmed = mode.Trim();
        return DomainRules.AppointmentModes.All.FirstOrDefault(item =>
            string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static string? NormalizePaymentMethod(string? method)
    {
        if (string.IsNullOrWhiteSpace(method))
        {
            return null;
        }

        var trimmed = method.Trim();
        return DomainRules.PaymentMethods.All.FirstOrDefault(item =>
            string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    // FR-067: a missing, zero or negative price, or a missing currency, is "no price configured".
    private static (decimal? Price, string? Currency) PublicPrice(decimal? price, string? currency)
    {
        if (price is null || price <= 0 || string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3)
        {
            return (null, null);
        }

        return (price, currency.Trim().ToUpperInvariant());
    }

    /// <summary>Matches SQL ROUND(snapshot * 0.5, 2) / RequiredDepositAmount.</summary>
    public static decimal DepositOf(decimal consultationPrice) =>
        Math.Round(consultationPrice * 0.5m, 2, MidpointRounding.AwayFromZero);

    private static string OpenStatus() =>
        DomainRules.AvailabilityStatuses.All.First(status =>
            string.Equals(status, "Open", StringComparison.Ordinal));

    private static string PendingDepositStatus() =>
        DomainRules.AppointmentStatuses.All.First(status =>
            string.Equals(status, "PendingDeposit", StringComparison.Ordinal));

    private static DateTimeOffset ToOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? DescribeDbFailure(DbUpdateException exception)
    {
        var message = exception.InnerException?.Message ?? exception.Message;
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        // Surface stable trigger / privilege markers only — never connection strings.
        foreach (var marker in new[]
                 {
                     "payment_writes_require_trusted_backend",
                     "booked_requires_matching_deposit",
                     "deposit_amount_mismatch",
                     "deposit_already_settled",
                     "deposit_hold_expired",
                     "permission denied for schema auth",
                     "UX_Payments_OneSucceededDeposit",
                     "EX_Appointments_Dietitian_NoOverlap",
                 })
        {
            if (message.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return marker;
            }
        }

        return null;
    }

    internal static async Task<MealPlanOutcome?> EnsureRegularUserAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        if (user is null)
        {
            return MealPlanOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.User, StringComparison.Ordinal))
        {
            return MealPlanOutcome.NotRegularUser;
        }

        return null;
    }

    private static async Task<MealPlanOutcome?> EnsureDietitianAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(item => item.UserID == userId, cancellationToken);
        return DietitianGate(user?.Role);
    }

    private static MealPlanOutcome? DietitianGate(string? role)
    {
        if (role is null)
        {
            return MealPlanOutcome.NotFound;
        }

        return string.Equals(role, DomainRules.Roles.Dietitian, StringComparison.Ordinal)
            ? null
            : MealPlanOutcome.NotDietitian;
    }
}
