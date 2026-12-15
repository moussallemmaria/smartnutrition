using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-073 appointment clinic ownership in the booking flows. In production the database trigger
/// appointments_clinic_ownership sets ClinicID and ClinicAttribution on insert and keeps them immutable;
/// the service mirrors those values so the in-memory provider used here behaves the same way. The trigger
/// itself is covered by the script tests (ClinicOwnershipSchemaTests) and, after approval, by the
/// rolled-back database verification.
/// </summary>
public sealed partial class AppointmentBookingServiceTests
{
    [Fact]
    public async Task Fr073_a_booking_with_a_clinic_dietitian_records_that_clinic()
    {
        var fx = await Fixture.CreateAsync();
        await fx.AttachClinicAsync("Hamra");
        var clinicId = await ClinicOfAsync(fx);
        var window = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");

        var created = await CreatePendingAsync(fx, window);

        var stored = await AppointmentAsync(fx, created.AppointmentId);
        Assert.Equal(clinicId, stored.ClinicID);
        Assert.Equal("Booking", stored.ClinicAttribution);
        // FR-063/FR-068 behaviour is unchanged.
        Assert.Equal("PendingDeposit", stored.Status);
        Assert.Equal(55m, stored.ConsultationPriceSnapshot);
        Assert.Equal(27.50m, stored.RequiredDepositAmount);
    }

    [Fact]
    public async Task Fr073_a_booking_with_an_independent_dietitian_has_no_clinic()
    {
        var fx = await Fixture.CreateAsync();
        var window = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");

        var created = await CreatePendingAsync(fx, window);

        var stored = await AppointmentAsync(fx, created.AppointmentId);
        Assert.Null(stored.ClinicID);
        Assert.Equal("Independent", stored.ClinicAttribution);
    }

    [Fact]
    public async Task Fr073_an_idempotent_replay_returns_the_same_appointment_and_ownership()
    {
        var fx = await Fixture.CreateAsync();
        await fx.AttachClinicAsync("Hamra");
        var window = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var request = new CreateAppointmentBookingRequest
        {
            DietitianId = fx.DietitianId,
            AvailabilityId = window,
            Mode = "Online",
            IdempotencyKey = "fr073-replay",
        };

        var first = await fx.CreateService().CreateAsync(fx.UserId, request, CancellationToken.None);
        var second = await fx.CreateService().CreateAsync(fx.UserId, request, CancellationToken.None);

        Assert.Equal(first.Value!.AppointmentId, second.Value!.AppointmentId);
        await using var db = fx.CreateContext();
        var stored = Assert.Single(await db.Appointments.AsNoTracking().ToListAsync());
        Assert.Equal("Booking", stored.ClinicAttribution);
    }

