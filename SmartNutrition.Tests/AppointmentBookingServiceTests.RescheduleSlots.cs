using Microsoft.EntityFrameworkCore;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-065 regression found during FR-073 phone testing: while rescheduling, the bookable list offered the
/// appointment's own time and type, which RescheduleAsync then refused with "Choose a different time or
/// appointment type." The list must not offer it; other times, and the same time with the other appointment
/// type, stay available.
/// </summary>
public sealed partial class AppointmentBookingServiceTests
{
    [Fact]
    public async Task Reschedule_list_does_not_offer_the_original_time_and_type_but_offers_other_times()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var originalWindow = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Either");
        var otherWindow = await fx.SeedAvailabilityAsync(start.AddHours(3), start.AddHours(4), "Online");
        var booked = await BookAndPayAsync(fx, originalWindow);   // Online
        var service = fx.CreateService();

        var sameType = await service.ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None, booked.AppointmentId);
        Assert.Equal(MealPlanOutcome.Success, sameType.Outcome);
        Assert.DoesNotContain(sameType.Value!.Items, item => item.AvailabilityId == originalWindow);
        Assert.Contains(sameType.Value.Items, item => item.AvailabilityId == otherWindow);

        // Every slot offered can actually be chosen: picking the offered time succeeds.
        var moved = await service.RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = otherWindow, Mode = "Online" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, moved.Outcome);
        Assert.Equal(start.AddHours(3), moved.Value!.StartsAt);
    }

    [Fact]
    public async Task Reschedule_list_still_offers_the_original_time_with_the_other_appointment_type()
    {
        var fx = await Fixture.CreateAsync();
        await fx.AttachClinicAsync("7 Reschedule Street");
        var start = Now.AddDays(2);
        var originalWindow = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Either");
        var booked = await BookAndPayAsync(fx, originalWindow);   // Online
        var service = fx.CreateService();

        var otherType = await service.ListBookableAsync(
            fx.UserId, fx.DietitianId, "InPerson", CancellationToken.None, booked.AppointmentId);
        Assert.Equal(MealPlanOutcome.Success, otherType.Outcome);
        Assert.Contains(otherType.Value!.Items, item => item.AvailabilityId == originalWindow);

        // RescheduleAsync is unchanged: the same time and type is still refused if sent directly...
        var same = await service.RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = originalWindow, Mode = "Online" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, same.Outcome);
        Assert.Equal("Choose a different time or appointment type.", same.Message);

        // ...and the same time with the other type is a real change that succeeds.
        var changed = await service.RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = originalWindow, Mode = "InPerson" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, changed.Outcome);
        Assert.Equal("InPerson", changed.Value!.Mode);
        Assert.Equal(booked.AppointmentId, changed.Value.RescheduledFromAppointmentId);

        // The replacement keeps the original's clinic, attribution, price and deposit.
        await using var db = fx.CreateContext();
        var original = await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == booked.AppointmentId);
        var replacement = await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == changed.Value.AppointmentId);
        Assert.Equal(original.ClinicID, replacement.ClinicID);
        Assert.Equal(original.ClinicAttribution, replacement.ClinicAttribution);
        Assert.Equal(original.ConsultationPriceSnapshot, replacement.ConsultationPriceSnapshot);
        Assert.Equal(original.ConsultationCurrency, replacement.ConsultationCurrency);
        Assert.Equal(original.RequiredDepositAmount, replacement.RequiredDepositAmount);
    }

    [Fact]
    public async Task Reschedule_filter_leaves_the_plain_booking_list_unchanged()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var bookedWindow = await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online");
        var freeWindow = await fx.SeedAvailabilityAsync(start.AddHours(2), start.AddHours(3), "Online");
        await BookAndPayAsync(fx, bookedWindow);

        // A new booking (no reschedule): the booked time is blocked as before, the free time is offered.
        var plain = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, plain.Outcome);
        Assert.DoesNotContain(plain.Value!.Items, item => item.AvailabilityId == bookedWindow);
        Assert.Contains(plain.Value.Items, item => item.AvailabilityId == freeWindow);
    }
}
