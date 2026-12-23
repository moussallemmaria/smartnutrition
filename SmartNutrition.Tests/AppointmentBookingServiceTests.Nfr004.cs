using SmartNutrition.Data;
using SmartNutrition.Planning;
using Xunit;

namespace SmartNutrition.Tests;

// NFR-004 (2026-12-23): role coverage for the dietitian appointment endpoints (list, detail, cancel), which
// previously had role tests for cancel only. Reuses the FR-065/FR-067 fixture, BookAndPayAsync and SeedAccountAsync.
public sealed partial class AppointmentBookingServiceTests
{
    [Theory]
    [InlineData(DomainRules.Roles.User)]
    [InlineData(DomainRules.Roles.ClinicAdmin)]
    [InlineData(DomainRules.Roles.Admin)]
    public async Task Nfr004_only_dietitians_reach_the_dietitian_appointment_endpoints(string role)
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var booked = await BookAndPayAsync(fx, await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online"));
        var caller = await SeedAccountAsync(fx, role);
        var service = fx.CreateService();

        Assert.Equal(MealPlanOutcome.NotDietitian,
            (await service.ListForDietitianAsync(caller, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.NotDietitian,
            (await service.GetForDietitianAsync(caller, booked.AppointmentId, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.NotDietitian,
            (await service.CancelForDietitianAsync(caller, booked.AppointmentId, CancellationToken.None)).Outcome);
        Assert.Equal("Booked", await StatusOfAsync(fx, booked.AppointmentId));
    }

    [Fact]
    public async Task Nfr004_a_dietitian_cannot_see_another_dietitians_appointments()
    {
        var fx = await Fixture.CreateAsync();
        var start = Now.AddDays(2);
        var booked = await BookAndPayAsync(fx, await fx.SeedAvailabilityAsync(start, start.AddHours(1), "Online"));
        var otherDietitian = Guid.NewGuid();
        await fx.SeedDietitianAsync(otherDietitian, "Other Dietitian");
        var service = fx.CreateService();

        // Permitted: the booked dietitian sees the appointment.
        var own = await service.ListForDietitianAsync(fx.DietitianId, CancellationToken.None);
        Assert.Contains(own.Value!.Items, item => item.AppointmentId == booked.AppointmentId);
        Assert.Equal(MealPlanOutcome.Success,
            (await service.GetForDietitianAsync(fx.DietitianId, booked.AppointmentId, CancellationToken.None)).Outcome);

        // Denied: another verified dietitian sees nothing of it.
        var other = await service.ListForDietitianAsync(otherDietitian, CancellationToken.None);
        Assert.DoesNotContain(other.Value!.Items, item => item.AppointmentId == booked.AppointmentId);
        Assert.Equal(MealPlanOutcome.NotFound,
            (await service.GetForDietitianAsync(otherDietitian, booked.AppointmentId, CancellationToken.None)).Outcome);
    }
}