    [Fact]
    public async Task Fr073_a_replacement_keeps_the_original_clinic_after_the_dietitian_moves()
    {
        var fx = await Fixture.CreateAsync();
        await fx.AttachClinicAsync("Hamra");
        var originalClinic = await ClinicOfAsync(fx);
        var firstWindow = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var newWindow = await fx.SeedAvailabilityAsync(Now.AddDays(4), Now.AddDays(4).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, firstWindow);

        // The dietitian has since joined another clinic: the replacement still belongs to the original one.
        await fx.AttachClinicAsync("Verdun");
        Assert.NotEqual(originalClinic, await ClinicOfAsync(fx));

        var result = await fx.CreateService().RescheduleAsync(
            fx.UserId, booked.AppointmentId, new RescheduleAppointmentRequest { AvailabilityId = newWindow }, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var replacement = await AppointmentAsync(fx, result.Value!.AppointmentId);
        Assert.Equal(originalClinic, replacement.ClinicID);
        Assert.Equal("Booking", replacement.ClinicAttribution);
        var original = await AppointmentAsync(fx, booked.AppointmentId);
        Assert.Equal((originalClinic, "Booking", "Rescheduled"), (original.ClinicID, original.ClinicAttribution, original.Status));
    }

    [Fact]
    public async Task Fr073_a_replacement_of_an_unresolved_appointment_stays_unresolved()
    {
        var fx = await Fixture.CreateAsync();
        var firstWindow = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var newWindow = await fx.SeedAvailabilityAsync(Now.AddDays(4), Now.AddDays(4).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, firstWindow);
        // Booked before ownership was recorded: no clinic, Unresolved. The dietitian is in a clinic now.
        await using (var db = fx.CreateContext())
        {
            var row = await db.Appointments.SingleAsync(item => item.AppointmentID == booked.AppointmentId);
            row.ClinicID = null;
            row.ClinicAttribution = "Unresolved";
            await db.SaveChangesAsync();
        }

        await fx.AttachClinicAsync("Hamra");

        var result = await fx.CreateService().RescheduleAsync(
            fx.UserId, booked.AppointmentId, new RescheduleAppointmentRequest { AvailabilityId = newWindow }, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var replacement = await AppointmentAsync(fx, result.Value!.AppointmentId);
        Assert.Null(replacement.ClinicID);
        Assert.Equal("Unresolved", replacement.ClinicAttribution);
    }

    [Fact]
    public async Task Fr073_reschedule_refuses_a_removed_window_and_keeps_the_booking()
    {
        var fx = await Fixture.CreateAsync();
        var firstWindow = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var newWindow = await fx.SeedAvailabilityAsync(Now.AddDays(4), Now.AddDays(4).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, firstWindow);
        await using (var db = fx.CreateContext())
        {
            (await db.DietitianAvailability.SingleAsync(item => item.AvailabilityID == newWindow)).Status = "Removed";
            await db.SaveChangesAsync();
        }

        var result = await fx.CreateService().RescheduleAsync(
            fx.UserId, booked.AppointmentId, new RescheduleAppointmentRequest { AvailabilityId = newWindow }, CancellationToken.None);

        // Refused by the window lookup before the transaction. A removal racing with the transaction is caught by
        // the re-check under the per-dietitian lock (Conflict), which needs a real database to reproduce.
        Assert.Equal(MealPlanOutcome.NotFound, result.Outcome);
        Assert.Equal("Booked", await StatusOfAsync(fx, booked.AppointmentId));
    }

    [Fact]
    public async Task Fr073_D1_another_user_cannot_reschedule_and_no_replacement_is_created()
    {
        var fx = await Fixture.CreateAsync();
        await fx.AttachClinicAsync("Hamra");
        var clinicId = await ClinicOfAsync(fx);
        var firstWindow = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var newWindow = await fx.SeedAvailabilityAsync(Now.AddDays(4), Now.AddDays(4).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, firstWindow);
        var attacker = Guid.NewGuid();
        await fx.SeedRegularUserAsync(attacker, "Other User");

        var result = await fx.CreateService().RescheduleAsync(
            attacker, booked.AppointmentId, new RescheduleAppointmentRequest { AvailabilityId = newWindow }, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.NotFound, result.Outcome);
        await using var db = fx.CreateContext();
        Assert.False(await db.Appointments.AsNoTracking().AnyAsync(item => item.RescheduledFromAppointmentID == booked.AppointmentId));
        Assert.False(await db.Appointments.AsNoTracking().AnyAsync(item => item.UserID == attacker));
        var original = await AppointmentAsync(fx, booked.AppointmentId);
        Assert.Equal((fx.UserId, clinicId, "Booking", "Booked"), (original.UserID, original.ClinicID, original.ClinicAttribution, original.Status));
    }

    [Fact]
    public async Task Fr073_D1_a_window_of_another_clinics_dietitian_cannot_carry_the_original_clinic()
    {
        var fx = await Fixture.CreateAsync();
        await fx.AttachClinicAsync("Hamra");
        var clinicId = await ClinicOfAsync(fx);
        var firstWindow = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, firstWindow);

        // A dietitian of a different clinic, with an open window of their own.
        var otherDietitian = Guid.NewGuid();
        await fx.SeedDietitianAsync(otherDietitian, "Other Dietitian");
        var foreignWindow = Guid.NewGuid();
        await using (var db = fx.CreateContext())
        {
            var otherClinic = Guid.NewGuid();
            db.Clinics.Add(new Clinic { ClinicID = otherClinic, ClinicName = "Other Clinic", Address = "Verdun", ManagerUserID = otherDietitian });
            (await db.Dietitians.SingleAsync(item => item.DietitianID == otherDietitian)).ClinicID = otherClinic;
            db.DietitianAvailability.Add(new DietitianAvailability
            {
                AvailabilityID = foreignWindow,
                DietitianID = otherDietitian,
                StartsAt = Now.AddDays(4).UtcDateTime,
                EndsAt = Now.AddDays(4).AddHours(1).UtcDateTime,
                Mode = "Online",
                Status = "Open",
            });
            await db.SaveChangesAsync();
        }

        var result = await fx.CreateService().RescheduleAsync(
            fx.UserId, booked.AppointmentId, new RescheduleAppointmentRequest { AvailabilityId = foreignWindow }, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.NotFound, result.Outcome);
        await using var check = fx.CreateContext();
        Assert.False(await check.Appointments.AsNoTracking().AnyAsync(item => item.RescheduledFromAppointmentID == booked.AppointmentId));
        Assert.False(await check.Appointments.AsNoTracking().AnyAsync(item => item.DietitianID == otherDietitian));
        var original = await AppointmentAsync(fx, booked.AppointmentId);
        Assert.Equal((clinicId, "Booking", "Booked"), (original.ClinicID, original.ClinicAttribution, original.Status));
    }

    private static async Task<Appointment> AppointmentAsync(Fixture fx, Guid appointmentId)
    {
        await using var db = fx.CreateContext();
        return await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == appointmentId);
    }

    private static async Task<Guid?> ClinicOfAsync(Fixture fx)
    {
        await using var db = fx.CreateContext();
        return (await db.Dietitians.AsNoTracking().SingleAsync(item => item.DietitianID == fx.DietitianId)).ClinicID;
    }
}
