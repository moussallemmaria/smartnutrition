using SmartNutrition.Data;
using SmartNutrition.Payments;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-073 fix to FR-070: a clinic administrator sees an appointment deposit only when the appointment was recorded
/// for one of their clinics at booking. The dietitian's current clinic is never used. Payers and dietitians keep
/// their FR-070 access. In-memory; no database is contacted.
/// </summary>
public sealed class PaymentHistoryFr073Tests
{
    [Fact]
    public async Task Clinic_deposits_follow_the_appointments_recorded_clinic()
    {
        var world = await ClinicFr073World.CreateAsync();
        var current = await DepositAsync(world, world.UpcomingBookedId, world.Fx.UserId);     // clinic A, current dietitian
        var former = await DepositAsync(world, world.UpcomingFormerId, world.Fx.OtherUserId); // clinic A, former dietitian
        var unresolved = await DepositAsync(world, world.UnresolvedId, world.Fx.UserId);      // no clinic; dietitian in A now
        var fixture = await DepositAsync(world, world.Fx.AppointmentId, world.Fx.UserId);    // the fixture's Unresolved appointment
        var otherClinic = await DepositAsync(world, world.OtherClinicAppointmentId, world.Fx.OtherUserId);
        var independent = await DepositAsync(world, world.IndependentId, world.Fx.OtherUserId);
        var history = new PaymentHistoryService(world.Fx);

        var clinicA = (await history.ListAsync(world.AdminId, null, null, default)).Value!.Items.Select(item => item.PaymentId).ToHashSet();
        var clinicB = (await history.ListAsync(world.OtherAdminId, null, null, default)).Value!.Items.Select(item => item.PaymentId).ToHashSet();

        Assert.Equal(new HashSet<Guid> { current, former }, clinicA);
        Assert.Equal(new HashSet<Guid> { otherClinic }, clinicB);
        foreach (var hidden in new[] { unresolved, fixture, independent })
        {
            Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetAsync(world.AdminId, hidden, default)).Outcome);
            Assert.Equal(PaymentHistoryOutcome.NotFound, (await history.GetReceiptAsync(world.AdminId, hidden, default)).Outcome);
        }

        // Payers and dietitians are unchanged: they still see their own deposits, Unresolved ones included.
        var payer = (await history.ListAsync(world.Fx.UserId, null, null, default)).Value!.Items.Select(item => item.PaymentId).ToHashSet();
        Assert.Equal(new HashSet<Guid> { current, unresolved, fixture }, payer);
        var dietitian = (await history.ListAsync(world.Fx.DietitianId, null, null, default)).Value!.Items.Select(item => item.PaymentId).ToHashSet();
        Assert.Equal(new HashSet<Guid> { current, unresolved, fixture }, dietitian);
    }

    [Fact]
    public async Task A_clinic_level_payment_stays_visible_through_its_own_clinic()
    {
        var world = await ClinicFr073World.CreateAsync();
        var fee = Guid.NewGuid();
        await using (var db = world.Fx.Context())
        {
            db.Payments.Add(new Payment
            {
                PaymentID = fee,
                ClinicID = world.ClinicId,
                Amount = 10m,
                Currency = "USD",
                Method = "Card",
                Purpose = "ClinicPlatformFee",
                Provider = "Simulated",
                ProviderReference = "sim-fee-" + Guid.NewGuid().ToString("N")[..8],
                Status = "Succeeded",
                CreatedAt = ClinicFr073World.Created,
            });
            await db.SaveChangesAsync();
        }

        var history = new PaymentHistoryService(world.Fx);

        Assert.Contains(fee, (await history.ListAsync(world.AdminId, null, null, default)).Value!.Items.Select(item => item.PaymentId));
        Assert.DoesNotContain(fee, (await history.ListAsync(world.OtherAdminId, null, null, default)).Value!.Items.Select(item => item.PaymentId));
    }

    private static async Task<Guid> DepositAsync(ClinicFr073World world, Guid appointmentId, Guid payer)
    {
        var id = Guid.NewGuid();
        await using var db = world.Fx.Context();
        db.Payments.Add(new Payment
        {
            PaymentID = id,
            UserID = payer,
            AppointmentID = appointmentId,
            Amount = 27.50m,
            Currency = "USD",
            Method = "Card",
            Purpose = "AppointmentDeposit",
            Provider = "Simulated",
            ProviderReference = "sim-" + Guid.NewGuid().ToString("N")[..10],
            Status = "Succeeded",
            CreatedAt = ClinicFr073World.Created,
            VerifiedAt = ClinicFr073World.Created.AddMinutes(1),
        });
        await db.SaveChangesAsync();
        return id;
    }
}
