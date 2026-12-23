using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-074 Clinic Statistics and Financial Information (BR-064 to BR-076). In-memory; no database is contacted.
/// Expected figures are worked out by hand from the rows listed in <see cref="ClinicStatisticsWorld"/>.
/// </summary>
public sealed class ClinicStatisticsTests
{
    private static async Task<ClinicStatisticsResponse> Get(
        ClinicStatisticsWorld world,
        string? period = null,
        string? month = null,
        string? from = null,
        string? to = null,
        Guid? clinicId = null,
        Guid? viewer = null)
    {
        var result = await world.Service().GetAsync(viewer ?? world.AdminId, clinicId ?? world.ClinicId, period, month, from, to, default);
        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        return result.Value!;
    }

    private static ClinicCurrencyTotals Currency(ClinicStatisticsResponse response, string code) =>
        Assert.Single(response.Currencies, item => item.Currency == code);

    private static string Figures(ClinicStatisticsResponse response) =>
        JsonSerializer.Serialize(new { response.Appointments, response.DistinctClientCount, response.Dietitians, response.Currencies });

    // ---- BR-064, BR-065, BR-067: appointment counts and periods ----

    [Fact]
    public async Task The_current_month_in_Beirut_is_the_default_and_counts_every_status()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var stats = await Get(world);

