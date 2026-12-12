using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-065 Appointment Cancellation and Rescheduling. Approved rules:
/// 1 PendingDeposit cancellable before start; 2 Booked cancellable by the user up to 24h before start;
/// 3 user cancellation keeps the deposit (non-refundable); 4 dietitian cancels own Booked;
/// 5 dietitian cancellation records the deposit as Refunded (database record only);
/// 6 reschedule once; 7 deposit transfers, no second charge; 8 original price and currency kept.
/// In-memory provider: database triggers and the exclusion constraint are not exercised here.
/// </summary>
public sealed partial class AppointmentBookingServiceTests
{
    [Fact]
    public async Task Fr065_user_cancels_pending_deposit_and_slot_becomes_bookable_again()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(1);
        var availabilityId = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var created = await CreatePendingAsync(fx, availabilityId);
        Assert.True(created.CanCancel);
        Assert.False(created.CanReschedule);

        var cancelled = await fx.CreateService().CancelAsync(
            fx.UserId, created.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, cancelled.Outcome);
        Assert.Equal("Cancelled", cancelled.Value!.Status);
        Assert.False(cancelled.Value.CanCancel);
        Assert.Null(cancelled.Value.DepositOutcome);

        var bookable = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Contains(bookable.Value!.Items, item => item.AvailabilityId == availabilityId);
    }

    [Fact]
    public async Task Fr065_pending_deposit_cannot_be_cancelled_after_its_start()
    {
        var fx = await Fixture.CreateAsync();
        var appointmentId = await fx.SeedAppointmentAsync(
            Now.AddMinutes(-10), Now.AddMinutes(50), "PendingDeposit");

        var result = await fx.CreateService().CancelAsync(fx.UserId, appointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, result.Outcome);
        Assert.Equal("PendingDeposit", await StatusOfAsync(fx, appointmentId));
    }

    [Theory]
    [InlineData(25)]
    [InlineData(24)]
    public async Task Fr065_user_cancels_booked_at_least_24h_before_and_deposit_is_retained(int hoursAhead)
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddHours(hoursAhead);
        var availabilityId = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, availabilityId);
        Assert.True(booked.CanCancel);
        Assert.Equal(start.AddHours(-24), booked.CancellationCutoffAt);

        var cancelled = await fx.CreateService().CancelAsync(
            fx.UserId, booked.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, cancelled.Outcome);
        Assert.Equal("Cancelled", cancelled.Value!.Status);
        Assert.Equal("Succeeded", cancelled.Value.PaymentStatus);
        Assert.Equal("Retained", cancelled.Value.DepositOutcome);

        var payments = await DepositsAsync(fx);
        var payment = Assert.Single(payments);
        Assert.Equal("Succeeded", payment.Status);
        Assert.Equal(booked.AppointmentId, payment.AppointmentID);

        var bookable = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Contains(bookable.Value!.Items, item => item.AvailabilityId == availabilityId);
    }

    [Fact]
    public async Task Fr065_user_cannot_cancel_booked_inside_24h_or_after_start()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddHours(23);
        var availabilityId = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, availabilityId);
        Assert.False(booked.CanCancel);

        var inside = await fx.CreateService().CancelAsync(
            fx.UserId, booked.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, inside.Outcome);
        Assert.Contains("24 hours", inside.Message);

        var afterStart = await fx.CreateService(Now.AddHours(23.5)).CancelAsync(
            fx.UserId, booked.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, afterStart.Outcome);

        Assert.Equal("Booked", await StatusOfAsync(fx, booked.AppointmentId));
        Assert.Equal("Succeeded", Assert.Single(await DepositsAsync(fx)).Status);
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    [InlineData("Rescheduled")]
    public async Task Fr065_completed_cancelled_and_rescheduled_appointments_are_rejected(string status)
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(3);
        var appointmentId = await fx.SeedAppointmentAsync(start, start.AddHours(1), status);
        var windowId = await fx.SeedAvailabilityAsync(Now.AddDays(4), Now.AddDays(4).AddHours(1), "Online");

        var userCancel = await fx.CreateService().CancelAsync(fx.UserId, appointmentId, CancellationToken.None);
        var dietitianCancel = await fx.CreateService().CancelForDietitianAsync(
            fx.DietitianId, appointmentId, CancellationToken.None);
        var reschedule = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            appointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = windowId },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Conflict, userCancel.Outcome);
        Assert.Equal(MealPlanOutcome.Conflict, dietitianCancel.Outcome);
        Assert.Equal(MealPlanOutcome.Conflict, reschedule.Outcome);
        Assert.Equal(status, await StatusOfAsync(fx, appointmentId));

        var detail = await fx.CreateService().GetMineAsync(fx.UserId, appointmentId, CancellationToken.None);
        Assert.False(detail.Value!.CanCancel);
        Assert.False(detail.Value.CanReschedule);
    }

    [Fact]
    public async Task Fr065_ownership_and_roles_are_enforced_for_cancel_and_reschedule()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var availabilityId = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, availabilityId);
        var windowId = await fx.SeedAvailabilityAsync(Now.AddDays(5), Now.AddDays(5).AddHours(1), "Online");
        var reschedule = new RescheduleAppointmentRequest { AvailabilityId = windowId };

        var otherUser = Guid.NewGuid();
        await fx.SeedRegularUserAsync(otherUser, "Other Regular");
        var otherDietitian = Guid.NewGuid();
        await fx.SeedDietitianAsync(otherDietitian, "Other Dietitian");
        var service = fx.CreateService();

        Assert.Equal(MealPlanOutcome.NotFound,
            (await service.CancelAsync(otherUser, booked.AppointmentId, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.NotFound,
            (await service.RescheduleAsync(otherUser, booked.AppointmentId, reschedule, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.NotRegularUser,
            (await service.CancelAsync(fx.DietitianId, booked.AppointmentId, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.NotRegularUser,
            (await service.RescheduleAsync(fx.DietitianId, booked.AppointmentId, reschedule, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.NotDietitian,
            (await service.CancelForDietitianAsync(fx.UserId, booked.AppointmentId, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.NotFound,
            (await service.CancelForDietitianAsync(otherDietitian, booked.AppointmentId, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.NotFound,
            (await service.CancelAsync(fx.UserId, Guid.NewGuid(), CancellationToken.None)).Outcome);

        Assert.Equal("Booked", await StatusOfAsync(fx, booked.AppointmentId));
        Assert.Equal("Succeeded", Assert.Single(await DepositsAsync(fx)).Status);
    }

    [Fact]
    public async Task Fr065_dietitian_cancels_own_booked_and_deposit_is_recorded_refunded()
    {
        var fx = await Fixture.CreateAsync();
        // Inside the user's 24h window: the dietitian rule has no cutoff, only "not started".
        var start = Now.AddHours(3);
        var availabilityId = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, availabilityId);

        var dietitianView = await fx.CreateService().GetForDietitianAsync(
            fx.DietitianId, booked.AppointmentId, CancellationToken.None);
        Assert.True(dietitianView.Value!.CanCancel);
        Assert.False(dietitianView.Value.CanReschedule);
        Assert.Null(dietitianView.Value.CancellationCutoffAt);

        var cancelled = await fx.CreateService().CancelForDietitianAsync(
            fx.DietitianId, booked.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, cancelled.Outcome);
        Assert.Equal("Cancelled", cancelled.Value!.Status);
        // Dietitian contract: appointment-level outcome only, never the payment record.
        Assert.Equal("RefundRecorded", cancelled.Value.DepositOutcome);
        AssertNoPaymentData(cancelled.Value);

        var payment = Assert.Single(await DepositsAsync(fx));
        Assert.Equal("Refunded", payment.Status);

        var dietitianDetail = await fx.CreateService().GetForDietitianAsync(
            fx.DietitianId, booked.AppointmentId, CancellationToken.None);
        Assert.Equal("RefundRecorded", dietitianDetail.Value!.DepositOutcome);
        AssertNoPaymentData(dietitianDetail.Value);
        var dietitianList = await fx.CreateService().ListForDietitianAsync(
            fx.DietitianId, CancellationToken.None);
        var listed = Assert.Single(dietitianList.Value!.Items, item => item.AppointmentId == booked.AppointmentId);
        Assert.Equal("RefundRecorded", listed.DepositOutcome);
        AssertNoPaymentData(listed);

        // Client contract unchanged: own payment status plus the same outcome.
        var userView = await fx.CreateService().GetMineAsync(
            fx.UserId, booked.AppointmentId, CancellationToken.None);
        Assert.Equal("Cancelled", userView.Value!.Status);
        Assert.Equal("Refunded", userView.Value.PaymentStatus);
        Assert.Equal(payment.PaymentID, userView.Value.PaymentId);
        Assert.Equal("RefundRecorded", userView.Value.DepositOutcome);

        var again = await fx.CreateService().CancelForDietitianAsync(
            fx.DietitianId, booked.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, again.Outcome);
        Assert.Equal("Refunded", Assert.Single(await DepositsAsync(fx)).Status);
    }

    [Fact]
    public async Task Fr065_dietitian_cannot_cancel_pending_deposit_or_started_appointments()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(1);
        var availabilityId = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var pending = await CreatePendingAsync(fx, availabilityId);

        var pendingResult = await fx.CreateService().CancelForDietitianAsync(
            fx.DietitianId, pending.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, pendingResult.Outcome);

        var started = await fx.SeedAppointmentAsync(Now.AddMinutes(-5), Now.AddMinutes(55), "Booked");
        var startedResult = await fx.CreateService().CancelForDietitianAsync(
            fx.DietitianId, started, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, startedResult.Outcome);
        Assert.Equal("Booked", await StatusOfAsync(fx, started));
    }

    [Fact]
    public async Task Fr065_cancel_and_reschedule_without_trusted_connection_are_blocked_safely()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var availabilityId = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, availabilityId);
        var windowId = await fx.SeedAvailabilityAsync(Now.AddDays(5), Now.AddDays(5).AddHours(1), "Online");
        fx.TrustedConfigured = false;

        var dietitian = await fx.CreateService().CancelForDietitianAsync(
            fx.DietitianId, booked.AppointmentId, CancellationToken.None);
        var reschedule = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = windowId },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Blocked, dietitian.Outcome);
        Assert.Equal(MealPlanOutcome.Blocked, reschedule.Outcome);
        Assert.Equal("Booked", await StatusOfAsync(fx, booked.AppointmentId));
        Assert.Equal("Succeeded", Assert.Single(await DepositsAsync(fx)).Status);
    }

    [Fact]
    public async Task Fr065_reschedule_links_replacement_transfers_deposit_and_keeps_original_price()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var originalWindow = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var newStart = Now.AddDays(4);
        var newWindow = await fx.SeedAvailabilityAsync(newStart, newStart.AddHours(1), "Either");
        var booked = await BookAndPayAsync(fx, originalWindow);
        Assert.True(booked.CanReschedule);

        // FR-067 interaction: a later price change must not reach the replacement.
        await fx.SetPriceAsync(80m, "EUR");

        var result = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = newWindow, Mode = "InPerson" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var replacement = result.Value!;
        Assert.NotEqual(booked.AppointmentId, replacement.AppointmentId);
        Assert.Equal("Booked", replacement.Status);
        Assert.Equal("InPerson", replacement.Mode);
        Assert.Equal(newStart, replacement.StartsAt);
        Assert.Equal(booked.AppointmentId, replacement.RescheduledFromAppointmentId);
        Assert.Equal(55m, replacement.ConsultationPriceSnapshot);
        Assert.Equal("USD", replacement.ConsultationCurrency);
        Assert.Equal(27.50m, replacement.RequiredDepositAmount);
        Assert.Equal("Succeeded", replacement.PaymentStatus);
        Assert.Equal("TransferredFromOriginal", replacement.DepositOutcome);
        Assert.False(replacement.CanReschedule);
        Assert.True(replacement.CanCancel);

        var original = await fx.CreateService().GetMineAsync(
            fx.UserId, booked.AppointmentId, CancellationToken.None);
        Assert.Equal("Rescheduled", original.Value!.Status);
        Assert.Equal(replacement.AppointmentId, original.Value.RescheduledToAppointmentId);
        Assert.Equal("TransferredToReplacement", original.Value.DepositOutcome);
        Assert.Null(original.Value.PaymentId);
        Assert.False(original.Value.CanCancel);
        Assert.False(original.Value.CanReschedule);

        // Exactly one deposit, unchanged amount, now attached to the replacement.
        var payment = Assert.Single(await DepositsAsync(fx));
        Assert.Equal(replacement.AppointmentId, payment.AppointmentID);
        Assert.Equal("Succeeded", payment.Status);
        Assert.Equal(27.50m, payment.Amount);
        Assert.Equal(booked.PaymentId, payment.PaymentID);

        // The original slot is free again; the new one is occupied.
        var bookable = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Contains(bookable.Value!.Items, item => item.AvailabilityId == originalWindow);
        Assert.DoesNotContain(bookable.Value.Items, item => item.AvailabilityId == newWindow);

        // The dietitian sees both rows and the link.
        var inbox = await fx.CreateService().ListForDietitianAsync(fx.DietitianId, CancellationToken.None);
        Assert.Contains(inbox.Value!.Items, item =>
            item.AppointmentId == booked.AppointmentId && item.Status == "Rescheduled");
        Assert.Contains(inbox.Value.Items, item =>
            item.AppointmentId == replacement.AppointmentId
            && item.RescheduledFromAppointmentId == booked.AppointmentId);
    }

    [Fact]
    public async Task Fr065_reschedule_into_window_overlapping_the_original_is_allowed()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var originalWindow = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var overlapping = await fx.SeedAvailabilityAsync(
            start.AddMinutes(30), start.AddMinutes(90), "Online");
        var booked = await BookAndPayAsync(fx, originalWindow);

        var list = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None, booked.AppointmentId);
        Assert.Contains(list.Value!.Items, item => item.AvailabilityId == overlapping);
        var plain = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.DoesNotContain(plain.Value!.Items, item => item.AvailabilityId == overlapping);

        var result = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = overlapping },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal(start.AddMinutes(30), result.Value!.StartsAt);
    }

    [Fact]
    public async Task Fr065_reschedule_rejects_unavailable_past_occupied_and_invalid_slots()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var originalWindow = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, originalWindow);

        var removed = await fx.SeedAvailabilityAsync(
            Now.AddDays(3), Now.AddDays(3).AddHours(1), "Online", status: "Removed");
        var past = await fx.SeedAvailabilityAsync(Now.AddDays(-1), Now.AddDays(-1).AddHours(1), "Online");
        var inPersonOnly = await fx.SeedAvailabilityAsync(Now.AddDays(4), Now.AddDays(4).AddHours(1), "InPerson");
        var occupiedStart = Now.AddDays(5);
        var occupied = await fx.SeedAvailabilityAsync(occupiedStart, occupiedStart.AddHours(1), "Online");
        var otherUser = Guid.NewGuid();
        await fx.SeedRegularUserAsync(otherUser, "Other Regular");
        var otherBooking = await fx.CreateService().CreateAsync(
            otherUser,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = occupied,
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, otherBooking.Outcome);

        var otherDietitian = Guid.NewGuid();
        await fx.SeedDietitianAsync(otherDietitian, "Other Dietitian");
        var foreignWindow = Guid.NewGuid();
        await using (var db = fx.CreateContext())
        {
            db.DietitianAvailability.Add(new DietitianAvailability
            {
                AvailabilityID = foreignWindow,
                DietitianID = otherDietitian,
                StartsAt = Now.AddDays(6).UtcDateTime,
                EndsAt = Now.AddDays(6).AddHours(1).UtcDateTime,
                Mode = "Online",
                Status = "Open",
            });
            await db.SaveChangesAsync();
        }

        async Task<MealPlanOutcome> Try(Guid availabilityId, string? mode = null) =>
            (await fx.CreateService().RescheduleAsync(
                fx.UserId,
                booked.AppointmentId,
                new RescheduleAppointmentRequest { AvailabilityId = availabilityId, Mode = mode },
                CancellationToken.None)).Outcome;

        Assert.Equal(MealPlanOutcome.NotFound, await Try(removed));
        Assert.Equal(MealPlanOutcome.NotFound, await Try(foreignWindow));
        Assert.Equal(MealPlanOutcome.NotFound, await Try(Guid.NewGuid()));
        Assert.Equal(MealPlanOutcome.InvalidRequest, await Try(Guid.Empty));
        Assert.Equal(MealPlanOutcome.InvalidRequest, await Try(past));
        Assert.Equal(MealPlanOutcome.InvalidRequest, await Try(inPersonOnly)); // keeps Online by default
        Assert.Equal(MealPlanOutcome.InvalidRequest, await Try(originalWindow)); // same time and type
        Assert.Equal(MealPlanOutcome.InvalidRequest, await Try(occupied, "Video"));
        Assert.Equal(MealPlanOutcome.Conflict, await Try(occupied));

        await fx.SetOffersAsync(offersOnline: true, offersInPerson: false);
        Assert.Equal(MealPlanOutcome.InvalidRequest, await Try(inPersonOnly, "InPerson"));

        // Nothing changed after any rejection.
        Assert.Equal("Booked", await StatusOfAsync(fx, booked.AppointmentId));
        var deposits = await DepositsAsync(fx);
        var deposit = Assert.Single(deposits);
        Assert.Equal(booked.AppointmentId, deposit.AppointmentID);
        await using var check = fx.CreateContext();
        Assert.False(await check.Appointments.AnyAsync(item => item.RescheduledFromAppointmentID != null));
    }

    [Fact]
    public async Task Fr065_pending_deposit_and_started_bookings_cannot_be_rescheduled()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(1);
        var availabilityId = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var windowId = await fx.SeedAvailabilityAsync(Now.AddDays(3), Now.AddDays(3).AddHours(1), "Online");
        var pending = await CreatePendingAsync(fx, availabilityId);

        var pendingResult = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            pending.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = windowId },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, pendingResult.Outcome);

        var startedId = await fx.SeedAppointmentAsync(Now.AddMinutes(-5), Now.AddMinutes(55), "Booked");
        var startedResult = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            startedId,
            new RescheduleAppointmentRequest { AvailabilityId = windowId },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, startedResult.Outcome);
    }

    [Fact]
    public async Task Fr065_booked_without_settled_deposit_is_not_rescheduled()
    {
        var fx = await Fixture.CreateAsync();
        var appointmentId = await fx.SeedAppointmentAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Booked");
        var windowId = await fx.SeedAvailabilityAsync(Now.AddDays(3), Now.AddDays(3).AddHours(1), "Online");

        var result = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            appointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = windowId },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, result.Outcome);
        Assert.Equal("Booked", await StatusOfAsync(fx, appointmentId));
    }

    [Fact]
    public async Task Fr065_a_booking_can_be_rescheduled_only_once()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var originalWindow = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var second = await fx.SeedAvailabilityAsync(Now.AddDays(3), Now.AddDays(3).AddHours(1), "Online");
        var third = await fx.SeedAvailabilityAsync(Now.AddDays(4), Now.AddDays(4).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, originalWindow);

        var first = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = second },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, first.Outcome);

        var replacementAgain = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            first.Value!.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = third },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, replacementAgain.Outcome);
        Assert.Contains("only once", replacementAgain.Message);

        var originalAgain = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = third },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, originalAgain.Outcome);

        await using var db = fx.CreateContext();
        Assert.Equal(2, await db.Appointments.CountAsync());
        Assert.Single(await DepositsAsync(fx));
    }

    [Fact]
    public async Task Fr065_duplicate_reschedule_request_returns_same_replacement_without_second_transfer()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var originalWindow = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var target = await fx.SeedAvailabilityAsync(Now.AddDays(3), Now.AddDays(3).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, originalWindow);
        var request = new RescheduleAppointmentRequest { AvailabilityId = target };

        var first = await fx.CreateService().RescheduleAsync(
            fx.UserId, booked.AppointmentId, request, CancellationToken.None);
        var repeat = await fx.CreateService().RescheduleAsync(
            fx.UserId, booked.AppointmentId, request, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, first.Outcome);
        Assert.Equal(MealPlanOutcome.Success, repeat.Outcome);
        Assert.Equal(first.Value!.AppointmentId, repeat.Value!.AppointmentId);

        await using var db = fx.CreateContext();
        Assert.Equal(2, await db.Appointments.CountAsync());
        var deposit = Assert.Single(await DepositsAsync(fx));
        Assert.Equal(first.Value.AppointmentId, deposit.AppointmentID);
    }

    [Fact]
    public async Task Fr065_competing_changes_on_the_same_booking_apply_only_once()
    {
        // Concurrent-style (sequential) checks: the second of two competing requests sees the
        // first one's result. The PostgreSQL path also guards the status change with a
        // conditional UPDATE, which the in-memory provider cannot exercise.
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(3);
        var originalWindow = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var target = await fx.SeedAvailabilityAsync(Now.AddDays(4), Now.AddDays(4).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, originalWindow);

        var userCancel = await fx.CreateService().CancelAsync(
            fx.UserId, booked.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, userCancel.Outcome);

        var dietitianCancel = await fx.CreateService().CancelForDietitianAsync(
            fx.DietitianId, booked.AppointmentId, CancellationToken.None);
        var reschedule = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = target },
            CancellationToken.None);
        var cancelAgain = await fx.CreateService().CancelAsync(
            fx.UserId, booked.AppointmentId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Conflict, dietitianCancel.Outcome);
        Assert.Equal(MealPlanOutcome.Conflict, reschedule.Outcome);
        Assert.Equal(MealPlanOutcome.Conflict, cancelAgain.Outcome);

        // User cancellation kept the deposit; the later dietitian request did not mark a refund.
        var deposit = Assert.Single(await DepositsAsync(fx));
        Assert.Equal("Succeeded", deposit.Status);
        Assert.Equal(booked.AppointmentId, deposit.AppointmentID);
    }

    [Fact]
    public async Task Fr065_dietitian_cancels_replacement_and_transferred_deposit_is_recorded_refunded()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var originalWindow = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var target = await fx.SeedAvailabilityAsync(Now.AddDays(3), Now.AddDays(3).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, originalWindow);
        var moved = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = target },
            CancellationToken.None);

        var cancelled = await fx.CreateService().CancelForDietitianAsync(
            fx.DietitianId, moved.Value!.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, cancelled.Outcome);
        Assert.Equal("RefundRecorded", cancelled.Value!.DepositOutcome);
        var deposit = Assert.Single(await DepositsAsync(fx));
        Assert.Equal("Refunded", deposit.Status);
        Assert.Equal(moved.Value.AppointmentId, deposit.AppointmentID);
        Assert.Equal("Rescheduled", await StatusOfAsync(fx, booked.AppointmentId));
    }

    [Fact]
    public async Task Fr065_dietitian_views_never_carry_payment_data_but_show_deposit_outcomes()
    {
        var fx = await Fixture.CreateAsync();
        var first = Now.AddDays(2);
        var second = Now.AddDays(3);
        var target = Now.AddDays(4);
        var retainedId = (await BookAndPayAsync(
            fx, await fx.SeedAvailabilityAsync(first, first.AddHours(1), "Online"))).AppointmentId;
        var movedFrom = (await BookAndPayAsync(
            fx, await fx.SeedAvailabilityAsync(second, second.AddHours(1), "Online"))).AppointmentId;
        var targetWindow = await fx.SeedAvailabilityAsync(target, target.AddHours(1), "Online");

        Assert.Equal(MealPlanOutcome.Success,
            (await fx.CreateService().CancelAsync(fx.UserId, retainedId, CancellationToken.None)).Outcome);
        var moved = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            movedFrom,
            new RescheduleAppointmentRequest { AvailabilityId = targetWindow },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, moved.Outcome);

        var inbox = await fx.CreateService().ListForDietitianAsync(fx.DietitianId, CancellationToken.None);
        Assert.All(inbox.Value!.Items, AssertNoPaymentData);
        Assert.Equal("Retained",
            inbox.Value.Items.Single(item => item.AppointmentId == retainedId).DepositOutcome);
        Assert.Equal("TransferredToReplacement",
            inbox.Value.Items.Single(item => item.AppointmentId == movedFrom).DepositOutcome);
        Assert.Equal("TransferredFromOriginal",
            inbox.Value.Items.Single(item => item.AppointmentId == moved.Value!.AppointmentId).DepositOutcome);

        // Booked appointments without a change carry no outcome and no payment data.
        var booked = await BookAndPayAsync(
            fx, await fx.SeedAvailabilityAsync(Now.AddDays(6), Now.AddDays(6).AddHours(1), "Online"));
        var detail = await fx.CreateService().GetForDietitianAsync(
            fx.DietitianId, booked.AppointmentId, CancellationToken.None);
        Assert.Null(detail.Value!.DepositOutcome);
        AssertNoPaymentData(detail.Value);
    }

    private static void AssertNoPaymentData(AppointmentBookingResponse response)
    {
        Assert.Null(response.PaymentId);
        Assert.Null(response.PaymentStatus);
        Assert.Null(response.PaymentMethod);
        Assert.False(response.IsolatedTestDeposit);
    }

    private static async Task<AppointmentBookingResponse> CreatePendingAsync(Fixture fx, Guid availabilityId)
    {
        var created = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, created.Outcome);
        return created.Value!;
    }

    private static async Task<AppointmentBookingResponse> BookAndPayAsync(Fixture fx, Guid availabilityId)
    {
        var created = await CreatePendingAsync(fx, availabilityId);
        var paid = await fx.CreateService().PayDepositAsync(
            fx.UserId,
            created.AppointmentId,
            new PayAppointmentDepositRequest { Method = "Card", IsolatedTestSettle = true },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, paid.Outcome);
        Assert.Equal("Booked", paid.Value!.Status);
        return paid.Value;
    }

    private static async Task<string> StatusOfAsync(Fixture fx, Guid appointmentId)
    {
        await using var db = fx.CreateContext();
        return (await db.Appointments.AsNoTracking().FirstAsync(item => item.AppointmentID == appointmentId)).Status;
    }

    private static async Task<List<Payment>> DepositsAsync(Fixture fx)
    {
        await using var db = fx.CreateContext();
        return await db.Payments.AsNoTracking()
            .Where(item => item.Purpose == "AppointmentDeposit")
            .ToListAsync();
    }
}
