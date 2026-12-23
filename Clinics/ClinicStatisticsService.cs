using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;

namespace SmartNutrition.Clinics;

/// <summary>
/// FR-074 Clinic Statistics and Financial Information (read-only), following the approved rules BR-064 to BR-076
/// (<c>Docs/implementation/clinic-statistics-financial-fr074.md</c>).
/// <list type="bullet">
/// <item>Only appointments recorded for the clinic at booking count: stored <c>Appointments.ClinicID</c> with
/// attribution Booking (FR-073). Unresolved and Independent appointments are never counted or mentioned.</item>
/// <item>The period is chosen by appointment start time, with calendar boundaries in Asia/Beirut (BR-065, BR-066).</item>
/// <item>Amounts are the stored snapshots (consultation price on the appointment, amount on the payment), grouped
/// by their stored currency and never converted or combined (BR-069, BR-071).</item>
/// <item>One clinic per request (BR-073); platform fees are never read (BR-075).</item>
/// </list>
/// Every figure is aggregated in the database with a fixed number of queries, whatever the clinic's size.
/// Nothing is written.
/// </summary>
public sealed class ClinicStatisticsService
{
    public const string MonthPeriod = "month";
    public const string RangePeriod = "range";
    public const string AllPeriod = "all";
    public const string TimeZoneId = "Asia/Beirut";

    /// <summary>Earliest and latest calendar days accepted for a period.</summary>
    public static readonly DateOnly EarliestDay = new(2000, 1, 1);
    public static readonly DateOnly LatestDay = new(2100, 12, 31);

    /// <summary>Currencies expected in the clinic's records (BR-071). Others are still totalled, separately, and reported.</summary>
    public static readonly IReadOnlyList<string> ExpectedCurrencies = ["USD", "LBP"];

    /// <summary>Providers whose payments moved no money: the same set as FR-070 (<see cref="SmartNutrition.Payments.PaymentHistoryService"/>).</summary>
    public static readonly IReadOnlyList<string> TestProviders = ["Simulated", "IsolatedTest"];

    public static class Labels
    {
        public const string PastBooked = "Past Booked — completion not confirmed";
        public const string BookedConsultationValue = "Booked Consultation Value — Not Amount Collected";
        public const string DateBasis =
            "Financial totals relate to appointments scheduled in the selected period, not necessarily payments received during that period.";
        public const string TestPayments = "TEST PAYMENTS — NO MONEY MOVED";
        public const string FormerDietitian = "Former";
    }

    public static class Messages
    {
        public const string InvalidPeriod = "Choose this month, an earlier month, a date range or all time.";
        public const string InvalidMonth = "Choose a month as YYYY-MM, no later than the current month.";
        public const string InvalidRange = "Choose a start and an end date as YYYY-MM-DD, with the end on or after the start.";
        public const string UnexpectedParameter = "This option does not apply to the chosen period.";
    }

    private const string Booked = "Booked";
    private const string PendingDeposit = "PendingDeposit";
    private const string Completed = "Completed";
    private const string Cancelled = "Cancelled";
    private const string Rescheduled = "Rescheduled";