        Assert.Equal(("month", "2026-12", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), "Asia/Beirut"),
            (stats.Period.Kind, stats.Period.Month, stats.Period.From, stats.Period.To, stats.Period.TimeZone));
        // December starts at 00:00 in Beirut (UTC+2), which is 22:00 UTC the day before.
        Assert.Equal(new DateTime(2026, 11, 30, 22, 0, 0, DateTimeKind.Utc), stats.Period.StartsFromUtc);
        Assert.Equal(new DateTime(2026, 12, 31, 22, 0, 0, DateTimeKind.Utc), stats.Period.StartsBeforeUtc);
        Assert.Equal(ClinicStatisticsWorld.Start.UtcDateTime, stats.AsOf);
        Assert.Equal("Clinic A", stats.ClinicName);
        var counts = stats.Appointments;
        Assert.Equal(
            (13, 1, 5, 2, 1, 3, 1, 0),
            (counts.Total, counts.PendingDeposit, counts.UpcomingBooked, counts.PastBooked, counts.Completed,
             counts.Cancelled, counts.Rescheduled, counts.Other));
        Assert.Equal(3, stats.DistinctClientCount);
    }

    [Fact]
    public async Task Month_boundaries_follow_Beirut_local_midnight()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var november = await Get(world, "month", "2026-11");
        var december = await Get(world, "month", "2026-12");

        // N1 at 21:30 UTC on 30 Nov is 23:30 in Beirut: November. D0 at 22:30 UTC is 00:30 on 1 Dec: December.
        Assert.Equal((1, 1, 1), (november.Appointments.Total, november.Appointments.PastBooked, november.DistinctClientCount));
        Assert.Equal(new DateTime(2026, 10, 31, 22, 0, 0, DateTimeKind.Utc), november.Period.StartsFromUtc);
        Assert.Equal(new DateOnly(2026, 11, 30), november.Period.To);
        Assert.Equal((60m, 30m), (Currency(november, "USD").BookedConsultationValue.Amount, Currency(november, "USD").ReceivedDeposits.Amount));
        // E0 (23:30 on 31 Dec in Beirut) is December; E1 (00:30 on 1 Jan in Beirut) is not.
        Assert.Equal((13, 5), (december.Appointments.Total, december.Appointments.UpcomingBooked));
    }

    [Fact]
    public async Task A_custom_range_includes_both_days_and_a_whole_month_range_equals_the_month()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var early = await Get(world, "range", from: "2026-12-01", to: "2026-12-09");
        var whole = await Get(world, "range", from: "2026-12-01", to: "2026-12-31");
        var month = await Get(world);

        // D0, A9, A2, A3 and A4 (A4 is on 9 Dec, the last day included; A5 on 10 Dec is not).
        Assert.Equal((5, 2, 1, 2, 0), (early.Appointments.Total, early.Appointments.PastBooked, early.Appointments.Completed,
            early.Appointments.Cancelled, early.Appointments.UpcomingBooked));
        Assert.Equal(("range", (string?)null, (DateOnly?)new DateOnly(2026, 12, 1), (DateOnly?)new DateOnly(2026, 12, 9)),
            (early.Period.Kind, early.Period.Month, early.Period.From, early.Period.To));
        Assert.Equal(new DateTime(2026, 12, 9, 22, 0, 0, DateTimeKind.Utc), early.Period.StartsBeforeUtc);
        Assert.Equal(3, early.DistinctClientCount);
        var usd = Currency(early, "USD");
        Assert.Equal((120m, 60m, 2, 30m), (usd.BookedConsultationValue.Amount, usd.ReceivedDeposits.Amount, usd.ReceivedDeposits.Count, usd.RefundedDeposits.Amount));
        Assert.Equal(Figures(month), Figures(whole));
    }

    [Fact]
    public async Task All_time_counts_every_period_including_future_months()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var all = await Get(world, "all");

        Assert.Equal(("all", (string?)null, (DateOnly?)null, (DateTime?)null, (DateTime?)null),
            (all.Period.Kind, all.Period.Month, all.Period.From, all.Period.StartsFromUtc, all.Period.StartsBeforeUtc));
        // December (13) + N1 + E1 + J1. Booked: December's seven (A1, A2, A6, A10, A11, D0, E0) + N1, E1 and J1;
        // eight of them are in USD.
        Assert.Equal((16, 10), (all.Appointments.Total, all.Appointments.UpcomingBooked + all.Appointments.PastBooked));
        var usd = Currency(all, "USD");
        Assert.Equal((480m, 8, 150m, 5), (usd.BookedConsultationValue.Amount, usd.BookedConsultationValue.Count,
            usd.ReceivedDeposits.Amount, usd.ReceivedDeposits.Count));
        Assert.Equal(3, all.DistinctClientCount);
    }

    [Fact]
    public async Task A_past_booked_appointment_is_never_reported_as_completed()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var before = await Get(world);
        world.Clock.Set(new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));
        var after = await Get(world);

        // BR-067: only the stored Completed status (A9) counts as completed. Booked appointments whose time has
        // passed move to Past Booked (A1, A10 and A11 join A2 and D0) and are not assumed to have taken place.
        Assert.Equal((2, 5, 1), (before.Appointments.PastBooked, before.Appointments.UpcomingBooked, before.Appointments.Completed));
        Assert.Equal((5, 2, 1), (after.Appointments.PastBooked, after.Appointments.UpcomingBooked, after.Appointments.Completed));
        Assert.Equal("Past Booked — completion not confirmed", after.Labels.PastBooked);
    }

    [Theory]
    [InlineData("week", null, null, null, "period")]
    [InlineData(null, "2027-01", null, null, "month")] // later than the current month
    [InlineData("month", "2026-13", null, null, "month")]
    [InlineData("month", "26-12", null, null, "month")]
    [InlineData("month", "1999-12", null, null, "month")]
    [InlineData("month", null, "2026-12-01", null, "from")]
    [InlineData("range", null, null, "2026-12-31", "from")]
    [InlineData("range", null, "2026-12-01", null, "to")]
    [InlineData("range", null, "2026-12-10", "2026-12-09", "to")]
    [InlineData("range", null, "2026-12-1", "2026-12-09", "from")]
    [InlineData("range", null, "1999-12-31", "2026-12-09", "from")]
    [InlineData("range", "2026-12", "2026-12-01", "2026-12-09", "month")]
    [InlineData("all", "2026-12", null, null, "month")]
    [InlineData("all", null, null, "2026-12-01", "to")]
    public async Task An_invalid_or_mixed_period_is_rejected(string? period, string? month, string? from, string? to, string field)
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var result = await world.Service().GetAsync(world.AdminId, world.ClinicId, period, month, from, to, default);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Equal([field], result.Errors!.Keys);
    }

    [Fact]
    public async Task Beirut_day_starts_follow_winter_summer_and_the_spring_change_at_midnight()
    {
        var zone = ClinicStatisticsService.ResolveBeirut();
        Assert.NotNull(zone);

        Assert.Equal(new DateTime(2026, 11, 30, 22, 0, 0), ClinicStatisticsService.LocalDayStartUtc(new DateOnly(2026, 12, 1), zone!));
        Assert.Equal(new DateTime(2026, 6, 30, 21, 0, 0), ClinicStatisticsService.LocalDayStartUtc(new DateOnly(2026, 7, 1), zone!));
        // Summer time starts at midnight on the last Sunday of March (28 Mar 2027): 00:00 does not exist, so the
        // day starts at its first existing local time, the same instant as the end of 27 March.
        Assert.Equal(new DateTime(2027, 3, 27, 22, 0, 0), ClinicStatisticsService.LocalDayStartUtc(new DateOnly(2027, 3, 28), zone!));
        await Task.CompletedTask;
    }

    // ---- BR-072: former dietitians; per-dietitian counts ----

    [Fact]
    public async Task Each_dietitian_is_counted_and_a_former_dietitian_is_kept_and_marked()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var stats = await Get(world);

        // Alice's 11 appointments are with C1, C2 and C3; Dana's two with C1 and C3; Bea, a current dietitian with
        // no appointment, is listed with zeros.
        Assert.Equal(
            [("Alice Current", false, 11, 3), ("Bea Current", false, 0, 0), ("Dana Former", true, 2, 2)],
            stats.Dietitians.Select(item => (item.Name, item.IsFormer, item.Appointments.Total, item.DistinctClientCount)));
        var alice = stats.Dietitians[0].Appointments;
        Assert.Equal((1, 4, 2, 1, 2, 1), (alice.PendingDeposit, alice.UpcomingBooked, alice.PastBooked, alice.Completed, alice.Cancelled, alice.Rescheduled));
        var dana = stats.Dietitians[2].Appointments;
        Assert.Equal((1, 1), (dana.UpcomingBooked, dana.Cancelled));
        Assert.Equal("Former", stats.Labels.FormerDietitian);
        // Dana's Independent booking is not part of her clinic A figures, and other clinics' dietitians never appear.
        Assert.DoesNotContain(stats.Dietitians, item => item.DietitianId == world.OtherClinicDietitianId || item.DietitianId == world.SecondOwnClinicDietitianId);
    }

    // ---- BR-076: reschedules ----

    [Fact]
    public async Task A_rescheduled_original_is_counted_once_without_its_value_or_deposit()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var originalDay = await Get(world, "range", from: "2026-12-10", to: "2026-12-10");
        var replacementDay = await Get(world, "range", from: "2026-12-22", to: "2026-12-22");

        // A5 (Rescheduled) alone: counted under Rescheduled, with no consultation value and no deposit.
        Assert.Equal((1, 1, 1), (originalDay.Appointments.Total, originalDay.Appointments.Rescheduled, originalDay.DistinctClientCount));
        var original = Currency(originalDay, "USD");
        Assert.Equal((0m, 0, 0m, 0), (original.BookedConsultationValue.Amount, original.BookedConsultationValue.Count,
            original.ReceivedDeposits.Amount, original.ReceivedDeposits.Count));
        // The deposit moved to the replacement A6 and is counted there, once.
        var replacement = Currency(replacementDay, "USD");
        Assert.Equal((60m, 30m, 1), (replacement.BookedConsultationValue.Amount, replacement.ReceivedDeposits.Amount, replacement.ReceivedDeposits.Count));
        // Over the month, client C2 (A2, A5, A6, A11) is counted once.
        Assert.Equal(3, (await Get(world)).DistinctClientCount);
    }

    // ---- BR-068, BR-069, BR-070, BR-071: money ----

    [Fact]
    public async Task Deposits_are_split_by_payment_status()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var usd = Currency(await Get(world), "USD");

        // Received: A1, A2, A6 and A3 (a user cancellation keeps its deposit, BR-034).
        Assert.Equal((120m, 4), (usd.ReceivedDeposits.Amount, usd.ReceivedDeposits.Count));
        // Refunded (A4, dietitian cancellation) and RefundPending (A8) are shown separately and not netted.
        Assert.Equal((30m, 1), (usd.RefundedDeposits.Amount, usd.RefundedDeposits.Count));
        Assert.Equal((30m, 1), (usd.BeingReturned.Amount, usd.BeingReturned.Count));
        // Reversed (A8), Failed and Pending (A7) are excluded from received totals and only counted.
        Assert.Equal((1, 1, 1, 0), (usd.NotReceived.Reversed, usd.NotReceived.Failed, usd.NotReceived.Pending, usd.NotReceived.Other));
    }

    [Fact]
    public async Task Booked_consultation_value_uses_booked_snapshots_only_and_is_labelled_as_not_collected()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();
        await using (var db = world.Context())
        {
            // The dietitians' current prices change; the stored snapshots do not.
            foreach (var dietitian in db.Dietitians)
            {
                dietitian.ConsultationPrice = 999m;
            }

            await db.SaveChangesAsync();
        }

        var stats = await Get(world);

        // A1, A2, A6, D0 and E0 at 60 USD; Pending, Cancelled, Completed and Rescheduled appointments are excluded.
        var usd = Currency(stats, "USD");
        Assert.Equal((300m, 5), (usd.BookedConsultationValue.Amount, usd.BookedConsultationValue.Count));
        Assert.NotEqual(usd.BookedConsultationValue.Amount, usd.ReceivedDeposits.Amount);
        Assert.Equal("Booked Consultation Value — Not Amount Collected", stats.Labels.BookedConsultationValue);
        Assert.Equal(
            "Financial totals relate to appointments scheduled in the selected period, not necessarily payments received during that period.",
            stats.Labels.DateBasis);
    }

    [Fact]
    public async Task Currencies_stay_separate_and_an_unexpected_currency_is_reported_not_converted()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var stats = await Get(world);

        Assert.Equal(["USD", "LBP", "EUR"], stats.Currencies.Select(item => item.Currency));
        var lbp = Currency(stats, "LBP");
        Assert.Equal((true, 4_500_000m, 2_250_000m, 1), (lbp.IsExpectedCurrency, lbp.BookedConsultationValue.Amount, lbp.ReceivedDeposits.Amount, lbp.ReceivedDeposits.Count));
        var eur = Currency(stats, "EUR");
        Assert.Equal((false, 50m, 25m), (eur.IsExpectedCurrency, eur.BookedConsultationValue.Amount, eur.ReceivedDeposits.Amount));
        Assert.True(Currency(stats, "USD").IsExpectedCurrency);
        Assert.Equal(["EUR"], stats.UnexpectedCurrencies);
        // Nothing is converted: USD holds only USD records.
        Assert.Equal(120m, Currency(stats, "USD").ReceivedDeposits.Amount);
    }

    [Fact]
    public async Task Test_payments_are_included_and_flagged()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var stats = await Get(world);
        var realOnly = await Get(world, "range", from: "2026-12-08", to: "2026-12-08");
        var noPayments = await Get(world, "range", from: "2026-12-10", to: "2026-12-10");

        Assert.True(stats.IncludesTestPayments);
        Assert.Equal("TEST PAYMENTS — NO MONEY MOVED", stats.Labels.TestPayments);
        // USD: every deposit except A3's (no provider) is Simulated or IsolatedTest.
        Assert.Equal((8, 1, 1), (Currency(stats, "USD").TestPaymentCount, Currency(stats, "LBP").TestPaymentCount, Currency(stats, "EUR").TestPaymentCount));
        // A3 alone: a received deposit that is not a test payment.
        Assert.False(realOnly.IncludesTestPayments);
        Assert.Equal((30m, 0), (Currency(realOnly, "USD").ReceivedDeposits.Amount, Currency(realOnly, "USD").TestPaymentCount));
        Assert.False(noPayments.IncludesTestPayments);
        // The same providers as FR-070.
        Assert.All(ClinicStatisticsService.TestProviders, provider => Assert.True(PaymentHistoryService.IsTestProvider(provider)));
    }

    // ---- Exclusions: FR-073 attribution, other clinics (BR-073), platform fees (BR-075) ----

    [Fact]
    public async Task Unresolved_independent_and_other_clinics_records_and_platform_fees_are_never_counted()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var a = await Get(world);
        var c = await Get(world, clinicId: world.SecondOwnClinicId);
        var b = await Get(world, clinicId: world.OtherClinicId, viewer: world.OtherAdminId);

        // Clinic A's December figures leave out the Unresolved (15 Dec) and Independent (16 Dec) bookings, clinic B's
        // and clinic C's bookings (14 Dec) and both platform-fee payments, all of which have Succeeded payments.
        Assert.Equal(13, a.Appointments.Total);
        Assert.Equal((120m, 4), (Currency(a, "USD").ReceivedDeposits.Amount, Currency(a, "USD").ReceivedDeposits.Count));
        // Clinic C, managed by the same administrator, is reported on its own and never added to clinic A.
        Assert.Equal((1, 30m, "Clinic C"), (c.Appointments.Total, Currency(c, "USD").ReceivedDeposits.Amount, c.ClinicName));
        Assert.Equal((1, 30m), (b.Appointments.Total, Currency(b, "USD").ReceivedDeposits.Amount));
    }

    [Fact]
    public async Task The_response_carries_no_client_names_emails_or_ids()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        var json = JsonSerializer.Serialize(await Get(world, "all"));

        Assert.DoesNotContain("Secret Client", json);
        Assert.DoesNotContain("@", json);
        Assert.DoesNotContain(world.Client1.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(world.Client2.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(world.A5.ToString(), json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_appointment_of_a_deleted_client_counts_but_adds_no_client()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();
        await using (var db = world.Context())
        {
            // FR-004 account deletion leaves the appointment with no client.
            db.Appointments.Add(new Appointment
            {
                AppointmentID = Guid.NewGuid(),
                UserID = null,
                DietitianID = world.AliceId,
                StartsAt = ClinicStatisticsWorld.Dec(12),
                EndsAt = ClinicStatisticsWorld.Dec(12).AddHours(1),
                Mode = "Online",
                Status = "Booked",
                ConsultationPriceSnapshot = 60m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 30m,
                ClinicID = world.ClinicId,
                ClinicAttribution = "Booking",
            });
            await db.SaveChangesAsync();
        }

        var stats = await Get(world);

        Assert.Equal((14, 3, 3), (stats.Appointments.Total, stats.Appointments.PastBooked, stats.DistinctClientCount));
        var alice = stats.Dietitians.Single(item => item.DietitianId == world.AliceId);
        Assert.Equal((12, 3), (alice.Appointments.Total, alice.DistinctClientCount));
        Assert.Equal((360m, 6), (Currency(stats, "USD").BookedConsultationValue.Amount, Currency(stats, "USD").BookedConsultationValue.Count));
    }

    [Fact]
    public async Task Deposit_totals_agree_with_the_FR070_payment_records()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();

        // FR-070 lists every payment record of the administrator's clinics (A and C), one page at a time.
        var history = new PaymentHistoryService(world);
        var items = new List<SmartNutrition.Models.Payments.PaymentHistoryItemResponse>();
        for (var offset = 0; ; offset += PaymentHistoryService.MaxPageSize)
        {
            var page = (await history.ListAsync(world.AdminId, offset, PaymentHistoryService.MaxPageSize, default)).Value!;
            items.AddRange(page.Items);
            if (!page.HasMore)
            {
                break;
            }
        }

        var a = await Get(world, "all");
        var c = await Get(world, "all", clinicId: world.SecondOwnClinicId);
        var deposits = items.Where(item => item.Purpose == "AppointmentDeposit").ToList();
        // FR-070 also shows the clinic's platform-fee records; FR-074 leaves them out (BR-075).
        Assert.Equal(2, items.Count(item => item.Purpose == "ClinicPlatformFee"));

        foreach (var code in deposits.Select(item => item.Currency).Distinct())
        {
            decimal Sum(string status) => deposits.Where(item => item.Currency == code && item.Status == status).Sum(item => item.Amount);
            int Count(string status) => deposits.Count(item => item.Currency == code && item.Status == status);
            var totals = new[] { a, c }.SelectMany(item => item.Currencies).Where(item => item.Currency == code).ToList();
            Assert.Equal(Sum("Succeeded"), totals.Sum(item => item.ReceivedDeposits.Amount));
            Assert.Equal(Count("Succeeded"), totals.Sum(item => item.ReceivedDeposits.Count));
            Assert.Equal(Sum("Refunded"), totals.Sum(item => item.RefundedDeposits.Amount));
            Assert.Equal(Sum("RefundPending"), totals.Sum(item => item.BeingReturned.Amount));
            Assert.Equal(Count("Reversed"), totals.Sum(item => item.NotReceived.Reversed));
            Assert.Equal(Count("Failed"), totals.Sum(item => item.NotReceived.Failed));
            Assert.Equal(Count("Pending"), totals.Sum(item => item.NotReceived.Pending));
            Assert.Equal(deposits.Count(item => item.Currency == code && item.IsTest), totals.Sum(item => item.TestPaymentCount));
        }

        // And for one month: FR-070 records whose appointment starts in December (Beirut) in clinic A.
        var december = await Get(world);
        var inDecember = deposits
            .Where(item => item.Appointment is { } appointment
                && appointment.StartsAt >= december.Period.StartsFromUtc && appointment.StartsAt < december.Period.StartsBeforeUtc
                && item.Currency == "USD" && item.Status == "Succeeded")
            .ToList();
        // Clinic C's 14 Dec deposit is in FR-070's list but belongs to clinic C.
        Assert.Equal(Currency(december, "USD").ReceivedDeposits.Amount + 30m, inDecember.Sum(item => item.Amount));
    }

    [Fact]
    public async Task Without_the_Beirut_time_zone_the_service_is_unavailable_and_does_not_fall_back()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();
        var service = new ClinicStatisticsService(world, world.Clock, () => null);

        var result = await service.GetAsync(world.AdminId, world.ClinicId, null, null, null, null, default);

        Assert.Equal(ClinicManagementOutcome.Unavailable, result.Outcome);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Nothing_is_written()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();
        string Snapshot()
        {
            using var db = world.Context();
            return JsonSerializer.Serialize(new
            {
                Appointments = db.Appointments.AsNoTracking().OrderBy(item => item.AppointmentID).ToList(),
                Payments = db.Payments.AsNoTracking().OrderBy(item => item.PaymentID).ToList(),
                Fees = db.ClinicPlatformFees.AsNoTracking().ToList(),
                Dietitians = db.Dietitians.AsNoTracking().OrderBy(item => item.DietitianID).ToList(),
            }, new JsonSerializerOptions { ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles });
        }

        var before = Snapshot();
        await Get(world);
        await Get(world, "all");

        Assert.Equal(before, Snapshot());
    }

    // ---- Authorization (NFR-004) ----

    [Fact]
    public async Task Other_roles_other_clinics_and_an_outage_are_refused()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();
        var service = world.Service();

        foreach (var viewer in new[] { world.Client1, world.AliceId, world.PlatformAdminId, Guid.NewGuid() })
        {
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.GetAsync(viewer, world.ClinicId, null, null, null, null, default)).Outcome);
        }

        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.GetAsync(world.AdminId, world.OtherClinicId, null, null, null, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.GetAsync(world.OtherAdminId, world.ClinicId, null, null, null, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.GetAsync(world.AdminId, Guid.NewGuid(), null, null, null, null, default)).Outcome);
        world.TrustedConfigured = false;
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await service.GetAsync(world.AdminId, world.ClinicId, null, null, null, null, default)).Outcome);
    }

    [Fact]
    public async Task The_endpoint_enforces_sign_in_role_and_ownership_and_is_read_only()
    {
        var world = await ClinicFr073World.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(world.Fx);
        var client = host.GetTestClient();
        async Task<HttpResponseMessage> Send(HttpMethod method, string path, Guid? user) =>
            await client.SendAsync(PaymentEndpointHost.Request(method, path, user, null));
        var own = $"/api/clinic-admin/clinics/{world.ClinicId}/statistics";
        var other = $"/api/clinic-admin/clinics/{world.OtherClinicId}/statistics";

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, own, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own, world.Fx.UserId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own, world.Fx.DietitianId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own, world.PlatformAdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, other, world.AdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, own + "?period=week", world.AdminId)).StatusCode);

        var ok = await Send(HttpMethod.Get, own + "?period=range&from=2026-12-01&to=2026-12-31", world.AdminId);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        using var body = JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
        Assert.Equal("range", body.RootElement.GetProperty("period").GetProperty("kind").GetString());
        Assert.Equal("Asia/Beirut", body.RootElement.GetProperty("period").GetProperty("timeZone").GetString());
        Assert.Equal("TEST PAYMENTS — NO MONEY MOVED", body.RootElement.GetProperty("labels").GetProperty("testPayments").GetString());

        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            var response = await Send(method, own, world.AdminId);
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        }

        world.Fx.TrustedConfigured = false;
        var unavailable = await Send(HttpMethod.Get, own, world.AdminId);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.True(unavailable.Headers.Contains("Retry-After"));
    }

    // ---- Performance (NFR-002) ----

    [Fact]
    public async Task The_query_count_does_not_grow_with_the_number_of_appointments()
    {
        var world = await ClinicStatisticsWorld.CreateAsync();
        world.Queries = new AppointmentBookingServiceTests.QueryCounter();
        await Get(world);
        var small = world.Queries.Count;

        await world.AddBookedAsync(60);
        world.Queries = new AppointmentBookingServiceTests.QueryCounter();
        var large = await Get(world);

        // NFR-002: one query whatever the volume (access, appointment groups, deposit groups and dietitians together).
        Assert.Equal(1, small);
        Assert.Equal(small, world.Queries.Count);
        Assert.Equal(73, large.Appointments.Total);
        // 120 USD from the original four deposits plus 60 new deposits of 30 USD.
        Assert.Equal((1_920m, 64), (Currency(large, "USD").ReceivedDeposits.Amount, Currency(large, "USD").ReceivedDeposits.Count));
    }

    [Fact]
    public void The_queries_translate_to_postgresql_aggregates()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=fr074_offline;Username=offline", npgsql => npgsql.SetPostgresVersion(17, 0))
            .Options);
        var counted = ClinicStatisticsService.CountedAppointments(
            db, Guid.NewGuid(), new DateTime(2026, 11, 30, 22, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 31, 22, 0, 0, DateTimeKind.Utc));

        var sql = ClinicStatisticsService.StatisticsRows(db, Guid.NewGuid(), Guid.NewGuid(), counted, DateTime.UtcNow).ToQueryString();

        // Four kinds of row in one statement, aggregated by the database.
        Assert.Equal(3, CountOf(sql, "UNION ALL"));
        Assert.Equal(2, CountOf(sql, "GROUP BY"));
        Assert.Contains("sum(", sql, StringComparison.OrdinalIgnoreCase);
        // Access: stored role and managed clinic; the data rows are gated on the same check.
        Assert.Contains("\"ManagerUserID\"", sql);
        Assert.Contains("\"Role\"", sql);
        Assert.Contains("EXISTS", sql);
        Assert.Contains("\"ClinicAttribution\"", sql);
        Assert.Contains("\"Dietitians\"", sql);
        Assert.Contains("\"Purpose\"", sql);
        Assert.DoesNotContain("\"Email\"", sql);
        Assert.DoesNotContain("ClinicPlatformFees", sql);
    }

    [Theory]
    [InlineData("user")]
    [InlineData("dietitian")]
    [InlineData("other-admin")]
    [InlineData("admin-other-clinic")]
    public async Task Only_the_access_row_leaves_the_database_for_anyone_but_the_clinic_manager(string who)
    {
        var world = await ClinicStatisticsWorld.CreateAsync();
        var (viewer, clinic) = who switch
        {
            "user" => (world.Client1, world.ClinicId),
            "dietitian" => (world.AliceId, world.ClinicId),
            "other-admin" => (world.OtherAdminId, world.ClinicId),
            _ => (world.AdminId, world.OtherClinicId),
        };
        await using var scope = await ((ITrustedDatabase)world).BeginAsync(default);
        var counted = ClinicStatisticsService.CountedAppointments(scope.Db, clinic, null, null);
        var rows = await ClinicStatisticsService.StatisticsRows(scope.Db, viewer, clinic, counted, world.Clock.GetUtcNow().UtcDateTime)
            .ToListAsync();

        var only = Assert.Single(rows);
        Assert.Equal(ClinicStatisticsService.AccessRow, only.Kind);
        Assert.Null(only.Name);
    }

    private static int CountOf(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
