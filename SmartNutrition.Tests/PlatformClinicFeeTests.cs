using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.PlatformFees;
using SmartNutrition.Payments;
using SmartNutrition.PlatformFees;
using SmartNutrition.Professional;
using Xunit;
using static SmartNutrition.Tests.PlatformClinicFeeWorld;

namespace SmartNutrition.Tests;

/// <summary>FR-075 Platform Clinic Fee (BR-077 to BR-094): configuration, billing, payments, authorization, FR-070.</summary>
public sealed class PlatformClinicFeeTests
{
    // ---------- Calendar rules (BR-080, BR-082, BR-085) ----------

    [Fact]
    public void Beirut_calendar_months_due_dates_and_overdue_are_derived()
    {
        var zone = PlatformFeeCalendar.Zone;
        Assert.NotNull(zone);
        // 2026-12-31 22:30 UTC is already 1 January 2027 in Beirut (UTC+2).
        var today = PlatformFeeCalendar.TodayOf(new DateTime(2026, 12, 31, 22, 30, 0, DateTimeKind.Utc), zone!);
        Assert.Equal(new DateOnly(2027, 1, 1), today);
        Assert.Equal(January, PlatformFeeCalendar.MonthOf(today));
        Assert.Equal(new DateOnly(2026, 12, 31), PlatformFeeCalendar.PeriodEndOf(December));
        Assert.Equal(new DateOnly(2027, 2, 28), PlatformFeeCalendar.PeriodEndOf(February));
        Assert.Equal(new DateOnly(2026, 12, 10), PlatformFeeCalendar.DueDateOf(December));

        Assert.False(PlatformFeeCalendar.IsOverdue("Due", new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 10)));
        Assert.True(PlatformFeeCalendar.IsOverdue("Due", new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 11)));
        Assert.False(PlatformFeeCalendar.IsOverdue("Paid", new DateOnly(2026, 12, 10), new DateOnly(2027, 3, 1)));
        Assert.False(PlatformFeeCalendar.IsOverdue("Waived", new DateOnly(2026, 12, 10), new DateOnly(2027, 3, 1)));
        Assert.Equal("Overdue", PlatformFeeCalendar.DisplayStatusOf("Due", new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 13)));
        Assert.Equal("December 2026", PlatformFeeCalendar.MonthLabel(December));
    }

    [Theory]
    [InlineData("2027-01", true)]
    [InlineData(" 2027-01 ", true)]
    [InlineData("2027-1", false)]
    [InlineData("2027-13", false)]
    [InlineData("2027-01-01", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Billing_months_are_parsed_strictly(string? value, bool valid)
    {
        Assert.Equal(valid, PlatformFeeCalendar.TryParseMonth(value, out var month));
        if (valid)
        {
            Assert.Equal(January, month);
        }
    }

    [Fact]
    public void Price_for_a_month_is_the_newest_effective_one_and_later_rows_replace_earlier_ones()
    {
        var created = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var first = new PlatformFeeService.PriceRow(Guid.NewGuid(), 25m, "USD", December, created);
        var february = new PlatformFeeService.PriceRow(Guid.NewGuid(), 30m, "USD", February, created.AddDays(1));
        var februaryCorrected = new PlatformFeeService.PriceRow(Guid.NewGuid(), 35m, "USD", February, created.AddDays(2));
        var prices = new[] { first, february, februaryCorrected };

        Assert.Null(PlatformFeeService.PriceFor(prices, new DateOnly(2026, 11, 1)));
        Assert.Equal(first, PlatformFeeService.PriceFor(prices, December));
        Assert.Equal(first, PlatformFeeService.PriceFor(prices, January));
        Assert.Equal(februaryCorrected, PlatformFeeService.PriceFor(prices, February));
        Assert.Equal(februaryCorrected, PlatformFeeService.PriceFor(prices, new DateOnly(2027, 6, 1)));

        Assert.Equal(0, PlatformFeeService.ExpectedMonths(December, null, December));
        Assert.Equal(1, PlatformFeeService.ExpectedMonths(December, December, December));
        Assert.Equal(0, PlatformFeeService.ExpectedMonths(January, December, December));
        Assert.Equal(3, PlatformFeeService.ExpectedMonths(December, December, February));
        Assert.Equal(PlatformFeeService.MaxCatchUpMonths, PlatformFeeService.ExpectedMonths(new DateOnly(2020, 1, 1), new DateOnly(2020, 1, 1), February));
    }

    // ---------- Price configuration (BR-077, BR-078, BR-087, BR-091) ----------

    [Fact]
    public async Task The_first_price_may_start_in_the_current_month_and_later_prices_only_in_future_months()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var schedule = await world.PriceAsync(25m, December);
        Assert.Equal(25m, schedule.Current!.Amount);
        Assert.Equal("USD", schedule.Current.Currency);
        Assert.Equal("Platform Admin", schedule.Current.CreatedByName);
        Assert.Equal(January, schedule.EarliestEffectiveMonth);

        var sameMonth = await world.Fees().ConfigureAsync(
            world.SystemAdminId, new ConfigurePlatformFeeRequest { Amount = 30m, EffectiveMonth = "2026-12" }, default);
        Assert.Equal(ClinicManagementOutcome.Conflict, sameMonth.Outcome);
        Assert.Equal(PlatformFeeService.Messages.MonthNotFuture, sameMonth.Message);

        var past = await world.Fees().ConfigureAsync(
            world.SystemAdminId, new ConfigurePlatformFeeRequest { Amount = 30m, EffectiveMonth = "2026-11" }, default);
        Assert.Equal(ClinicManagementOutcome.Conflict, past.Outcome);

        var tooFar = await world.Fees().ConfigureAsync(
            world.SystemAdminId, new ConfigurePlatformFeeRequest { Amount = 30m, EffectiveMonth = "2029-01" }, default);
        Assert.Equal(ClinicManagementOutcome.Conflict, tooFar.Outcome);
        Assert.Equal(PlatformFeeService.Messages.MonthTooFar, tooFar.Message);

        var next = await world.PriceAsync(30m, February);
        Assert.Equal(25m, next.Current!.Amount);
        var upcoming = Assert.Single(next.History, item => item.State == "Upcoming");
        Assert.Equal(30m, upcoming.Amount);
        Assert.Equal("February 2027", upcoming.EffectiveMonthLabel);
        Assert.Equal(2, next.History.Count);
    }

    [Fact]
    public async Task A_first_price_cannot_start_in_a_past_month()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var result = await world.Fees().ConfigureAsync(
            world.SystemAdminId, new ConfigurePlatformFeeRequest { Amount = 25m, EffectiveMonth = "2026-11" }, default);
        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(PlatformFeeService.Messages.MonthNotFuture, result.Message);
    }

    [Theory]
    [InlineData(null, "2027-01", "amount")]
    [InlineData("0", "2027-01", "amount")]
    [InlineData("-5", "2027-01", "amount")]
    [InlineData("100000.01", "2027-01", "amount")]
    [InlineData("12.345", "2027-01", "amount")]
    [InlineData("25", null, "effectiveMonth")]
    [InlineData("25", "January", "effectiveMonth")]
    public async Task Invalid_prices_are_refused_with_field_errors(string? amount, string? month, string field)
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var result = await world.Fees().ConfigureAsync(
            world.SystemAdminId,
            new ConfigurePlatformFeeRequest { Amount = amount is null ? null : decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), EffectiveMonth = month },
            default);
        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(field));
        await using var db = world.Fx.Context();
        Assert.False(await db.PlatformFeeSchedules.AnyAsync());
    }

    [Fact]
    public async Task Only_the_stored_System_Administrator_role_configures_lists_or_waives()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        foreach (var caller in new[] { world.ManagerId, world.Fx.UserId, world.Fx.DietitianId, Guid.NewGuid() })
        {
            var fees = world.Fees();
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await fees.GetScheduleAsync(caller, default)).Outcome);
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await fees.ConfigureAsync(
                caller, new ConfigurePlatformFeeRequest { Amount = 1m, EffectiveMonth = "2027-01" }, default)).Outcome);
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await fees.ListAllAsync(caller, null, null, null, default)).Outcome);
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await fees.WaiveAsync(
                caller, fee.FeeId, new WaivePlatformFeeRequest { Reason = "Goodwill" }, default)).Outcome);
        }

        await using var db = world.Fx.Context();
        Assert.Single(await db.PlatformFeeSchedules.ToListAsync());
        Assert.Equal("Due", (await world.FeeAsync(fee.FeeId)).Status);
    }

    // ---------- Fee records (BR-080 to BR-082, BR-087, BR-090, BR-094) ----------

    [Fact]
    public async Task Without_a_price_no_fee_is_recorded()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var view = await world.ClinicViewAsync();
        Assert.Null(view.Current);
        Assert.Empty(view.Fees);
        Assert.Equal(PlatformFeeService.Messages.NoPrice, view.Notice);
        Assert.Equal(0, await world.Fees().GenerateDueFeesAsync(default));
        Assert.Empty(await world.AllFeesAsync());
    }

    [Fact]
    public async Task Reading_creates_one_snapshot_fee_per_clinic_and_month_and_repeated_reads_add_nothing()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync(25m);
        Assert.Equal(25m, fee.Amount);
        Assert.Equal("USD", fee.Currency);
        Assert.Equal(December, fee.PeriodStart);
        Assert.Equal(new DateOnly(2026, 12, 31), fee.PeriodEnd);
        Assert.Equal(new DateOnly(2026, 12, 10), fee.DueDate);
        Assert.Equal("Due", fee.Status);
        Assert.True(fee.CanPay);
        Assert.False(fee.CanWaive);

        await world.ClinicViewAsync();
        await world.ClinicViewAsync();
        var stored = Assert.Single(await world.AllFeesAsync(), item => item.ClinicID == world.ClinicId);
        Assert.Equal(fee.FeeId, stored.FeeID);
        Assert.NotEqual(Guid.Empty, stored.ScheduleID);
        Assert.Null(stored.PaymentID);
    }

    [Fact]
    public async Task Overdue_is_shown_after_the_10th_and_never_stored()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        world.At(2026, 12, 5);
        var early = await world.DecemberFeeAsync();
        Assert.Equal("Due", early.DisplayStatus);
        Assert.False(early.IsOverdue);

        world.At(2026, 12, 10, hourUtc: 20);
        Assert.Equal("Due", (await world.ClinicViewAsync()).Current!.DisplayStatus);

        world.At(2026, 12, 11);
        var late = (await world.ClinicViewAsync()).Current!;
        Assert.Equal("Overdue", late.DisplayStatus);
        Assert.True(late.IsOverdue);
        Assert.Equal("Due", late.Status);
        Assert.Equal("Due", (await world.FeeAsync(late.FeeId)).Status);
    }

    [Fact]
    public async Task A_first_price_from_next_month_bills_nothing_now_and_the_notice_names_that_month()
    {
        // The isolated configuration of 2026-12-16: billing start December 2026, first price 30 USD from January 2027.
        var world = await PlatformClinicFeeWorld.CreateAsync();
        world.At(2026, 12, 16);
        await world.PriceAsync(30m, January);

        var december = await world.ClinicViewAsync();
        Assert.Null(december.Current);
        Assert.Empty(december.Fees);
        Assert.Equal("Platform fees for this clinic start in January 2027.", december.Notice);
        Assert.Equal(0, await world.Fees().GenerateDueFeesAsync(default));
        Assert.Empty(await world.AllFeesAsync());

        world.At(2027, 1, 2);
        var january = (await world.ClinicViewAsync()).Current!;
        Assert.Equal(January, january.PeriodStart);
        Assert.Equal(new DateOnly(2027, 1, 31), january.PeriodEnd);
        Assert.Equal(new DateOnly(2027, 1, 10), january.DueDate);
        Assert.Equal(30m, january.Amount);
        Assert.Equal("USD", january.Currency);
        Assert.Equal("Due", january.DisplayStatus);
        var stored = Assert.Single(await world.AllFeesAsync(), item => item.ClinicID == world.ClinicId);
        Assert.Equal(January, stored.PeriodStart);

        world.At(2027, 1, 11);
        Assert.Equal("Overdue", (await world.ClinicViewAsync()).Current!.DisplayStatus);
    }

    [Fact]
    public async Task A_clinic_whose_billing_starts_later_has_no_fee_until_then()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        await world.PriceAsync(25m, December);
        var view = await world.ClinicViewAsync(world.LaterClinicId, world.OtherManagerId);
        Assert.Null(view.Current);
        Assert.Equal("Platform fees for this clinic start in January 2027.", view.Notice);

        world.At(2027, 1, 2);
        var january = await world.ClinicViewAsync(world.LaterClinicId, world.OtherManagerId);
        Assert.Equal(January, january.Current!.PeriodStart);
        Assert.Single(january.Fees);
    }

    [Fact]
    public async Task A_new_price_applies_to_future_months_only_and_existing_records_keep_their_amount()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var december = await world.DecemberFeeAsync(25m);
        await world.PriceAsync(40m, February);
        Assert.Equal(25m, (await world.FeeAsync(december.FeeId)).Amount);

        world.At(2027, 2, 3);
        var view = await world.ClinicViewAsync();
        Assert.Equal(new[] { February, January, December }, view.Fees.Select(item => item.PeriodStart));
        Assert.Equal(new[] { 40m, 25m, 25m }, view.Fees.Select(item => item.Amount));
        Assert.Equal(25m, (await world.FeeAsync(december.FeeId)).Amount);
    }

    [Fact]
    public async Task The_sweep_creates_missing_months_for_every_clinic_once()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        await world.PriceAsync(25m, December);
        world.At(2027, 2, 1);
        Assert.Equal(3 + 3 + 2, await world.Fees().GenerateDueFeesAsync(default));
        Assert.Equal(0, await world.Fees().GenerateDueFeesAsync(default));
        var fees = await world.AllFeesAsync();
        Assert.Equal(8, fees.Count);
        Assert.Equal(fees.Count, fees.Select(item => (item.ClinicID, item.PeriodStart)).Distinct().Count());
        Assert.DoesNotContain(fees, item => item.ClinicID == world.LaterClinicId && item.PeriodStart < January);
        Assert.All(fees, item => Assert.Equal(item.PeriodStart.AddDays(9), item.DueDate));
    }

    [Fact]
    public async Task The_FR068_sweep_cycle_runs_fee_creation_at_most_every_15_minutes()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        await world.PriceAsync(25m, December);
        var job = new PlatformFeeGenerationJob(world.Fx, world.Fx.Clock);

        var first = await AppointmentHoldSweeper.RunCycleAsync(world.Fx, null, job, world.Fx.Clock, NullLogger.Instance, default);
        Assert.Equal(2, first.FeesCreated);
        var soon = await AppointmentHoldSweeper.RunCycleAsync(world.Fx, null, job, world.Fx.Clock, NullLogger.Instance, default);
        Assert.Null(soon.FeesCreated);

        world.At(2027, 1, 1, hourUtc: 12);
        var later = await AppointmentHoldSweeper.RunCycleAsync(world.Fx, null, job, world.Fx.Clock, NullLogger.Instance, default);
        Assert.Equal(3, later.FeesCreated);
        Assert.Equal(5, (await world.AllFeesAsync()).Count);
    }

    // ---------- Clinic administrator access (BR-091, BR-094) ----------

    [Fact]
    public async Task Clinic_administrators_see_only_their_own_clinic_and_other_roles_are_refused()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        var fees = world.Fees();

        Assert.Equal(ClinicManagementOutcome.NotFound, (await fees.GetClinicFeesAsync(world.OtherManagerId, world.ClinicId, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await fees.GetClinicFeesAsync(world.ManagerId, Guid.NewGuid(), default)).Outcome);
        foreach (var caller in new[] { world.Fx.UserId, world.Fx.DietitianId, world.SystemAdminId, Guid.NewGuid() })
        {
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await fees.GetClinicFeesAsync(caller, world.ClinicId, default)).Outcome);
        }

        var payments = world.Payments();
        Assert.Equal(ClinicManagementOutcome.NotFound,
            (await payments.StartAttemptAsync(world.OtherManagerId, world.ClinicId, fee.FeeId, "Card", default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound,
            (await payments.StartAttemptAsync(world.OtherManagerId, world.OtherClinicId, fee.FeeId, "Card", default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden,
            (await payments.StartAttemptAsync(world.Fx.UserId, world.ClinicId, fee.FeeId, "Card", default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden,
            (await payments.StartAttemptAsync(world.SystemAdminId, world.ClinicId, fee.FeeId, "Card", default)).Outcome);
        await using var db = world.Fx.Context();
        Assert.False(await db.Payments.AnyAsync(item => item.Purpose == "ClinicPlatformFee"));
    }

    // ---------- Payments (BR-083, BR-084, BR-089) ----------

    [Fact]
    public async Task Paying_with_Card_marks_the_fee_Paid_only_after_the_provider_confirms()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync(25m);
        var attempt = await world.StartAsync(fee.FeeId);
        Assert.Equal("Pending", attempt.Status);
        Assert.Equal(25m, attempt.Amount);
        Assert.Equal("USD", attempt.Currency);
        Assert.NotNull(attempt.CheckoutPath);
        Assert.True(attempt.IsTest);
        Assert.Equal(PaymentLabels.TestPayment, attempt.TestLabel);
        Assert.Equal("Due", attempt.FeeStatus);

        var pending = (await world.ClinicViewAsync()).Current!;
        Assert.Equal("Due", pending.Status);
        Assert.True(pending.PaymentInProgress);

        await world.SubmitAsync(attempt, SimulatedCheckoutAction.Pay);
        Assert.Equal("Due", (await world.FeeAsync(fee.FeeId)).Status);

        var verified = await world.VerifyAsync(attempt);
        Assert.Equal("Succeeded", verified.Status);
        Assert.Equal("Paid", verified.FeeStatus);
        var stored = await world.FeeAsync(fee.FeeId);
        Assert.Equal("Paid", stored.Status);
        Assert.Equal(attempt.PaymentId, stored.PaymentID);
        Assert.Equal(world.ManagerId, stored.PaidByUserID);
        Assert.NotNull(stored.PaidAt);
        var payment = await world.PaymentAsync(attempt.PaymentId);
        Assert.Equal(world.ClinicId, payment.ClinicID);
        Assert.Equal(fee.FeeId, payment.ClinicPlatformFeeID);
        Assert.Null(payment.AppointmentID);
        Assert.NotNull(payment.VerifiedAt);

        var paid = (await world.ClinicViewAsync()).Current!;
        Assert.Equal("Paid", paid.DisplayStatus);
        Assert.True(paid.ReceiptAvailable);
        Assert.Equal(attempt.PaymentId, paid.PaymentId);
        Assert.False(paid.CanPay);
        Assert.Equal("Clinic Manager", paid.PaidByName);
    }

    [Fact]
    public async Task A_paid_fee_cannot_be_paid_or_waived_again()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        var attempt = await world.StartAsync(fee.FeeId);
        await world.SubmitAsync(attempt, SimulatedCheckoutAction.Pay);
        await world.VerifyAsync(attempt);

        var again = await world.Payments().StartAttemptAsync(world.ManagerId, world.ClinicId, fee.FeeId, "Whish", default);
        Assert.Equal(ClinicManagementOutcome.Conflict, again.Outcome);
        Assert.Equal(ClinicFeePaymentService.Messages.AlreadyPaid, again.Message);
        var waive = await world.Fees().WaiveAsync(world.SystemAdminId, fee.FeeId, new WaivePlatformFeeRequest { Reason = "Goodwill" }, default);
        Assert.Equal(ClinicManagementOutcome.Conflict, waive.Outcome);
        Assert.Equal(PlatformFeeService.Messages.AlreadyPaid, waive.Message);
        Assert.Equal("Paid", (await world.FeeAsync(fee.FeeId)).Status);
    }

    [Fact]
    public async Task A_declined_payment_leaves_the_fee_due_and_can_be_retried_without_penalty()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync(25m);
        var declined = await world.StartAsync(fee.FeeId);
        await world.SubmitAsync(declined, SimulatedCheckoutAction.Decline);
        var result = await world.VerifyAsync(declined);
        Assert.Equal("Failed", result.Status);
        Assert.Equal("Declined", result.StatusReason);
        Assert.Equal(ClinicFeePaymentService.Messages.Failed, result.Notice);
        var due = await world.FeeAsync(fee.FeeId);
        Assert.Equal("Due", due.Status);
        Assert.Equal(25m, due.Amount);

        var retry = await world.StartAsync(fee.FeeId, "OMT");
        Assert.NotEqual(declined.PaymentId, retry.PaymentId);
        Assert.Equal(25m, retry.Amount);
        await world.SubmitAsync(retry, SimulatedCheckoutAction.Pay);
        Assert.Equal("Paid", (await world.VerifyAsync(retry)).FeeStatus);
    }

    [Fact]
    public async Task An_open_attempt_is_resumed_and_switching_method_supersedes_it()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        var first = await world.StartAsync(fee.FeeId, "Card");
        var resumed = await world.StartAsync(fee.FeeId, "card");
        Assert.Equal(first.PaymentId, resumed.PaymentId);

        var switched = await world.StartAsync(fee.FeeId, "Whish");
        Assert.NotEqual(first.PaymentId, switched.PaymentId);
        var previous = await world.PaymentAsync(first.PaymentId);
        Assert.Equal("Failed", previous.Status);
        Assert.Equal("Superseded", previous.StatusReason);
        await using var db = world.Fx.Context();
        Assert.Equal(1, await db.Payments.CountAsync(item => item.ClinicPlatformFeeID == fee.FeeId && item.Status == "Pending"));
    }

    [Fact]
    public async Task Unknown_methods_are_refused_and_the_request_cannot_carry_an_amount()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        var result = await world.Payments().StartAttemptAsync(world.ManagerId, world.ClinicId, fee.FeeId, "Bitcoin", default);
        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Equal(
            new[] { nameof(StartPlatformFeePaymentRequest.Method) },
            typeof(StartPlatformFeePaymentRequest).GetProperties().Select(property => property.Name));
    }

    [Fact]
    public async Task A_verified_provider_callback_settles_the_fee_and_a_replay_changes_nothing()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        var attempt = await world.StartAsync(fee.FeeId);
        var callback = await world.SubmitAsync(attempt, SimulatedCheckoutAction.Pay);
        // The simulator already delivered this callback through the submit path only when the page posts it;
        // here it is handed to the FR-069 callback handler directly, like an HTTP delivery.
        var outcome = await world.Deposits().HandleCallbackAsync(world.Fx.Simulator.Name, callback, default);
        Assert.Equal(DepositCallbackOutcome.Applied, outcome);
        Assert.Equal("Paid", (await world.FeeAsync(fee.FeeId)).Status);
        Assert.Equal(DepositCallbackOutcome.Replay, await world.Deposits().HandleCallbackAsync(world.Fx.Simulator.Name, callback, default));
    }

    [Fact]
    public async Task Without_the_fee_service_a_fee_callback_is_not_applied()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        var attempt = await world.StartAsync(fee.FeeId);
        var callback = await world.SubmitAsync(attempt, SimulatedCheckoutAction.Pay);
        var outcome = await world.Deposits(withFees: false).HandleCallbackAsync(world.Fx.Simulator.Name, callback, default);
        Assert.Equal(DepositCallbackOutcome.PaymentNotFound, outcome);
        Assert.Equal("Due", (await world.FeeAsync(fee.FeeId)).Status);
        Assert.Equal("Pending", (await world.PaymentAsync(attempt.PaymentId)).Status);
    }

    [Fact]
    public async Task The_background_check_settles_a_paid_attempt_without_the_app_returning()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        var attempt = await world.StartAsync(fee.FeeId);
        await world.SubmitAsync(attempt, SimulatedCheckoutAction.Pay);
        Assert.Equal(0, await world.Payments().VerifyDueAttemptsAsync(10, default));

        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(2));
        Assert.Equal(1, await world.Payments().VerifyDueAttemptsAsync(10, default));
        Assert.Equal("Paid", (await world.FeeAsync(fee.FeeId)).Status);
    }

    [Fact]
    public async Task An_abandoned_attempt_expires_and_the_fee_stays_due()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        var attempt = await world.StartAsync(fee.FeeId);
        Assert.Equal(DepositPaymentServiceTests.Start.UtcDateTime + ClinicFeePaymentService.AttemptWindow, attempt.AttemptExpiresAt);

        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(31));
        await world.Payments().VerifyDueAttemptsAsync(10, default);
        var payment = await world.PaymentAsync(attempt.PaymentId);
        Assert.Equal("Failed", payment.Status);
        Assert.Equal("Expired", payment.StatusReason);
        Assert.Equal("Due", (await world.FeeAsync(fee.FeeId)).Status);
    }

    [Fact]
    public async Task A_payment_for_an_already_settled_fee_is_returned_as_a_duplicate()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync(25m);
        var first = await world.StartAsync(fee.FeeId);
        await world.SubmitAsync(first, SimulatedCheckoutAction.Pay);
        await world.VerifyAsync(first);

        var stray = await StrayAttemptAsync(world, fee.FeeId, 25m);
        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(2));
        await world.Payments().VerifyDueAttemptsAsync(10, default);
        var returned = await world.PaymentAsync(stray);
        Assert.Equal("Reversed", returned.Status);
        Assert.Equal("Duplicate", returned.StatusReason);
        Assert.NotNull(returned.ReversalReference);
        var settled = await world.FeeAsync(fee.FeeId);
        Assert.Equal("Paid", settled.Status);
        Assert.Equal(first.PaymentId, settled.PaymentID);
    }

    [Fact]
    public async Task A_payment_with_the_wrong_amount_never_settles_the_fee_and_is_returned()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync(25m);
        var stray = await StrayAttemptAsync(world, fee.FeeId, 20m);
        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(2));
        await world.Payments().VerifyDueAttemptsAsync(10, default);
        var returned = await world.PaymentAsync(stray);
        Assert.Equal("Reversed", returned.Status);
        Assert.Equal("AmountMismatch", returned.StatusReason);
        Assert.Equal("Due", (await world.FeeAsync(fee.FeeId)).Status);
    }

    [Fact]
    public async Task A_payment_made_after_its_window_closed_is_returned_and_the_fee_stays_due()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        world.Fx.Options.Simulated.LatePaymentWindowEnabled = true;
        var fee = await world.DecemberFeeAsync();
        var attempt = await world.StartAsync(fee.FeeId);
        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddMinutes(31));
        await world.SubmitAsync(attempt, SimulatedCheckoutAction.Pay);
        var result = await world.VerifyAsync(attempt);
        Assert.Equal("Reversed", result.Status);
        Assert.Equal("LateAfterHold", result.StatusReason);
        Assert.Equal("Due", (await world.FeeAsync(fee.FeeId)).Status);
    }

    // ---------- Waivers (BR-089) ----------

    [Fact]
    public async Task A_pending_payment_blocks_a_waiver_until_it_ends()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        var attempt = await world.StartAsync(fee.FeeId);
        var admin = await world.Fees().ListAllAsync(world.SystemAdminId, world.ClinicId, null, null, default);
        Assert.False(Assert.Single(admin.Value!.Fees).CanWaive);

        var blocked = await world.Fees().WaiveAsync(world.SystemAdminId, fee.FeeId, new WaivePlatformFeeRequest { Reason = "Goodwill" }, default);
        Assert.Equal(ClinicManagementOutcome.Conflict, blocked.Outcome);
        Assert.Equal(PlatformFeeService.Messages.PendingPayment, blocked.Message);
        Assert.Equal("Due", (await world.FeeAsync(fee.FeeId)).Status);

        await world.Payments().CancelAttemptAsync(world.ManagerId, world.ClinicId, fee.FeeId, attempt.PaymentId, default);
        Assert.Equal("Abandoned", (await world.PaymentAsync(attempt.PaymentId)).StatusReason);
        var waived = await world.Fees().WaiveAsync(world.SystemAdminId, fee.FeeId, new WaivePlatformFeeRequest { Reason = "  Launch promotion  " }, default);
        Assert.Equal(ClinicManagementOutcome.Ok, waived.Outcome);
        Assert.Equal("Waived", waived.Value!.Status);
        Assert.Equal("Platform Admin", waived.Value.WaivedByName);
        Assert.Equal("Launch promotion", waived.Value.WaiverReason);

        var stored = await world.FeeAsync(fee.FeeId);
        Assert.Equal("Waived", stored.Status);
        Assert.Equal(world.SystemAdminId, stored.WaivedByUserID);
        Assert.NotNull(stored.WaivedAt);
        Assert.Equal(25m, stored.Amount);
    }

    [Fact]
    public async Task A_waived_fee_cannot_be_paid_or_waived_again_and_its_clinic_sees_it_as_waived()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        Assert.Equal(ClinicManagementOutcome.Ok,
            (await world.Fees().WaiveAsync(world.SystemAdminId, fee.FeeId, new WaivePlatformFeeRequest { Reason = "Goodwill" }, default)).Outcome);

        var again = await world.Fees().WaiveAsync(world.SystemAdminId, fee.FeeId, new WaivePlatformFeeRequest { Reason = "Twice" }, default);
        Assert.Equal(PlatformFeeService.Messages.AlreadyWaived, again.Message);
        var pay = await world.Payments().StartAttemptAsync(world.ManagerId, world.ClinicId, fee.FeeId, "Card", default);
        Assert.Equal(ClinicManagementOutcome.Conflict, pay.Outcome);
        Assert.Equal(ClinicFeePaymentService.Messages.Waived, pay.Message);

        var view = (await world.ClinicViewAsync()).Current!;
        Assert.Equal("Waived", view.DisplayStatus);
        Assert.False(view.CanPay);
        Assert.False(view.IsOverdue);
        Assert.Null(view.WaivedByName);
        Assert.Equal("Goodwill", (await world.FeeAsync(fee.FeeId)).WaiverReason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ok")]
    [InlineData("line\nbreak")]
    public async Task A_waiver_needs_a_plain_reason(string? reason)
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        var result = await world.Fees().WaiveAsync(world.SystemAdminId, fee.FeeId, new WaivePlatformFeeRequest { Reason = reason }, default);
        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey("reason"));
        Assert.Equal("Due", (await world.FeeAsync(fee.FeeId)).Status);
    }

    [Fact]
    public async Task Waiving_an_unknown_fee_answers_not_found()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var result = await world.Fees().WaiveAsync(world.SystemAdminId, Guid.NewGuid(), new WaivePlatformFeeRequest { Reason = "Goodwill" }, default);
        Assert.Equal(ClinicManagementOutcome.NotFound, result.Outcome);
    }

    // ---------- System Administrator overview (BR-094) ----------

    [Fact]
    public async Task The_overview_lists_every_clinic_with_clinic_period_and_status_filters()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        await world.PriceAsync(25m, December);
        world.At(2027, 1, 5);
        var all = (await world.Fees().ListAllAsync(world.SystemAdminId, null, null, null, default)).Value!;
        Assert.Equal(3, all.Clinics.Count);
        Assert.Equal(5, all.Fees.Count);
        Assert.Equal(2, all.OverdueCount);
        Assert.Equal(3, all.DueCount);

        var alphaDecember = all.Fees.Single(item => item.ClinicId == world.ClinicId && item.PeriodStart == December);
        await world.Fees().WaiveAsync(world.SystemAdminId, alphaDecember.FeeId, new WaivePlatformFeeRequest { Reason = "Goodwill" }, default);

        var byClinic = (await world.Fees().ListAllAsync(world.SystemAdminId, world.OtherClinicId, null, null, default)).Value!;
        Assert.All(byClinic.Fees, item => Assert.Equal("Beta Clinic", item.ClinicName));
        Assert.Equal(2, byClinic.Fees.Count);
        var byPeriod = (await world.Fees().ListAllAsync(world.SystemAdminId, null, "2027-01", null, default)).Value!;
        Assert.Equal(3, byPeriod.Fees.Count);
        var overdue = (await world.Fees().ListAllAsync(world.SystemAdminId, null, null, "overdue", default)).Value!;
        Assert.Equal(new[] { "Beta Clinic" }, overdue.Fees.Select(item => item.ClinicName));
        var waived = (await world.Fees().ListAllAsync(world.SystemAdminId, null, null, "Waived", default)).Value!;
        var item = Assert.Single(waived.Fees);
        Assert.Equal("Platform Admin", item.WaivedByName);
        Assert.Equal("Goodwill", item.WaiverReason);
        Assert.Equal(1, waived.WaivedCount);

        var invalid = await world.Fees().ListAllAsync(world.SystemAdminId, null, "Jan", "Late", default);
        Assert.Equal(ClinicManagementOutcome.Invalid, invalid.Outcome);
        Assert.True(invalid.Errors!.ContainsKey("period"));
        Assert.True(invalid.Errors.ContainsKey("status"));
    }

    // ---------- FR-070 payment history and receipts (BR-093) ----------

    [Fact]
    public async Task A_fee_payment_appears_in_the_clinic_payment_history_with_a_receipt()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync(25m);
        var attempt = await world.StartAsync(fee.FeeId);
        await world.SubmitAsync(attempt, SimulatedCheckoutAction.Pay);
        await world.VerifyAsync(attempt);

        var history = new PaymentHistoryService(world.Fx);
        var page = await history.ListAsync(world.ManagerId, 0, 20, default);
        Assert.Equal(PaymentHistoryOutcome.Ok, page.Outcome);
        var item = Assert.Single(page.Value!.Items, row => row.PaymentId == attempt.PaymentId);
        Assert.Equal("Clinic Platform Fee", item.PurposeLabel);
        Assert.True(item.ReceiptAvailable);
        Assert.Equal("December 2026", item.PlatformFee!.PeriodLabel);
        Assert.Equal("Paid", item.PlatformFee.FeeStatus);
        Assert.Null(item.Appointment);

        var detail = await history.GetAsync(world.ManagerId, attempt.PaymentId, default);
        Assert.Contains("clinic platform fee payment is complete", detail.Value!.Explanation, StringComparison.Ordinal);
        var receipt = await history.GetReceiptAsync(world.ManagerId, attempt.PaymentId, default);
        Assert.Equal(PaymentHistoryOutcome.Ok, receipt.Outcome);
        Assert.Equal(25m, receipt.Value!.Amount);
        Assert.Equal("Clinic Platform Fee", receipt.Value.PurposeLabel);
        Assert.Equal("Clinic Manager", receipt.Value.PaidBy);
        Assert.Equal("Alpha Clinic", receipt.Value.PlatformFee!.ClinicName);
        Assert.True(receipt.Value.IsTest);

        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetReceiptAsync(world.OtherManagerId, attempt.PaymentId, default)).Outcome);
        Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetReceiptAsync(world.Fx.UserId, attempt.PaymentId, default)).Outcome);
    }

    [Fact]
    public void Failed_fee_payments_are_explained_as_leaving_the_fee_due()
    {
        var payment = new Payment { Purpose = "ClinicPlatformFee", Status = "Failed", StatusReason = "Declined" };
        Assert.Contains("still due", PaymentHistoryService.ExplainPlatformFee(payment), StringComparison.Ordinal);
        payment.StatusReason = "Expired";
        Assert.Contains("still due", PaymentHistoryService.ExplainPlatformFee(payment), StringComparison.Ordinal);
        Assert.Equal("Clinic Platform Fee", PaymentHistoryService.PurposeLabelOf("ClinicPlatformFee"));
    }

    // ---------- HTTP endpoints ----------

    [Fact]
    public async Task Endpoints_require_sign_in_and_map_roles_ownership_and_conflicts()
    {
        var world = await PlatformClinicFeeWorld.CreateAsync();
        var fee = await world.DecemberFeeAsync();
        using var host = await PaymentEndpointHost.StartAsync(world.Fx);
        var client = host.GetTestClient();
        async Task<HttpResponseMessage> Send(HttpMethod method, string path, Guid? user, string? json = null) =>
            await client.SendAsync(PaymentEndpointHost.Request(method, path, user, json));

        var own = $"/api/clinic-admin/clinics/{world.ClinicId}/platform-fees";
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, own, null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, own, world.ManagerId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, own, world.OtherManagerId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own, world.Fx.UserId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own, world.Fx.DietitianId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own, world.SystemAdminId)).StatusCode);

        var start = await Send(HttpMethod.Post, $"{own}/{fee.FeeId}/payment-attempts", world.ManagerId, "{\"method\":\"Card\",\"amount\":1}");
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        using (var body = JsonDocument.Parse(await start.Content.ReadAsStringAsync()))
        {
            Assert.Equal(25m, body.RootElement.GetProperty("amount").GetDecimal());
        }

        Assert.Equal(HttpStatusCode.NotFound,
            (await Send(HttpMethod.Post, $"/api/clinic-admin/clinics/{world.OtherClinicId}/platform-fees/{fee.FeeId}/payment-attempts", world.OtherManagerId, "{\"method\":\"Card\"}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(HttpMethod.Post, $"/api/admin/platform-fees/{fee.FeeId}/waive", world.SystemAdminId, "{\"reason\":\"Goodwill\"}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send(HttpMethod.Post, $"/api/admin/platform-fees/{fee.FeeId}/waive", world.ManagerId, "{\"reason\":\"Goodwill\"}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/api/admin/platform-fees", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/admin/platform-fees?status=Due", world.SystemAdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, "/api/admin/platform-fees?period=2027", world.SystemAdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "/api/admin/platform-fees/schedule", world.ManagerId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/admin/platform-fees/schedule", world.SystemAdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await Send(HttpMethod.Post, "/api/admin/platform-fees/schedule", world.SystemAdminId, "{\"amount\":30,\"effectiveMonth\":\"2026-12\"}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(HttpMethod.Post, "/api/admin/platform-fees/schedule", world.SystemAdminId, "{\"amount\":0,\"effectiveMonth\":\"2027-01\"}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Send(HttpMethod.Post, "/api/admin/platform-fees/schedule", world.SystemAdminId, "{\"amount\":30,\"effectiveMonth\":\"2027-01\"}")).StatusCode);
    }

    [Fact]
    public void Clinic_administrator_routes_cannot_change_or_waive_a_fee()
    {
        var methods = typeof(SmartNutrition.Controllers.ClinicPlatformFeesController).GetMethods()
            .SelectMany(method => method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), false)
                .Cast<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>())
            .Select(attribute => attribute.Template ?? string.Empty)
            .ToList();
        Assert.DoesNotContain(methods, template => template.Contains("waive", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(methods, template => template.Contains("schedule", StringComparison.OrdinalIgnoreCase));
        Assert.All(methods, template => Assert.True(template.Length == 0 || template.StartsWith("{feeId:guid}/payment-attempts", StringComparison.Ordinal), template));
    }

    // ---------- helpers ----------

    /// <summary>
    /// A second Pending attempt created directly (as a lost duplicate or a provider-side mistake would be), with a
    /// real simulated checkout for <paramref name="amount"/>, paid on the simulator.
    /// </summary>
    private static async Task<Guid> StrayAttemptAsync(PlatformClinicFeeWorld world, Guid feeId, decimal amount)
    {
        var paymentId = Guid.NewGuid();
        var expires = world.Fx.Clock.GetUtcNow() + ClinicFeePaymentService.AttemptWindow;
        var checkout = await world.Fx.Provider.CreateCheckoutAsync(
            new ProviderCheckoutRequest(paymentId, amount, "USD", "Card", expires), default);
        await using (var db = world.Fx.Context())
        {
            db.Payments.Add(new Payment
            {
                PaymentID = paymentId,
                UserID = world.ManagerId,
                ClinicID = world.ClinicId,
                ClinicPlatformFeeID = feeId,
                Amount = amount,
                Currency = "USD",
                Method = "Card",
                Purpose = "ClinicPlatformFee",
                Provider = world.Fx.Provider.Name,
                ProviderReference = checkout.ProviderReference,
                Status = "Pending",
                AttemptExpiresAt = expires.UtcDateTime,
                CreatedAt = world.Fx.Clock.GetUtcNow().UtcDateTime,
            });
            await db.SaveChangesAsync();
        }

        var submission = world.Fx.Simulator.Submit(
            checkout.ProviderReference, DepositPaymentServiceTests.Fx.Token(checkout.CheckoutPath), SimulatedCheckoutAction.Pay);
        Assert.True(submission.Accepted, submission.RefusalCode);
        return paymentId;
    }
}
