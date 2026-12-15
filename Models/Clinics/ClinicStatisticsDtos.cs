namespace SmartNutrition.Models.Clinics;

/// <summary>
/// FR-074 Clinic Statistics and Financial Information (read-only), for one clinic (BR-073). Counts and totals
/// come from appointments recorded for the clinic at booking (FR-073 stored ownership, attribution Booking) that
/// start in the selected period (BR-066). Unresolved and Independent appointments are never counted. No client
/// names, emails or health data; platform fees are excluded (BR-075).
/// </summary>
public sealed class ClinicStatisticsResponse
{
    public required Guid ClinicId { get; init; }
    public required string ClinicName { get; init; }
    public required ClinicStatisticsPeriod Period { get; init; }

    /// <summary>The server time the statistics were computed at (UTC). Upcoming and past are split at this time.</summary>
    public required DateTime AsOf { get; init; }

    /// <summary>The approved wording for the screen (BR-066, BR-067, BR-069, BR-070).</summary>
    public required ClinicStatisticsLabels Labels { get; init; }

    /// <summary>All counted appointments of the clinic in the period, by status (BR-064, BR-067).</summary>
    public required ClinicAppointmentStatusCounts Appointments { get; init; }

    /// <summary>
    /// Distinct clients with a counted appointment in the period, each counted once (BR-064, BR-076). Appointments
    /// whose client account was deleted (FR-004) have no client and are not part of this number.
    /// </summary>
    public required int DistinctClientCount { get; init; }

    /// <summary>One row per dietitian with a counted appointment, plus every current dietitian (BR-064, BR-072).</summary>
    public required IReadOnlyList<ClinicDietitianStatistics> Dietitians { get; init; }

    /// <summary>One row per stored currency code; amounts are never converted or combined (BR-071).</summary>
    public required IReadOnlyList<ClinicCurrencyTotals> Currencies { get; init; }

    /// <summary>Currency codes other than USD and LBP found in the period's records, reported as found (BR-071).</summary>
    public required IReadOnlyList<string> UnexpectedCurrencies { get; init; }

    /// <summary>True when any counted payment came from the simulator or the isolated test settlement (BR-070).</summary>
    public required bool IncludesTestPayments { get; init; }
}

public sealed class ClinicStatisticsPeriod
{
    /// <summary>"month", "range" or "all" (BR-065).</summary>
    public required string Kind { get; init; }

    /// <summary>The calendar month (yyyy-MM) for "month"; null otherwise.</summary>
    public string? Month { get; init; }

    /// <summary>First day of the period in Asia/Beirut; null for "all".</summary>
    public DateOnly? From { get; init; }

    /// <summary>Last day of the period (inclusive) in Asia/Beirut; null for "all".</summary>
    public DateOnly? To { get; init; }

    /// <summary>Appointments starting at or after this UTC time are counted; null for "all".</summary>
    public DateTime? StartsFromUtc { get; init; }

    /// <summary>Appointments starting before this UTC time are counted; null for "all".</summary>
    public DateTime? StartsBeforeUtc { get; init; }

    /// <summary>The calendar used for the boundaries: always Asia/Beirut (BR-065).</summary>
    public required string TimeZone { get; init; }
}

public sealed class ClinicStatisticsLabels
{
    public required string PastBooked { get; init; }
    public required string BookedConsultationValue { get; init; }
    public required string DateBasis { get; init; }

    /// <summary>Shown whenever <see cref="ClinicStatisticsResponse.IncludesTestPayments"/> is true.</summary>
    public required string TestPayments { get; init; }

    public required string FormerDietitian { get; init; }
}

/// <summary>
/// Appointment counts by stored status. Booked is split at <see cref="ClinicStatisticsResponse.AsOf"/>: a Booked
/// appointment that has started is <see cref="PastBooked"/> ("Past Booked — completion not confirmed", BR-067),
/// never Completed. <see cref="Completed"/> counts only appointments stored as Completed.
/// </summary>
public sealed class ClinicAppointmentStatusCounts
{
    public required int Total { get; init; }
    public required int PendingDeposit { get; init; }
    public required int UpcomingBooked { get; init; }
    public required int PastBooked { get; init; }
    public required int Completed { get; init; }
    public required int Cancelled { get; init; }

    /// <summary>Originals replaced by a reschedule (BR-076); the replacement is counted under its own status.</summary>
    public required int Rescheduled { get; init; }

    /// <summary>Any stored status outside the known set (none is expected).</summary>
    public required int Other { get; init; }
}

public sealed class ClinicDietitianStatistics
{
    public required Guid DietitianId { get; init; }
    public required string Name { get; init; }

    /// <summary>True when the dietitian is no longer in this clinic (BR-072).</summary>
    public required bool IsFormer { get; init; }

    public required ClinicAppointmentStatusCounts Appointments { get; init; }

    /// <summary>Distinct client accounts among this dietitian's counted appointments (deleted accounts excluded).</summary>
    public required int DistinctClientCount { get; init; }
}

/// <summary>An amount in one currency and the number of records behind it.</summary>
public sealed class ClinicMoneyTotal
{
    public required decimal Amount { get; init; }
    public required int Count { get; init; }
}

/// <summary>
/// Totals in one stored currency (BR-068, BR-069, BR-071). Deposits are the appointment deposits attached to the
/// counted appointments; a reschedule moves the deposit to the replacement, so it is counted once (BR-076).
/// </summary>
public sealed class ClinicCurrencyTotals
{
    public required string Currency { get; init; }

    /// <summary>False for a currency other than USD and LBP (BR-071).</summary>
    public required bool IsExpectedCurrency { get; init; }

    /// <summary>
    /// "Booked Consultation Value — Not Amount Collected" (BR-069): the consultation price snapshot of Booked
    /// appointments only. It is not money received.
    /// </summary>
    public required ClinicMoneyTotal BookedConsultationValue { get; init; }

    /// <summary>Succeeded deposits, including deposits kept after a user cancellation (BR-068).</summary>
    public required ClinicMoneyTotal ReceivedDeposits { get; init; }

    /// <summary>Refunded deposits (dietitian cancellation), shown separately and not netted (BR-068).</summary>
    public required ClinicMoneyTotal RefundedDeposits { get; init; }

    /// <summary>RefundPending payments, shown as being returned (BR-068).</summary>
    public required ClinicMoneyTotal BeingReturned { get; init; }

    /// <summary>Payments excluded from received totals (BR-068): counts only.</summary>
    public required ClinicExcludedPaymentCounts NotReceived { get; init; }

    /// <summary>How many of this currency's counted payments are test payments (BR-070).</summary>
    public required int TestPaymentCount { get; init; }
}

public sealed class ClinicExcludedPaymentCounts
{
    public required int Reversed { get; init; }
    public required int Failed { get; init; }
    public required int Pending { get; init; }

    /// <summary>Any stored payment status outside the known set (none is expected).</summary>
    public required int Other { get; init; }
}
