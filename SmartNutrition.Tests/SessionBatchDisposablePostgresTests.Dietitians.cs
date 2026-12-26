using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Data;
using SmartNutrition.Dietitians;
using SmartNutrition.Models.Dietitians;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

public partial class SessionBatchDisposablePostgresTests
{
    [Fact]
    public async Task Dietitian_pages_show_the_seeded_details_names_and_free_times_in_few_trips()
    {
        if (Local.TryCreate() is not { } local) return;
        await using var userProxy = new TripCounter(local.Port);
        await using var trustedProxy = new TripCounter(local.Port);
        await using var database = local.User(port: userProxy.Port, maxPoolSize: 1);
        await using var trusted = local.Trusted(trustedProxy.Port);
        var data = await AddDietitiansAsync(local);
        var directory = new DietitianDirectoryService(
            database, new AnalyticsClock(), new PostgresDietitianNameSource(NullLogger<PostgresDietitianNameSource>.Instance), trusted);
        var browse = new DietitianBrowseService(database, new AnalyticsClock(), trusted);
        var first = AnalyticsNow.UtcDateTime.AddDays(1);

        var found = (await directory.SearchAsync(data.User, new DietitianSearchRequest(), default)).Value!;
        var own = found.Dietitians.Single(item => item.DietitianId == data.Verified);
        Assert.Equal(("Verified One", "Clinic D", 40.5m), (own.Name, own.ClinicName, own.ConsultationPrice));
        Assert.Equal(["Arabic", "English"], own.Languages);
        // The first window is booked by another client, which only the trusted connection can see.
        Assert.Equal((first.AddDays(1), 1), (own.NextAvailableAt, own.OpenSlotsNextTwoWeeks));
        Assert.DoesNotContain(found.Dietitians, item => item.DietitianId == data.Pending);
        var profile = (await directory.GetProfileAsync(data.User, data.Verified, default)).Value!;
        Assert.Equal((first.AddDays(1), "Street 1"), (Assert.Single(profile.UpcomingAvailability).StartsAt, profile.ClinicAddress));
        Assert.Equal(MealPlanOutcome.NotFound, (await directory.GetProfileAsync(data.User, data.Pending, default)).Outcome);
        Assert.Equal(MealPlanOutcome.NotRegularUser, (await directory.SearchAsync(data.Verified, new DietitianSearchRequest(), default)).Outcome);
        Assert.Equal(MealPlanOutcome.NotFound, (await directory.SearchAsync(Guid.NewGuid(), new DietitianSearchRequest(), default)).Outcome);

        var listed = (await browse.ListAsync(data.User, null, default)).Value!.Items;
        var item = listed.Single(entry => entry.DietitianId == data.Verified);
        Assert.Equal(("Verified One", "Clinic D", first.AddDays(1)), (item.FullName, item.ClinicName, item.NextAvailableAt!.Value.UtcDateTime));
        Assert.DoesNotContain(listed, entry => entry.DietitianId == data.Pending);
        Assert.Single((await browse.GetAsync(data.User, data.Verified, default)).Value!.UpcomingAvailability);
        Assert.Equal(MealPlanOutcome.NotFound, (await browse.GetAsync(data.User, data.Pending, default)).Outcome);

        // Session, everything public, names (installed check and names, or names only), commit.
        Assert.Equal(5, await userProxy.CountAsync(() => directory.SearchAsync(data.User, new DietitianSearchRequest(), default)));
        Assert.Equal(4, await userProxy.CountAsync(() => browse.ListAsync(data.User, null, default)));
        // The booked times, on their own connection at the same time as the names.
        Assert.Equal(2, await trustedProxy.CountAsync(() => browse.ListAsync(data.User, null, default)));

        // Without the names function the page still opens.
        await local.ExecuteAsync("ALTER FUNCTION public.dietitian_public_names(uuid[]) RENAME TO dietitian_public_names_hidden");
        try
        {
            var nameless = (await directory.SearchAsync(data.User, new DietitianSearchRequest(), default)).Value!;
            Assert.All(nameless.Dietitians, entry => Assert.Null(entry.Name));
            Assert.Contains(nameless.Notes, note => note.StartsWith("Dietitian names are not available", StringComparison.Ordinal));
        }
        finally
        {
            await local.ExecuteAsync("ALTER FUNCTION public.dietitian_public_names_hidden(uuid[]) RENAME TO dietitian_public_names");
        }
    }

    private static async Task<(Guid User, Guid Verified, Guid Pending)> AddDietitiansAsync(Local local)
    {
        var user = await local.AddUserAsync();
        var client = await local.AddUserAsync();
        var manager = await local.AddUserAsync("ClinicAdmin");
        var verified = await local.AddUserAsync("Dietitian", "Verified One");
        var plain = await local.AddUserAsync("Dietitian", "Verified Two");
        var pending = await local.AddUserAsync("Dietitian", "Pending");
        var clinic = Guid.NewGuid();
        var first = AnalyticsNow.UtcDateTime.AddDays(1);
        await local.SeedAsync(db =>
        {
            db.Clinics.Add(new Clinic { ClinicID = clinic, ClinicName = "Clinic D", Address = "Street 1", ManagerUserID = manager, BillingStartMonth = new DateOnly(2026, 12, 1) });
            db.Dietitians.AddRange(
                new Dietitian
                {
                    DietitianID = verified, Specialization = "Sports", VerificationStatus = "Verified", ConsultationPrice = 40.5m, ConsultationCurrency = "USD",
                    ClinicID = clinic, OffersOnline = true, OffersInPerson = true,
                },
                new Dietitian { DietitianID = plain, VerificationStatus = "Verified" },
                new Dietitian { DietitianID = pending, VerificationStatus = "Pending", ClinicID = clinic });
            foreach (var (dietitian, language) in new[] { (verified, "English"), (verified, "Arabic"), (pending, "French") })
            {
                db.DietitianLanguages.Add(new DietitianLanguage { DietitianID = dietitian, LanguageName = language });
            }

            foreach (var (dietitian, start, status) in new[]
                     { (verified, first, "Open"), (verified, first.AddDays(1), "Open"), (verified, first.AddDays(2), "Removed"), (verified, first.AddDays(-9), "Open"), (pending, first, "Open") })
            {
                db.DietitianAvailability.Add(new DietitianAvailability
                {
                    AvailabilityID = Guid.NewGuid(), DietitianID = dietitian, StartsAt = start, EndsAt = start.AddHours(1), Mode = "Either", Status = status,
                });
            }

            db.Appointments.Add(new Appointment
            {
                AppointmentID = Guid.NewGuid(), UserID = client, DietitianID = verified, StartsAt = first, EndsAt = first.AddHours(1),
                Mode = "Online", Status = "Booked", CreatedAt = SuspendedAt, ConsultationPriceSnapshot = 60m, ConsultationCurrency = "USD", RequiredDepositAmount = 30m,
            });
        });
        return (user, verified, pending);
    }
}
