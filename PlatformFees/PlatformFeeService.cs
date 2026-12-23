using Microsoft.EntityFrameworkCore;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.PlatformFees;

namespace SmartNutrition.PlatformFees;

/// <summary>
/// FR-075 Platform Clinic Fee (BR-077 to BR-094).
/// <list type="bullet">
/// <item>One platform-wide monthly price in USD, kept as append-only history (PlatformFeeSchedules). A new price
/// applies to future months only; the very first price may start in the current month (BR-077, BR-078, BR-087).</item>
/// <item>One permanent fee record per clinic and Asia/Beirut calendar month, from the clinic's billing start, due on
/// the 10th, with the price in effect copied into it (BR-080 to BR-082, BR-090). Created by the FR-068 sweep and
/// when fees are read, at most once, under one transaction-level lock shared with price changes.</item>
/// <item>Overdue is derived (Due after the due date) and never stored; there are no penalties or restrictions
/// (BR-084 to BR-086).</item>
/// <item>A clinic administrator (stored role ClinicAdmin) sees only fees of clinics they manage; another clinic's
/// answers 404 and other roles 403. Only the stored System Administrator role (Admin) configures prices, lists
/// fees across clinics and waives a Due fee with a reason, never while a payment attempt is Pending (BR-089,
/// BR-091, BR-094).</item>
/// </list>
/// Everything runs on the trusted login with the owner or role filter in every statement. The database
/// (Scripts/ApplyPlatformClinicFees.sql) enforces the same rules and re-checks the declared System Administrator.
/// </summary>
public sealed class PlatformFeeService
{
    public const string Currency = "USD";
    public const decimal MaxAmount = 100000m;
    public const int MaxMonthsAhead = 24;
    public const int MaxCatchUpMonths = 36;
    public const int WaiverReasonMinLength = 3;
    public const int WaiverReasonMaxLength = 500;
    public const int MaxListedFees = 500;

    internal const string PricingLockSql =
        "SELECT pg_advisory_xact_lock(hashtextextended('smartnutrition.fr075.platform_fee_pricing', 0))";

    public static class Messages
    {
        public const string ClinicForbidden = "Platform fees are available to clinic administrators.";
        public const string AdminForbidden = "Platform fee administration is available to the System Administrator.";
        public const string ClinicNotFound = "This clinic was not found.";
        public const string FeeNotFound = "This fee was not found.";
        public const string Unavailable = "Platform fees are temporarily unavailable. Please try again shortly.";
        public const string Invalid = "Check the fee details.";
        public const string AmountRequired = "Enter the monthly fee amount.";
        public const string AmountRange = "The monthly fee must be more than 0 and at most 100,000 USD.";
        public const string AmountDecimals = "Use at most two decimal places.";
        public const string MonthRequired = "Choose the first billing month (yyyy-MM).";
        public const string MonthNotFuture = "A new fee can start only in a future month. Existing fee records keep their amount.";
        public const string MonthTooFar = "Choose a month within the next 24 months.";
        public const string MonthAlreadyBilled = "Fees already exist for that month. Choose a later month.";
        public const string ReasonRequired = "Enter the reason for the waiver (3 to 500 characters).";
        public const string ControlCharacters = "Remove line breaks and special control characters.";
        public const string NotDue = "Only a fee that is still due can be waived.";
        public const string AlreadyPaid = "This fee is already paid.";
        public const string AlreadyWaived = "This fee was already waived.";
        public const string PendingPayment = "A payment for this fee is in progress. It can be waived only after that payment ends.";
        public const string PeriodInvalid = "Choose the period as yyyy-MM.";
        public const string StatusInvalid = "Choose Due, Overdue, Paid or Waived.";
        public const string BillingStartsLater = "Platform fees for this clinic start in {0}.";
        public const string NoPrice = "No monthly platform fee applies yet.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;
    private readonly Func<TimeZoneInfo?> _zone;

    public PlatformFeeService(ITrustedDatabase trusted, TimeProvider clock)
        : this(trusted, clock, () => PlatformFeeCalendar.Zone)
    {
    }

