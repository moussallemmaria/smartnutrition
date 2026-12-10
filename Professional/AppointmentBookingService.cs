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

    /// <summary>Own PendingDeposit rows older than this may be cancelled before a new booking.</summary>
    public int PendingDepositHoldMinutes { get; set; } = 30;
}

/// <summary>
/// FR-063 Appointment Booking. Regular Users create PendingDeposit appointments against
/// Open availability, then settle the required half-price deposit through the trusted
/// backend. Never trusts client-supplied prices, user ids, or payment success flags
/// without IsolatedTestSettle in an allowed environment.
/// </summary>
public sealed class AppointmentBookingService
{
    private static readonly TimeSpan DefaultHold = TimeSpan.FromMinutes(30);

    private readonly IUserDatabase _database;
    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;
    private readonly IHostEnvironment _environment;
    private readonly AppointmentBookingOptions _options;

    public AppointmentBookingService(
        IUserDatabase database,
        ITrustedDatabase trusted,
        TimeProvider clock,
        IHostEnvironment environment,
        IOptions<AppointmentBookingOptions>? options = null)
    {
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
        CancellationToken cancellationToken)
    {
        await using var scope = await _database.BeginAsync(userId, cancellationToken);
        var db = scope.Db;

        var gate = await EnsureRegularUserAsync(db, userId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BookableAvailabilityListResponse>.Fail(gate.Value);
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

        var price = PublicPrice(dietitian.ConsultationPrice, dietitian.ConsultationCurrency);
        if (price.Price is null || price.Currency is null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<BookableAvailabilityListResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "This dietitian does not have a consultation price configured.");
        }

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
            _trusted, db, dietitianId, cancellationToken);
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
            RequiredDepositAmount = DepositOf(price.Price.Value),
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