    private static readonly Regex MonthPattern = new(@"^\d{4}-\d{2}$", RegexOptions.CultureInvariant);
    private static readonly Regex DayPattern = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant);
    private static readonly Lazy<TimeZoneInfo?> Beirut = new(ResolveBeirut);

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;
    private readonly Func<TimeZoneInfo?> _zone;

    public ClinicStatisticsService(ITrustedDatabase trusted, TimeProvider clock)
        : this(trusted, clock, () => Beirut.Value)
    {
    }

    /// <summary>Tests only: supplies the Asia/Beirut lookup (null stands for a server without that zone).</summary>
    internal ClinicStatisticsService(ITrustedDatabase trusted, TimeProvider clock, Func<TimeZoneInfo?> zone)
    {
        _trusted = trusted;
        _clock = clock;
        _zone = zone;
    }

    /// <summary>
    /// Statistics for one clinic the caller manages. <paramref name="period"/> is "month" (default; <paramref name="month"/>
    /// as yyyy-MM, default the current month), "range" (<paramref name="from"/> and <paramref name="to"/> as
    /// yyyy-MM-dd, both inclusive) or "all".
    /// </summary>
    public async Task<ClinicManagementResult<ClinicStatisticsResponse>> GetAsync(
        Guid viewerId,
        Guid clinicId,
        string? period,
        string? month,
        string? from,
        string? to,
        CancellationToken cancellationToken)
    {
        // BR-065: never fall back to another calendar; without Asia/Beirut the service is unavailable (503).
        var zone = _zone();
        if (!_trusted.IsConfigured || zone is null)
        {
            return ClinicManagementResult<ClinicStatisticsResponse>.Fail(
                ClinicManagementOutcome.Unavailable, ClinicManagementService.Messages.Unavailable);
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var resolved = ResolvePeriod(period, month, from, to, now, zone, out var field, out var error);
        if (resolved is null)
        {
            return ClinicManagementResult<ClinicStatisticsResponse>.Fail(
                ClinicManagementOutcome.Invalid,
                error!,
                new Dictionary<string, string[]> { [field!] = [error!] });
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;

        // NFR-002: the database answers in about a millisecond, but each round trip to the pooler costs hundreds of
        // milliseconds, so everything is read in one query. Its data rows are returned only when the caller is a
        // clinic administrator who manages this clinic; the access row below is then checked again here.
        var counted = CountedAppointments(db, clinicId, resolved.StartsFromUtc, resolved.StartsBeforeUtc);
        var rows = await StatisticsRows(db, viewerId, clinicId, counted, now).ToListAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var access = rows.SingleOrDefault(row => row.Kind == AccessRow);
        if (access is null || access.Status != DomainRules.Roles.ClinicAdmin)
        {
            return ClinicManagementResult<ClinicStatisticsResponse>.Fail(
                ClinicManagementOutcome.Forbidden, ClinicManagementService.Messages.Forbidden);
        }

        if (access.Name is null)
        {
            return ClinicManagementResult<ClinicStatisticsResponse>.Fail(
                ClinicManagementOutcome.NotFound, ClinicManagementService.Messages.NotFound);
        }

        return ClinicManagementResult<ClinicStatisticsResponse>.Ok(
            Build(
                clinicId,
                access.Name,
                resolved,
                now,
                rows.Where(row => row.Kind == AppointmentRow).ToList(),
                rows.Where(row => row.Kind == DepositRow).ToList(),
                rows.Where(row => row.Kind == DietitianRow).ToList()));
    }

    // ---- Queries (internal; the test project checks their PostgreSQL translation offline) ----

    internal const int AppointmentRow = 0;
    internal const int DepositRow = 1;
    internal const int DietitianRow = 2;
    internal const int AccessRow = 3;

    /// <summary>Appointments recorded for the clinic at booking (BR-064, FR-073) that start in the period (BR-066).</summary>
    internal static IQueryable<Appointment> CountedAppointments(
        ApplicationDbContext db,
        Guid clinicId,
        DateTime? startsFromUtc,
        DateTime? startsBeforeUtc)
    {
        var query = db.Appointments.AsNoTracking().Where(item =>
            item.ClinicID == clinicId
            && item.ClinicAttribution == DomainRules.ClinicAttributions.Booking);
        if (startsFromUtc is DateTime fromUtc)
        {
            query = query.Where(item => item.StartsAt >= fromUtc);
        }

        if (startsBeforeUtc is DateTime beforeUtc)
        {
            query = query.Where(item => item.StartsAt < beforeUtc);
        }

        return query;
    }

    /// <summary>
    /// The whole report in one query: four kinds of row joined with UNION ALL.
    /// <list type="bullet">
    /// <item>Access (always one row when the caller exists): the caller's stored role, and the clinic's name when the
    /// caller manages it (otherwise null).</item>
    /// <item>Appointment rows: counted appointments by dietitian, status, past/upcoming, consultation currency and
    /// client account, with the summed consultation price snapshot (used for Booked only, BR-069). The client key lets
    /// distinct clients be counted, overall and per dietitian (BR-064, BR-076); a deleted client's appointments have no
    /// client key and are counted, but not as a client.</item>
    /// <item>Deposit rows: appointment deposits attached to the counted appointments, by stored currency, status and
    /// test provider (BR-068, BR-070). Platform fees (purpose ClinicPlatformFee) are never included (BR-075). A
    /// reschedule moves the deposit to the replacement appointment, so each deposit is counted once (BR-076).</item>
    /// <item>Dietitian rows: names and current membership of the dietitians with a counted appointment or now in the
    /// clinic (BR-072).</item>
    /// </list>
    /// Appointment, deposit and dietitian rows are returned only when the caller is a clinic administrator who
    /// manages the clinic, so nothing about the clinic leaves the database for anyone else.
    /// </summary>
    internal static IQueryable<StatisticsRow> StatisticsRows(
        ApplicationDbContext db,
        Guid viewerId,
        Guid clinicId,
        IQueryable<Appointment> counted,
        DateTime nowUtc)
    {
        var testProviders = TestProviders.ToList();
        var clinicAdmin = DomainRules.Roles.ClinicAdmin;
        var authorized = db.Clinics.AsNoTracking().Where(clinic =>
            clinic.ClinicID == clinicId
            && clinic.ManagerUserID == viewerId
            && db.Users.Any(user => user.UserID == viewerId && user.Role == clinicAdmin));

        var access = db.Users.AsNoTracking()
            .Where(user => user.UserID == viewerId)
            .Select(user => new StatisticsRow
            {
                Kind = AccessRow,
                DietitianID = user.UserID,
                ClientID = null,
                Status = user.Role,
                Name = db.Clinics
                    .Where(clinic => clinic.ClinicID == clinicId && clinic.ManagerUserID == viewerId)
                    .Select(clinic => clinic.ClinicName)
                    .FirstOrDefault(),
                InClinic = false,
                Past = false,
                Currency = string.Empty,
                IsTest = false,
                Count = 0,
                Amount = 0m,
            });

        var appointments = counted
            .Where(_ => authorized.Any())
            .GroupBy(item => new
            {
                item.DietitianID,
                item.Status,
                Past = item.StartsAt < nowUtc,
                Currency = item.ConsultationCurrency,
                item.UserID,
            })
            .Select(group => new StatisticsRow
            {
                Kind = AppointmentRow,
                DietitianID = group.Key.DietitianID,
                ClientID = group.Key.UserID,
                Status = group.Key.Status,
                Name = null,
                InClinic = false,
                Past = group.Key.Past,
                Currency = group.Key.Currency,
                IsTest = false,
                Count = group.Count(),
                Amount = group.Sum(item => item.ConsultationPriceSnapshot),
            });

        var deposits = db.Payments.AsNoTracking()
            .Where(item =>
                item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit
                && item.AppointmentID != null
                && counted.Any(appointment => appointment.AppointmentID == item.AppointmentID)
                && authorized.Any())
            .GroupBy(item => new
            {
                item.Currency,
                item.Status,
                IsTest = item.Provider != null && testProviders.Contains(item.Provider),
            })
            .Select(group => new StatisticsRow
            {
                Kind = DepositRow,
                DietitianID = Guid.Empty,
                ClientID = null,
                Status = group.Key.Status,
                Name = null,
                InClinic = false,
                Past = false,
                Currency = group.Key.Currency,
                IsTest = group.Key.IsTest,
                Count = group.Count(),
                Amount = group.Sum(item => item.Amount),
            });

        var dietitians = db.Users.AsNoTracking()
            .Where(user =>
                (counted.Any(item => item.DietitianID == user.UserID)
                    || db.Dietitians.Any(member => member.DietitianID == user.UserID && member.ClinicID == clinicId))
                && authorized.Any())
            .Select(user => new StatisticsRow
            {
                Kind = DietitianRow,
                DietitianID = user.UserID,
                ClientID = null,
                Status = string.Empty,
                Name = user.FullName,
                InClinic = db.Dietitians.Any(member => member.DietitianID == user.UserID && member.ClinicID == clinicId),
                Past = false,
                Currency = string.Empty,
                IsTest = false,
                Count = 0,
                Amount = 0m,
            });

        return access.Concat(appointments).Concat(deposits).Concat(dietitians);
    }

    internal sealed class StatisticsRow
    {
        public int Kind { get; init; }
        public Guid DietitianID { get; init; }
        public Guid? ClientID { get; init; }
        public string Status { get; init; } = string.Empty;
        public string? Name { get; init; }
        public bool InClinic { get; init; }
        public bool Past { get; init; }
        public string Currency { get; init; } = string.Empty;
        public bool IsTest { get; init; }
        public int Count { get; init; }
        public decimal Amount { get; init; }
    }

    // ---- Period (BR-065) ----

    internal sealed record ResolvedPeriod(
        string Kind,
        string? Month,
        DateOnly? From,
        DateOnly? To,
        DateTime? StartsFromUtc,
        DateTime? StartsBeforeUtc);

    internal static ResolvedPeriod? ResolvePeriod(
        string? period,
        string? month,
        string? from,
        string? to,
        DateTime nowUtc,
        TimeZoneInfo zone,
        out string? field,
        out string? error)
    {
        field = null;
        error = null;
        var kind = string.IsNullOrWhiteSpace(period) ? MonthPeriod : period.Trim().ToLowerInvariant();
        var hasMonth = !string.IsNullOrWhiteSpace(month);
        var hasFrom = !string.IsNullOrWhiteSpace(from);
        var hasTo = !string.IsNullOrWhiteSpace(to);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone));
        var currentMonth = new DateOnly(today.Year, today.Month, 1);

        switch (kind)
        {
            case MonthPeriod:
                if (hasFrom || hasTo)
                {
                    (field, error) = (hasFrom ? "from" : "to", Messages.UnexpectedParameter);
                    return null;
                }

                var first = currentMonth;
                if (hasMonth && !TryParseMonth(month!, out first))
                {
                    (field, error) = ("month", Messages.InvalidMonth);
                    return null;
                }

                if (first > currentMonth || first < EarliestDay)
                {
                    (field, error) = ("month", Messages.InvalidMonth);
                    return null;
                }

                var last = first.AddMonths(1).AddDays(-1);
                return new ResolvedPeriod(
                    MonthPeriod,
                    first.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    first,
                    last,
                    LocalDayStartUtc(first, zone),
                    LocalDayStartUtc(last.AddDays(1), zone));

            case RangePeriod:
                if (hasMonth)
                {
                    (field, error) = ("month", Messages.UnexpectedParameter);
                    return null;
                }

                if (!hasFrom || !TryParseDay(from!, out var start))
                {
                    (field, error) = ("from", Messages.InvalidRange);
                    return null;
                }

                if (!hasTo || !TryParseDay(to!, out var end) || end < start)
                {
                    (field, error) = ("to", Messages.InvalidRange);
                    return null;
                }

                return new ResolvedPeriod(
                    RangePeriod,
                    null,
                    start,
                    end,
                    LocalDayStartUtc(start, zone),
                    LocalDayStartUtc(end.AddDays(1), zone));

            case AllPeriod:
                if (hasMonth || hasFrom || hasTo)
                {
                    (field, error) = (hasMonth ? "month" : hasFrom ? "from" : "to", Messages.UnexpectedParameter);
                    return null;
                }

                return new ResolvedPeriod(AllPeriod, null, null, null, null, null);

            default:
                (field, error) = ("period", Messages.InvalidPeriod);
                return null;
        }
    }

    /// <summary>
    /// The UTC instant a calendar day starts in <paramref name="zone"/>. When midnight does not exist that day
    /// (a daylight-saving change at midnight), the day starts at its first existing local time.
    /// </summary>
    internal static DateTime LocalDayStartUtc(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var guard = 0;
        while (zone.IsInvalidTime(local) && guard++ < 24 * 4)
        {
            local = local.AddMinutes(15);
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    internal static TimeZoneInfo? ResolveBeirut()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // Never fall back to another calendar: the approved boundaries are Asia/Beirut (BR-065).
            return null;
        }
    }

    private static bool TryParseMonth(string value, out DateOnly first)
    {
        first = default;
        var text = value.Trim();
        return MonthPattern.IsMatch(text)
            && DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out first);
    }

    private static bool TryParseDay(string value, out DateOnly day)
    {
        day = default;
        var text = value.Trim();
        return DayPattern.IsMatch(text)
            && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)
            && day >= EarliestDay
            && day <= LatestDay;
    }

    // ---- Shaping ----

    private static ClinicStatisticsResponse Build(
        Guid clinicId,
        string clinicName,
        ResolvedPeriod period,
        DateTime now,
        IReadOnlyList<StatisticsRow> groups,
        IReadOnlyList<StatisticsRow> deposits,
        IReadOnlyList<StatisticsRow> dietitianRows)
    {
        var rows = dietitianRows.ToDictionary(item => item.DietitianID);
        var appointmentDietitians = groups.Select(item => item.DietitianID).Distinct().ToList();
        // Each client account once (BR-064, BR-076); appointments whose client was deleted have no key.
        int ClientsOf(IEnumerable<StatisticsRow> source) =>
            source.Where(item => item.ClientID is not null).Select(item => item.ClientID).Distinct().Count();
        // A dietitian with a counted appointment but no account row (not expected) keeps a placeholder name and is
        // treated as no longer in the clinic.
        var ids = appointmentDietitians.Concat(dietitianRows.Where(item => item.InClinic).Select(item => item.DietitianID)).Distinct();
        var dietitians = ids
            .Select(id => new ClinicDietitianStatistics
            {
                DietitianId = id,
                Name = rows.TryGetValue(id, out var row) && !string.IsNullOrWhiteSpace(row.Name)
                    ? row.Name.Trim()
                    : ClinicAppointmentService.Messages.UnknownDietitian,
                IsFormer = !(rows.TryGetValue(id, out var member) && member.InClinic),
                Appointments = Counts(groups.Where(item => item.DietitianID == id)),
                DistinctClientCount = ClientsOf(groups.Where(item => item.DietitianID == id)),
            })
            .OrderBy(item => item.IsFormer)
            .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.DietitianId)
            .ToList();

        var currencies = groups.Select(item => item.Currency)
            .Concat(deposits.Select(item => item.Currency))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(CurrencyOrder)
            .ThenBy(code => code, StringComparer.Ordinal)
            .Select(code => Totals(code, groups, deposits))
            .ToList();

        return new ClinicStatisticsResponse
        {
            ClinicId = clinicId,
            ClinicName = clinicName,
            Period = new ClinicStatisticsPeriod
            {
                Kind = period.Kind,
                Month = period.Month,
                From = period.From,
                To = period.To,
                StartsFromUtc = period.StartsFromUtc is DateTime fromUtc ? DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc) : null,
                StartsBeforeUtc = period.StartsBeforeUtc is DateTime beforeUtc ? DateTime.SpecifyKind(beforeUtc, DateTimeKind.Utc) : null,
                TimeZone = TimeZoneId,
            },
            AsOf = DateTime.SpecifyKind(now, DateTimeKind.Utc),
            Labels = new ClinicStatisticsLabels
            {
                PastBooked = Labels.PastBooked,
                BookedConsultationValue = Labels.BookedConsultationValue,
                DateBasis = Labels.DateBasis,
                TestPayments = Labels.TestPayments,
                FormerDietitian = Labels.FormerDietitian,
            },
            Appointments = Counts(groups),
            DistinctClientCount = ClientsOf(groups),
            Dietitians = dietitians,
            Currencies = currencies,
            UnexpectedCurrencies = currencies.Where(item => !item.IsExpectedCurrency).Select(item => item.Currency).ToList(),
            IncludesTestPayments = deposits.Any(item => item.IsTest && item.Count > 0),
        };
    }

    private static int CurrencyOrder(string code)
    {
        for (var index = 0; index < ExpectedCurrencies.Count; index++)
        {
            if (string.Equals(ExpectedCurrencies[index], code, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return ExpectedCurrencies.Count;
    }

    private static ClinicAppointmentStatusCounts Counts(IEnumerable<StatisticsRow> groups)
    {
        var list = groups.ToList();
        int Sum(Func<StatisticsRow, bool> match) => list.Where(match).Sum(item => item.Count);
        var known = new[] { PendingDeposit, Booked, Completed, Cancelled, Rescheduled };
        return new ClinicAppointmentStatusCounts
        {
            Total = Sum(_ => true),
            PendingDeposit = Sum(item => item.Status == PendingDeposit),
            UpcomingBooked = Sum(item => item.Status == Booked && !item.Past),
            // BR-067: a Booked appointment that has started is not assumed to have taken place.
            PastBooked = Sum(item => item.Status == Booked && item.Past),
            Completed = Sum(item => item.Status == Completed),
            Cancelled = Sum(item => item.Status == Cancelled),
            Rescheduled = Sum(item => item.Status == Rescheduled),
            Other = Sum(item => !known.Contains(item.Status, StringComparer.Ordinal)),
        };
    }

    private static ClinicCurrencyTotals Totals(
        string currency,
        IReadOnlyList<StatisticsRow> groups,
        IReadOnlyList<StatisticsRow> deposits)
    {
        // BR-069: Booked appointments only; a Rescheduled original has its own status and is never part of it.
        var booked = groups.Where(item => item.Currency == currency && item.Status == Booked).ToList();
        var payments = deposits.Where(item => item.Currency == currency).ToList();

        ClinicMoneyTotal Money(string status)
        {
            var matching = payments.Where(item => item.Status == status).ToList();
            return new ClinicMoneyTotal { Amount = matching.Sum(item => item.Amount), Count = matching.Sum(item => item.Count) };
        }

        int CountOf(string status) => payments.Where(item => item.Status == status).Sum(item => item.Count);
        var known = DomainRules.PaymentStatuses.All;

        return new ClinicCurrencyTotals
        {
            Currency = currency,
            IsExpectedCurrency = ExpectedCurrencies.Contains(currency, StringComparer.Ordinal),
            BookedConsultationValue = new ClinicMoneyTotal
            {
                Amount = booked.Sum(item => item.Amount),
                Count = booked.Sum(item => item.Count),
            },
            ReceivedDeposits = Money(DomainRules.PaymentStatuses.Succeeded),
            RefundedDeposits = Money(DomainRules.PaymentStatuses.Refunded),
            BeingReturned = Money(DomainRules.PaymentStatuses.RefundPending),
            NotReceived = new ClinicExcludedPaymentCounts
            {
                Reversed = CountOf(DomainRules.PaymentStatuses.Reversed),
                Failed = CountOf(DomainRules.PaymentStatuses.Failed),
                Pending = CountOf(DomainRules.PaymentStatuses.Pending),
                Other = payments.Where(item => !known.Contains(item.Status, StringComparer.Ordinal)).Sum(item => item.Count),
            },
            TestPaymentCount = payments.Where(item => item.IsTest).Sum(item => item.Count),
        };
    }
}