    /// <summary>Tests only: supplies the Asia/Beirut lookup (null stands for a server without that zone).</summary>
    internal PlatformFeeService(ITrustedDatabase trusted, TimeProvider clock, Func<TimeZoneInfo?> zone)
    {
        _trusted = trusted;
        _clock = clock;
        _zone = zone;
    }

    // ------------------------------------------------------------------ clinic administrator

    /// <summary>The fees of one clinic the caller manages; creates any missing monthly fee first.</summary>
    public async Task<ClinicManagementResult<ClinicPlatformFeesResponse>> GetClinicFeesAsync(
        Guid viewerId,
        Guid clinicId,
        CancellationToken cancellationToken)
    {
        if (!TryCalendar(out var nowUtc, out var today, out var currentMonth))
        {
            return Fail<ClinicPlatformFeesResponse>(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var access = await db.Users.AsNoTracking()
            .Where(user => user.UserID == viewerId)
            .Select(user => new
            {
                user.Role,
                ClinicName = db.Clinics
                    .Where(clinic => clinic.ClinicID == clinicId && clinic.ManagerUserID == viewerId)
                    .Select(clinic => clinic.ClinicName)
                    .FirstOrDefault(),
                BillingStart = db.Clinics
                    .Where(clinic => clinic.ClinicID == clinicId && clinic.ManagerUserID == viewerId)
                    .Select(clinic => (DateOnly?)clinic.BillingStartMonth)
                    .FirstOrDefault(),
                FirstPrice = db.PlatformFeeSchedules.Min(schedule => (DateOnly?)schedule.EffectiveMonth),
                FeeCount = db.ClinicPlatformFees.Count(fee => fee.ClinicID == clinicId && fee.PeriodStart <= currentMonth),
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (access is null || access.Role != DomainRules.Roles.ClinicAdmin)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicPlatformFeesResponse>(ClinicManagementOutcome.Forbidden, Messages.ClinicForbidden);
        }

        if (access.BillingStart is not DateOnly billingStart || access.ClinicName is null)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<ClinicPlatformFeesResponse>(ClinicManagementOutcome.NotFound, Messages.ClinicNotFound);
        }

        if (ExpectedMonths(billingStart, access.FirstPrice, currentMonth) > access.FeeCount)
        {
            await EnsureFeesAsync(db, [clinicId], currentMonth, nowUtc, cancellationToken);
        }

        var rows = await FeeRows(db, db.ClinicPlatformFees.Where(fee => fee.ClinicID == clinicId))
            .ToListAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var items = rows.Select(row => Map(row, today, forAdmin: false)).ToList();
        var current = items.FirstOrDefault(item => item.PeriodStart == currentMonth);
        string? notice = null;
        if (current is null)
        {
            // The first billed month is the later of the clinic's billing start and the first price's month
            // (BR-081): a clinic whose start month has passed still has no fee before a future first price.
            var firstBilled = access.FirstPrice is DateOnly firstPrice ? Max(billingStart, firstPrice) : billingStart;
            notice = firstBilled > currentMonth
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, Messages.BillingStartsLater, PlatformFeeCalendar.MonthLabel(firstBilled))
                : Messages.NoPrice;
        }

        return ClinicManagementResult<ClinicPlatformFeesResponse>.Ok(new ClinicPlatformFeesResponse
        {
            ClinicId = clinicId,
            ClinicName = access.ClinicName,
            Today = today,
            CurrentMonth = currentMonth,
            BillingStartMonth = billingStart,
            Current = current,
            Fees = items,
            Notice = notice,
        });
    }

    // ------------------------------------------------------------------ System Administrator

    /// <summary>The price history, the price in effect and the months a new price may start in.</summary>
    public async Task<ClinicManagementResult<PlatformFeeScheduleResponse>> GetScheduleAsync(
        Guid adminId,
        CancellationToken cancellationToken)
    {
        if (!TryCalendar(out _, out _, out var currentMonth))
        {
            return Fail<PlatformFeeScheduleResponse>(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        if (!await IsSystemAdminAsync(db, adminId, cancellationToken))
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<PlatformFeeScheduleResponse>(ClinicManagementOutcome.Forbidden, Messages.AdminForbidden);
        }

        var response = await BuildScheduleAsync(db, currentMonth, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return ClinicManagementResult<PlatformFeeScheduleResponse>.Ok(response);
    }

    /// <summary>
    /// Adds a price from a future month (the very first price may start in the current month). Existing fee
    /// records never change (BR-087). The database re-checks the System Administrator and the month.
    /// </summary>
    public async Task<ClinicManagementResult<PlatformFeeScheduleResponse>> ConfigureAsync(
        Guid adminId,
        ConfigurePlatformFeeRequest? request,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var amount = request?.Amount;
        if (amount is null)
        {
            errors["amount"] = [Messages.AmountRequired];
        }
        else if (amount <= 0 || amount > MaxAmount)
        {
            errors["amount"] = [Messages.AmountRange];
        }
        else if (decimal.Round(amount.Value, 2) != amount.Value)
        {
            errors["amount"] = [Messages.AmountDecimals];
        }

        if (!PlatformFeeCalendar.TryParseMonth(request?.EffectiveMonth, out var effectiveMonth))
        {
            errors["effectiveMonth"] = [Messages.MonthRequired];
        }

        if (!TryCalendar(out var nowUtc, out _, out var currentMonth))
        {
            return Fail<PlatformFeeScheduleResponse>(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            if (!await IsSystemAdminAsync(db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<PlatformFeeScheduleResponse>(ClinicManagementOutcome.Forbidden, Messages.AdminForbidden);
            }

            if (errors.Count > 0)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<PlatformFeeScheduleResponse>(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            await LockPricingAsync(db, cancellationToken);
            var anyPrice = await db.PlatformFeeSchedules.AnyAsync(cancellationToken);
            var earliest = anyPrice ? currentMonth.AddMonths(1) : currentMonth;
            string? refusal = effectiveMonth < earliest
                ? Messages.MonthNotFuture
                : effectiveMonth > currentMonth.AddMonths(MaxMonthsAhead) ? Messages.MonthTooFar
                : null;
            if (refusal is null
                && await db.ClinicPlatformFees.AnyAsync(fee => fee.PeriodStart >= effectiveMonth, cancellationToken))
            {
                refusal = Messages.MonthAlreadyBilled;
            }

            if (refusal is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<PlatformFeeScheduleResponse>(
                    ClinicManagementOutcome.Conflict, refusal, new Dictionary<string, string[]> { ["effectiveMonth"] = [refusal] });
            }

            await PlatformFeeActorSession.DeclareSystemAdminAsync(db, adminId, cancellationToken);
            db.PlatformFeeSchedules.Add(new PlatformFeeSchedule
            {
                ScheduleID = Guid.NewGuid(),
                Amount = amount!.Value,
                Currency = Currency,
                EffectiveMonth = effectiveMonth,
                CreatedByUserID = adminId,
                CreatedAt = nowUtc,
            });
            await db.SaveChangesAsync(cancellationToken);
            var response = await BuildScheduleAsync(db, currentMonth, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<PlatformFeeScheduleResponse>.Ok(response);
        }
        catch (Exception exception) when (DatabaseRefusal(exception) is { } code)
        {
            var message = code switch
            {
                "platform_fee_effective_month_not_future" => Messages.MonthNotFuture,
                "platform_fee_effective_month_too_far" => Messages.MonthTooFar,
                "platform_fee_period_already_billed" => Messages.MonthAlreadyBilled,
                "platform_fee_schedule_requires_system_administrator" => Messages.AdminForbidden,
                _ => Messages.Invalid,
            };
            return Fail<PlatformFeeScheduleResponse>(
                code == "platform_fee_schedule_requires_system_administrator"
                    ? ClinicManagementOutcome.Forbidden
                    : ClinicManagementOutcome.Conflict,
                message);
        }
    }

    /// <summary>Fees across all clinics, with optional clinic, period (yyyy-MM) and status filters.</summary>
    public async Task<ClinicManagementResult<AdminPlatformFeesResponse>> ListAllAsync(
        Guid adminId,
        Guid? clinicId,
        string? period,
        string? status,
        CancellationToken cancellationToken)
    {
        if (!TryCalendar(out var nowUtc, out var today, out var currentMonth))
        {
            return Fail<AdminPlatformFeesResponse>(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        var errors = new Dictionary<string, string[]>();
        DateOnly? periodStart = null;
        if (!string.IsNullOrWhiteSpace(period))
        {
            if (PlatformFeeCalendar.TryParseMonth(period, out var parsed))
            {
                periodStart = parsed;
            }
            else
            {
                errors["period"] = [Messages.PeriodInvalid];
            }
        }

        var wantedStatus = string.IsNullOrWhiteSpace(status)
            ? null
            : new[] { PlatformFeeCalendar.Due, PlatformFeeCalendar.Overdue, PlatformFeeCalendar.Paid, PlatformFeeCalendar.Waived }
                .FirstOrDefault(item => string.Equals(item, status.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(status) && wantedStatus is null)
        {
            errors["status"] = [Messages.StatusInvalid];
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var access = await db.Users.AsNoTracking()
            .Where(user => user.UserID == adminId)
            .Select(user => new
            {
                user.Role,
                FirstPrice = db.PlatformFeeSchedules.Min(schedule => (DateOnly?)schedule.EffectiveMonth),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (access?.Role != DomainRules.Roles.Admin)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<AdminPlatformFeesResponse>(ClinicManagementOutcome.Forbidden, Messages.AdminForbidden);
        }

        if (errors.Count > 0)
        {
            await scope.CommitAsync(cancellationToken);
            return Fail<AdminPlatformFeesResponse>(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
        }

        var clinics = await db.Clinics.AsNoTracking()
            .OrderBy(clinic => clinic.ClinicName)
            .Select(clinic => new
            {
                clinic.ClinicID,
                clinic.ClinicName,
                clinic.BillingStartMonth,
                FeeCount = db.ClinicPlatformFees.Count(fee => fee.ClinicID == clinic.ClinicID && fee.PeriodStart <= currentMonth),
            })
            .ToListAsync(cancellationToken);
        if (clinics.Any(clinic => ExpectedMonths(clinic.BillingStartMonth, access.FirstPrice, currentMonth) > clinic.FeeCount))
        {
            await EnsureFeesAsync(db, clinicIds: null, currentMonth, nowUtc, cancellationToken);
        }

        var query = db.ClinicPlatformFees.AsQueryable();
        if (clinicId is Guid clinicFilter)
        {
            query = query.Where(fee => fee.ClinicID == clinicFilter);
        }

        if (periodStart is DateOnly periodFilter)
        {
            query = query.Where(fee => fee.PeriodStart == periodFilter);
        }

        var rows = await FeeRows(db, query).Take(MaxListedFees).ToListAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var items = rows.Select(row => Map(row, today, forAdmin: true)).ToList();
        var response = new AdminPlatformFeesResponse
        {
            Today = today,
            CurrentMonth = currentMonth,
            Clinics = clinics.Select(clinic => new PlatformFeeClinicOption
            {
                ClinicId = clinic.ClinicID,
                ClinicName = clinic.ClinicName,
                BillingStartMonth = clinic.BillingStartMonth,
            }).ToList(),
            DueCount = items.Count(item => item.DisplayStatus == PlatformFeeCalendar.Due),
            OverdueCount = items.Count(item => item.DisplayStatus == PlatformFeeCalendar.Overdue),
            PaidCount = items.Count(item => item.DisplayStatus == PlatformFeeCalendar.Paid),
            WaivedCount = items.Count(item => item.DisplayStatus == PlatformFeeCalendar.Waived),
            Fees = wantedStatus is null ? items : items.Where(item => item.DisplayStatus == wantedStatus).ToList(),
        };
        return ClinicManagementResult<AdminPlatformFeesResponse>.Ok(response);
    }

    /// <summary>Waives a Due fee with a reason (BR-089). Refused for Paid or Waived fees and while a payment is Pending.</summary>
    public async Task<ClinicManagementResult<PlatformFeeItemResponse>> WaiveAsync(
        Guid adminId,
        Guid feeId,
        WaivePlatformFeeRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryCalendar(out var nowUtc, out var today, out _))
        {
            return Fail<PlatformFeeItemResponse>(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        var reason = request?.Reason?.Trim();
        string? reasonError = string.IsNullOrEmpty(reason)
            || reason.Length < WaiverReasonMinLength || reason.Length > WaiverReasonMaxLength
                ? Messages.ReasonRequired
                : reason.Any(char.IsControl) ? Messages.ControlCharacters
                : null;

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            if (!await IsSystemAdminAsync(db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<PlatformFeeItemResponse>(ClinicManagementOutcome.Forbidden, Messages.AdminForbidden);
            }

            if (reasonError is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<PlatformFeeItemResponse>(
                    ClinicManagementOutcome.Invalid, Messages.Invalid, new Dictionary<string, string[]> { ["reason"] = [reasonError] });
            }

            await LockFeeAsync(db, feeId, cancellationToken);
            var fee = await db.ClinicPlatformFees.FirstOrDefaultAsync(item => item.FeeID == feeId, cancellationToken);
            if (fee is null)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<PlatformFeeItemResponse>(ClinicManagementOutcome.NotFound, Messages.FeeNotFound);
            }

            var refusal = fee.Status switch
            {
                PlatformFeeCalendar.Paid => Messages.AlreadyPaid,
                PlatformFeeCalendar.Waived => Messages.AlreadyWaived,
                PlatformFeeCalendar.Due => null,
                _ => Messages.NotDue,
            };
            if (refusal is null && await db.Payments.AnyAsync(
                    payment => payment.ClinicPlatformFeeID == feeId && payment.Status == DomainRules.PaymentStatuses.Pending,
                    cancellationToken))
            {
                refusal = Messages.PendingPayment;
            }

            if (refusal is not null)
            {
                await scope.CommitAsync(cancellationToken);
                return Fail<PlatformFeeItemResponse>(ClinicManagementOutcome.Conflict, refusal);
            }

            await PlatformFeeActorSession.DeclareSystemAdminAsync(db, adminId, cancellationToken);
            fee.Status = PlatformFeeCalendar.Waived;
            fee.WaivedAt = nowUtc;
            fee.WaivedByUserID = adminId;
            fee.WaiverReason = reason;
            fee.UpdatedAt = nowUtc;
            await db.SaveChangesAsync(cancellationToken);
            var row = await FeeRows(db, db.ClinicPlatformFees.Where(item => item.FeeID == feeId)).FirstAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<PlatformFeeItemResponse>.Ok(Map(row, today, forAdmin: true));
        }
        catch (Exception exception) when (DatabaseRefusal(exception) is { } code)
        {
            var message = code switch
            {
                "clinic_fee_waiver_blocked_by_pending_payment" => Messages.PendingPayment,
                "clinic_fee_already_settled" => Messages.NotDue,
                "clinic_fee_waiver_requires_system_administrator" => Messages.AdminForbidden,
                _ => Messages.NotDue,
            };
            return Fail<PlatformFeeItemResponse>(
                code == "clinic_fee_waiver_requires_system_administrator"
                    ? ClinicManagementOutcome.Forbidden
                    : ClinicManagementOutcome.Conflict,
                message);
        }
    }

    // ------------------------------------------------------------------ generation

    /// <summary>
    /// FR-068 sweep step: creates every missing monthly fee for every clinic. Returns how many were created,
    /// or null when the trusted login or the Asia/Beirut zone is unavailable.
    /// </summary>
    public async Task<int?> GenerateDueFeesAsync(CancellationToken cancellationToken)
    {
        if (!TryCalendar(out var nowUtc, out _, out var currentMonth))
        {
            return null;
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var created = await EnsureFeesAsync(scope.Db, clinicIds: null, currentMonth, nowUtc, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return created;
    }

    /// <summary>
    /// Creates the missing fee records of the given clinics (all when null), inside the caller's trusted
    /// transaction: at most one per clinic and month, from the later of the billing start and the first price,
    /// never for a future month, never more than <see cref="MaxCatchUpMonths"/> back, each with the price in effect
    /// for its month. The pricing lock serialises this with other generators and with price changes.
    /// </summary>
    internal static async Task<int> EnsureFeesAsync(
        ApplicationDbContext db,
        IReadOnlyCollection<Guid>? clinicIds,
        DateOnly currentMonth,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        await LockPricingAsync(db, cancellationToken);
        var schedules = await db.PlatformFeeSchedules.AsNoTracking()
            .Where(schedule => schedule.EffectiveMonth <= currentMonth)
            .Select(schedule => new PriceRow(schedule.ScheduleID, schedule.Amount, schedule.Currency, schedule.EffectiveMonth, schedule.CreatedAt))
            .ToListAsync(cancellationToken);
        if (schedules.Count == 0)
        {
            return 0;
        }

        var clinicQuery = db.Clinics.AsNoTracking();
        if (clinicIds is not null)
        {
            clinicQuery = clinicQuery.Where(clinic => clinicIds.Contains(clinic.ClinicID));
        }

        var clinics = await clinicQuery
            .Select(clinic => new { clinic.ClinicID, clinic.BillingStartMonth })
            .ToListAsync(cancellationToken);
        if (clinics.Count == 0)
        {
            return 0;
        }

        var ids = clinics.Select(clinic => clinic.ClinicID).ToList();
        var oldest = currentMonth.AddMonths(-(MaxCatchUpMonths - 1));
        var existing = (await db.ClinicPlatformFees.AsNoTracking()
                .Where(fee => ids.Contains(fee.ClinicID) && fee.PeriodStart >= oldest)
                .Select(fee => new { fee.ClinicID, fee.PeriodStart })
                .ToListAsync(cancellationToken))
            .Select(fee => (fee.ClinicID, fee.PeriodStart))
            .ToHashSet();

        var firstPrice = schedules.Min(schedule => schedule.EffectiveMonth);
        var created = 0;
        foreach (var clinic in clinics)
        {
            var start = Max(Max(clinic.BillingStartMonth, firstPrice), oldest);
            for (var month = start; month <= currentMonth; month = month.AddMonths(1))
            {
                if (existing.Contains((clinic.ClinicID, month)) || PriceFor(schedules, month) is not { } price)
                {
                    continue;
                }

                db.ClinicPlatformFees.Add(new ClinicPlatformFee
                {
                    FeeID = Guid.NewGuid(),
                    ClinicID = clinic.ClinicID,
                    PeriodStart = month,
                    PeriodEnd = PlatformFeeCalendar.PeriodEndOf(month),
                    DueDate = PlatformFeeCalendar.DueDateOf(month),
                    Amount = price.Amount,
                    Currency = price.Currency.Trim(),
                    ScheduleID = price.ScheduleId,
                    Status = PlatformFeeCalendar.Due,
                    CreatedAt = nowUtc,
                    UpdatedAt = nowUtc,
                });
                created++;
            }
        }

        if (created > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return created;
    }

    internal sealed record PriceRow(Guid ScheduleId, decimal Amount, string Currency, DateOnly EffectiveMonth, DateTime CreatedAt);

    /// <summary>The newest price whose effective month is on or before <paramref name="month"/> (same order as the database).</summary>
    internal static PriceRow? PriceFor(IEnumerable<PriceRow> schedules, DateOnly month) =>
        schedules
            .Where(schedule => schedule.EffectiveMonth <= month)
            .OrderByDescending(schedule => schedule.EffectiveMonth)
            .ThenByDescending(schedule => schedule.CreatedAt)
            .ThenByDescending(schedule => schedule.ScheduleId)
            .FirstOrDefault();

    /// <summary>How many fee records the clinic should have up to the current month.</summary>
    internal static int ExpectedMonths(DateOnly billingStart, DateOnly? firstPrice, DateOnly currentMonth)
    {
        if (firstPrice is not DateOnly first)
        {
            return 0;
        }

        var start = Max(Max(billingStart, first), currentMonth.AddMonths(-(MaxCatchUpMonths - 1)));
        return start > currentMonth ? 0 : ((currentMonth.Year - start.Year) * 12) + currentMonth.Month - start.Month + 1;
    }

    // ------------------------------------------------------------------ shared reading

    internal sealed record FeeRow(
        ClinicPlatformFee Fee,
        string? ClinicName,
        string? PaidByName,
        string? WaivedByName,
        bool PaymentPending,
        int Attempts);

    internal static IQueryable<FeeRow> FeeRows(ApplicationDbContext db, IQueryable<ClinicPlatformFee> fees) =>
        fees.AsNoTracking()
            .OrderByDescending(fee => fee.PeriodStart)
            .ThenBy(fee => fee.ClinicID)
            .Select(fee => new FeeRow(
                fee,
                db.Clinics.Where(clinic => clinic.ClinicID == fee.ClinicID).Select(clinic => clinic.ClinicName).FirstOrDefault(),
                db.Users.Where(user => user.UserID == fee.PaidByUserID).Select(user => user.FullName).FirstOrDefault(),
                db.Users.Where(user => user.UserID == fee.WaivedByUserID).Select(user => user.FullName).FirstOrDefault(),
                db.Payments.Any(payment => payment.ClinicPlatformFeeID == fee.FeeID && payment.Status == DomainRules.PaymentStatuses.Pending),
                db.Payments.Count(payment => payment.ClinicPlatformFeeID == fee.FeeID)));

    internal static PlatformFeeItemResponse Map(FeeRow row, DateOnly today, bool forAdmin)
    {
        var fee = row.Fee;
        var due = fee.Status == PlatformFeeCalendar.Due;
        return new PlatformFeeItemResponse
        {
            FeeId = fee.FeeID,
            ClinicId = fee.ClinicID,
            ClinicName = row.ClinicName,
            PeriodStart = fee.PeriodStart,
            PeriodEnd = fee.PeriodEnd,
            PeriodLabel = PlatformFeeCalendar.MonthLabel(fee.PeriodStart),
            Amount = fee.Amount,
            Currency = fee.Currency.Trim(),
            DueDate = fee.DueDate,
            Status = fee.Status,
            DisplayStatus = PlatformFeeCalendar.DisplayStatusOf(fee.Status, fee.DueDate, today),
            IsOverdue = PlatformFeeCalendar.IsOverdue(fee.Status, fee.DueDate, today),
            PaidAt = fee.PaidAt,
            PaidByName = row.PaidByName,
            WaivedAt = fee.WaivedAt,
            WaivedByName = forAdmin ? row.WaivedByName : null,
            WaiverReason = fee.WaiverReason,
            PaymentId = fee.Status == PlatformFeeCalendar.Paid ? fee.PaymentID : null,
            ReceiptAvailable = fee.Status == PlatformFeeCalendar.Paid && fee.PaymentID is not null,
            PaymentInProgress = row.PaymentPending,
            CanPay = !forAdmin && due,
            CanWaive = forAdmin && due && !row.PaymentPending,
            PaymentAttempts = row.Attempts,
        };
    }

    private static async Task<PlatformFeeScheduleResponse> BuildScheduleAsync(
        ApplicationDbContext db,
        DateOnly currentMonth,
        CancellationToken cancellationToken)
    {
        var rows = await db.PlatformFeeSchedules.AsNoTracking()
            .OrderByDescending(schedule => schedule.EffectiveMonth)
            .ThenByDescending(schedule => schedule.CreatedAt)
            .ThenByDescending(schedule => schedule.ScheduleID)
            .Select(schedule => new
            {
                schedule,
                CreatedByName = db.Users.Where(user => user.UserID == schedule.CreatedByUserID).Select(user => user.FullName).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var prices = rows.Select(row => new PriceRow(
            row.schedule.ScheduleID, row.schedule.Amount, row.schedule.Currency, row.schedule.EffectiveMonth, row.schedule.CreatedAt)).ToList();
        var current = PriceFor(prices, currentMonth);
        var winners = prices.GroupBy(price => price.EffectiveMonth)
            .Select(group => PriceFor(group, group.Key)!.ScheduleId)
            .ToHashSet();

        var history = rows.Select(row =>
        {
            var schedule = row.schedule;
            var state = schedule.ScheduleID == current?.ScheduleId ? "Current"
                : !winners.Contains(schedule.ScheduleID) ? "Replaced"
                : schedule.EffectiveMonth > currentMonth ? "Upcoming"
                : "Past";
            return new PlatformFeeScheduleItemResponse
            {
                ScheduleId = schedule.ScheduleID,
                Amount = schedule.Amount,
                Currency = schedule.Currency.Trim(),
                EffectiveMonth = schedule.EffectiveMonth,
                EffectiveMonthLabel = PlatformFeeCalendar.MonthLabel(schedule.EffectiveMonth),
                CreatedByName = row.CreatedByName,
                CreatedAt = schedule.CreatedAt,
                State = state,
            };
        }).ToList();

        return new PlatformFeeScheduleResponse
        {
            CurrentMonth = currentMonth,
            Current = history.FirstOrDefault(item => item.State == "Current"),
            History = history,
            EarliestEffectiveMonth = rows.Count > 0 ? currentMonth.AddMonths(1) : currentMonth,
            LatestEffectiveMonth = currentMonth.AddMonths(MaxMonthsAhead),
            Currency = Currency,
            MaxAmount = MaxAmount,
        };
    }

    // ------------------------------------------------------------------ infrastructure

    internal static Task<bool> IsSystemAdminAsync(ApplicationDbContext db, Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().AnyAsync(user => user.UserID == userId && user.Role == DomainRules.Roles.Admin, cancellationToken);

    internal static async Task LockPricingAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            await db.Database.ExecuteSqlRawAsync(PricingLockSql, cancellationToken);
        }
    }

    internal static async Task LockFeeAsync(ApplicationDbContext db, Guid feeId, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM public.\"ClinicPlatformFees\" WHERE \"FeeID\" = {feeId} FOR UPDATE",
                cancellationToken);
        }
    }

    /// <summary>The FR-075 trigger refusal named in a database exception, or null if unrelated.</summary>
    internal static string? DatabaseRefusal(Exception exception)
    {
        string[] codes =
        [
            "platform_fee_effective_month_not_future", "platform_fee_effective_month_too_far",
            "platform_fee_period_already_billed", "platform_fee_schedule_requires_system_administrator",
            "clinic_fee_waiver_blocked_by_pending_payment", "clinic_fee_already_settled",
            "clinic_fee_waiver_requires_system_administrator", "clinic_fee_payment_amount_mismatch",
            "clinic_fee_not_due", "UX_Payments_OneSucceededFeePayment", "UX_Payments_OnePendingFeeAttempt",
            "clinic_fee_payment_requires_clinic_administrator",
        ];
        for (var current = exception; current is not null; current = current.InnerException)
        {
            foreach (var code in codes)
            {
                if (current.Message.Contains(code, StringComparison.Ordinal))
                {
                    return code;
                }
            }
        }

        return null;
    }

    private bool TryCalendar(out DateTime nowUtc, out DateOnly today, out DateOnly currentMonth)
    {
        nowUtc = _clock.GetUtcNow().UtcDateTime;
        var zone = _zone();
        if (!_trusted.IsConfigured || zone is null)
        {
            today = default;
            currentMonth = default;
            return false;
        }

        today = PlatformFeeCalendar.TodayOf(nowUtc, zone);
        currentMonth = PlatformFeeCalendar.MonthOf(today);
        return true;
    }

    private static DateOnly Max(DateOnly left, DateOnly right) => left > right ? left : right;

    private static ClinicManagementResult<T> Fail<T>(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null)
        where T : class => ClinicManagementResult<T>.Fail(outcome, message, errors);
}