        await CancelOwnExpiredPendingAsync(db, userId, cancellationToken);

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await FindIdempotentAsync(db, userId, request.IdempotencyKey, cancellationToken);
            if (existing is not null)
            {
                var mapped = await MapAppointmentAsync(db, existing, forDietitian: false, cancellationToken);
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Ok(mapped);
            }
        }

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
            _trusted, db, request.DietitianId, cancellationToken);
        if (!AvailabilityEligibility.IsEligibleOpenWindow(
                window.Status,
                window.StartsAt,
                window.EndsAt,
                now,
                blocking,
                window.Mode,
                appointmentMode))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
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
        };

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            // Store idempotency in ProviderReference-style notes is unavailable; use RescheduledFrom null
            // and track via a deterministic AppointmentID derived from key+user when key present.
            appointment.AppointmentID = DeterministicId(userId, request.IdempotencyKey.Trim());
            var prior = await db.Appointments.AsNoTracking()
                .FirstOrDefaultAsync(item => item.AppointmentID == appointment.AppointmentID, cancellationToken);
            if (prior is not null)
            {
                if (prior.UserID != userId)
                {
                    await scope.CommitAsync(cancellationToken);
                    return MealPlanResult<AppointmentBookingResponse>.Fail(
                        MealPlanOutcome.Conflict,
                        "That booking request conflicts with an existing appointment.");
                }

                var mappedPrior = await MapAppointmentAsync(db, prior, forDietitian: false, cancellationToken);
                await scope.CommitAsync(cancellationToken);
                return MealPlanResult<AppointmentBookingResponse>.Ok(mappedPrior);
            }
        }

        // Re-check blockers immediately before insert. Prefer trusted (cross-user) visibility;
        // without a DB exclusion constraint this remains best-effort under true races.
        var blockingAgain = await AvailabilityEligibility.LoadBlockingIntervalsForEligibilityAsync(
            _trusted, db, request.DietitianId, cancellationToken);
        if (AvailabilityEligibility.OverlapsAnyBlocking(window.StartsAt, window.EndsAt, blockingAgain))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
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
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That time is no longer available.");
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

        var items = new List<AppointmentBookingResponse>();
        foreach (var row in rows)
        {
            items.Add(await MapAppointmentAsync(db, row, forDietitian: false, cancellationToken));
        }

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

        var gate = await EnsureDietitianAsync(db, dietitianId, cancellationToken);
        if (gate is not null)
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingListResponse>.Fail(gate.Value);
        }

        var rows = await db.Appointments.AsNoTracking()
            .Where(item => item.DietitianID == dietitianId)
            .OrderByDescending(item => item.StartsAt)
            .ToListAsync(cancellationToken);

        var items = new List<AppointmentBookingResponse>();
        foreach (var row in rows)
        {
            items.Add(await MapAppointmentAsync(db, row, forDietitian: true, cancellationToken));
        }

        await scope.CommitAsync(cancellationToken);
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

    public async Task<MealPlanResult<AppointmentBookingResponse>> CancelPendingAsync(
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

        if (!string.Equals(row.Status, PendingDepositStatus(), StringComparison.Ordinal))
        {
            await scope.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.Conflict,
                "Only pending-deposit appointments can be cancelled here.");
        }

        row.Status = "Cancelled";
        await db.SaveChangesAsync(cancellationToken);
        var response = await MapAppointmentAsync(db, row, forDietitian: false, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingResponse>.Ok(response);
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

        if (!request.IsolatedTestSettle || !IsolatedTestDepositsAllowed())
        {
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.InvalidRequest,
                "Live payment-provider settlement is not configured. "
                + "In the isolated environment, retry with isolatedTestSettle=true (test mode only — not a real charge).");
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
                if (string.Equals(owned.Status, "Booked", StringComparison.Ordinal))
                {
                    await using var read = await _database.BeginAsync(userId, cancellationToken);
                    var mapped = await MapAppointmentAsync(read.Db, owned, forDietitian: false, cancellationToken);
                    await read.CommitAsync(cancellationToken);
                    return MealPlanResult<AppointmentBookingResponse>.Ok(mapped with { IsolatedTestDeposit = true });
                }

                return MealPlanResult<AppointmentBookingResponse>.Fail(
                    MealPlanOutcome.Conflict,
                    "That appointment is not awaiting a deposit.");
            }
        }

        await using var trusted = await _trusted.BeginAsync(cancellationToken);
        var db = trusted.Db;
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

        if (string.Equals(appointment.Status, "Booked", StringComparison.Ordinal))
        {
            var already = await MapAppointmentAsync(db, appointment, forDietitian: false, cancellationToken);
            await trusted.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Ok(already with { IsolatedTestDeposit = true });
        }

        if (!string.Equals(appointment.Status, PendingDepositStatus(), StringComparison.Ordinal))
        {
            await trusted.CommitAsync(cancellationToken);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.Conflict,
                "That appointment is not awaiting a deposit.");
        }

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
                    && item.Status == "Succeeded",
                cancellationToken);
        try
        {
            // Triggers require Succeeded deposit to exist before Status becomes Booked.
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
                    Status = "Succeeded",
                    CreatedAt = _clock.GetUtcNow().UtcDateTime,
                });
                await db.SaveChangesAsync(cancellationToken);
            }

            appointment.Status = "Booked";
            await db.SaveChangesAsync(cancellationToken);
            await trusted.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            var detail = DescribeDbFailure(exception);
            return MealPlanResult<AppointmentBookingResponse>.Fail(
                MealPlanOutcome.Conflict,
                string.IsNullOrWhiteSpace(detail)
                    ? "The deposit could not be settled for that appointment."
                    : $"The deposit could not be settled for that appointment ({detail}).");
        }

        await using var after = await _database.BeginAsync(userId, cancellationToken);
        var fresh = await after.Db.Appointments.AsNoTracking()
            .FirstAsync(item => item.AppointmentID == appointmentId, cancellationToken);
        var response = await MapAppointmentAsync(after.Db, fresh, forDietitian: false, cancellationToken);
        await after.CommitAsync(cancellationToken);
        return MealPlanResult<AppointmentBookingResponse>.Ok(response with { IsolatedTestDeposit = true });
    }

    private bool IsolatedTestDepositsAllowed() =>
        _options.IsolatedTestDepositsEnabled
        || string.Equals(_environment.EnvironmentName, "Fr060Isolated", StringComparison.Ordinal);

    private TimeSpan HoldDuration()
    {
        var minutes = _options.PendingDepositHoldMinutes;
        return minutes > 0 ? TimeSpan.FromMinutes(minutes) : DefaultHold;
    }

    private async Task CancelOwnExpiredPendingAsync(
        ApplicationDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var cutoff = _clock.GetUtcNow().UtcDateTime - HoldDuration();
        var pending = PendingDepositStatus();
        var expired = await db.Appointments
            .Where(item =>
                item.UserID == userId
                && item.Status == pending
                && item.StartsAt < cutoff)
            .ToListAsync(cancellationToken);
        // Also expire holds that were created long ago relative to now even if start is future:
        // use CreatedAt is unavailable on Appointment — expire by StartsAt < now as well.
        var past = await db.Appointments
            .Where(item =>
                item.UserID == userId
                && item.Status == pending
                && item.StartsAt < _clock.GetUtcNow().UtcDateTime)
            .ToListAsync(cancellationToken);

        foreach (var row in expired.Concat(past).DistinctBy(item => item.AppointmentID))
        {
            row.Status = "Cancelled";
        }

        if (expired.Count > 0 || past.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task<Appointment?> FindIdempotentAsync(
        ApplicationDbContext db,
        Guid userId,
        string key,
        CancellationToken cancellationToken)
    {
        var id = DeterministicId(userId, key.Trim());
        return await db.Appointments.AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.AppointmentID == id && item.UserID == userId,
                cancellationToken);
    }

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
        var payment = await db.Payments.AsNoTracking()
            .Where(item =>
                item.AppointmentID == row.AppointmentID
                && item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit)
            .OrderByDescending(item => item.CreatedAt)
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

        var deposit = row.RequiredDepositAmount > 0
            ? row.RequiredDepositAmount
            : DepositOf(row.ConsultationPriceSnapshot);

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

        var isInPerson = string.Equals(row.Mode, "InPerson", StringComparison.OrdinalIgnoreCase);
        // FR-064: only expose clinic address when the persisted appointment is InPerson.
        var applicableClinic = isInPerson ? clinicAddress : null;
        var consultationDetail = BuildConsultationDetail(row.Mode, applicableClinic);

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
        };
    }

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

    private static (decimal? Price, string? Currency) PublicPrice(decimal? price, string? currency)
    {
        if (price is null || string.IsNullOrWhiteSpace(currency) || currency.Trim().Length != 3)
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

    private static async Task<MealPlanOutcome?> EnsureRegularUserAsync(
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
        if (user is null)
        {
            return MealPlanOutcome.NotFound;
        }

        if (!string.Equals(user.Role, DomainRules.Roles.Dietitian, StringComparison.Ordinal))
        {
            return MealPlanOutcome.NotDietitian;
        }

        return null;
    }
}
