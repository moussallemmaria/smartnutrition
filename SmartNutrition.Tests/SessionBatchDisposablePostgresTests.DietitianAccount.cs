using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

public partial class SessionBatchDisposablePostgresTests
{
    [Fact]
    public async Task The_dietitians_own_appointments_and_times_are_complete_private_and_read_in_few_trips()
    {
        if (Local.TryCreate() is not { } local) return;
        await using var userProxy = new TripCounter(local.Port);
        await using var trustedProxy = new TripCounter(local.Port);
        await using var database = local.User(port: userProxy.Port, maxPoolSize: 1);
        await using var trusted = local.Trusted(trustedProxy.Port);
        var bookings = new AppointmentBookingService(database, trusted, new AnalyticsClock(), new ProductionHost());
        var times = new DietitianAvailabilityService(database, new AnalyticsClock());
        var (manager, client) = (await local.AddUserAsync("ClinicAdmin"), await local.AddUserAsync());
        var own = await local.AddUserAsync("Dietitian", "Own");
        var other = await local.AddUserAsync("Dietitian", "Other");
        var pending = await local.AddUserAsync("Dietitian", "Pending");
        var clinic = Guid.NewGuid();
        var day = AnalyticsNow.UtcDateTime.AddDays(2);
        Appointment Add(ApplicationDbContext db, Guid dietitian, int days, string status, Guid? from = null)
        {
            var item = new Appointment
            {
                AppointmentID = Guid.NewGuid(), UserID = client, DietitianID = dietitian, StartsAt = day.AddDays(days), EndsAt = day.AddDays(days).AddHours(1),
                Mode = "InPerson", Status = status, CreatedAt = SuspendedAt, ConsultationPriceSnapshot = 60m, ConsultationCurrency = "USD",
                RequiredDepositAmount = 30m, RescheduledFromAppointmentID = from,
            };
            db.Appointments.Add(item);
            return item;
        }

        Appointment moved = null!, booked = null!, cancelled = null!;
        await local.SeedAsync(db =>
        {
            db.Clinics.Add(new Clinic { ClinicID = clinic, ClinicName = "Clinic E", Address = "Street 2", ManagerUserID = manager, BillingStartMonth = new DateOnly(2026, 12, 1) });
            db.Dietitians.AddRange(
                new Dietitian { DietitianID = own, VerificationStatus = "Verified", ClinicID = clinic, OffersOnline = true, OffersInPerson = true },
                new Dietitian { DietitianID = other, VerificationStatus = "Verified" },
                new Dietitian { DietitianID = pending, VerificationStatus = "Pending", ClinicID = clinic });
            moved = Add(db, own, 0, "Rescheduled");
            booked = Add(db, own, 1, "Booked", moved.AppointmentID);
            cancelled = Add(db, own, 2, "Cancelled");
            Add(db, other, 3, "Booked");
            db.Payments.Add(new Payment
            {
                PaymentID = Guid.NewGuid(), UserID = client, AppointmentID = cancelled.AppointmentID, Amount = 30m, Currency = "USD", Method = "Card",
                Purpose = "AppointmentDeposit", Provider = "Simulated", ProviderReference = $"sim-{cancelled.AppointmentID:N}", Status = "Refunded", CreatedAt = SuspendedAt,
            });
            foreach (var (dietitian, days, status) in new[] { (own, 1, "Open"), (own, 2, "Open"), (own, 5, "Removed"), (other, 1, "Open"), (pending, 1, "Open") })
            {
                db.DietitianAvailability.Add(new DietitianAvailability
                {
                    AvailabilityID = Guid.NewGuid(), DietitianID = dietitian, StartsAt = day.AddDays(days), EndsAt = day.AddDays(days).AddHours(1), Mode = "Either", Status = status,
                });
            }
        });

        var list = (await bookings.ListForDietitianAsync(own, default)).Value!.Items;
        Assert.Equal([cancelled.AppointmentID, booked.AppointmentID, moved.AppointmentID], list.Select(item => item.AppointmentId));
        Assert.Equal(booked.AppointmentID, list[2].RescheduledToAppointmentId);
        Assert.All(list, item => Assert.Contains("Street 2", item.ClinicAddress));
        // Users_select hides the client's row from the dietitian, so there is no name and no payment record.
        Assert.All(list, item => Assert.Equal(((string?)null, (Guid?)null), (item.ClientDisplayName, item.PaymentId)));
        Assert.Equal(MealPlanOutcome.NotDietitian, (await bookings.ListForDietitianAsync(client, default)).Outcome);
        Assert.Equal(MealPlanOutcome.NotFound, (await bookings.ListForDietitianAsync(Guid.NewGuid(), default)).Outcome);

        var open = (await times.ListAsync(own, null, default)).Value!.Items;
        Assert.Equal([day.AddDays(1), day.AddDays(2)], open.Select(item => item.StartsAt.UtcDateTime));
        Assert.Equal([true, false], open.Select(item => item.HasBlockingAppointment));
        Assert.Equal(3, (await times.ListAsync(own, new DietitianAvailabilityListQuery { IncludeRemoved = true }, default)).Value!.Items.Count);
        Assert.Equal(MealPlanOutcome.DietitianNotVerified, (await times.ListAsync(pending, null, default)).Outcome);
        Assert.Equal(MealPlanOutcome.NotDietitian, (await times.ListAsync(client, null, default)).Outcome);

        // Session, everything, commit.
        Assert.Equal(3, await userProxy.CountAsync(() => bookings.ListForDietitianAsync(own, default)));
        Assert.Equal(3, await userProxy.CountAsync(() => times.ListAsync(own, null, default)));
        // Deposit outcomes of cancelled and moved appointments; nothing when there are none.
        Assert.Equal(2, await trustedProxy.CountAsync(() => bookings.ListForDietitianAsync(own, default)));
        Assert.Equal(0, await trustedProxy.CountAsync(() => bookings.ListForDietitianAsync(other, default)));
    }

    private sealed class ProductionHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
