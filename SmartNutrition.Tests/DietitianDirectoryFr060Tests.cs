using SmartNutrition.Data;
using SmartNutrition.Dietitians;
using SmartNutrition.Models.Dietitians;
using SmartNutrition.Planning;
using Xunit;
using TestDb = SmartNutrition.Tests.RestaurantRecommendationServiceTests.TestDb;

namespace SmartNutrition.Tests;

// FR-060 Dietitian Search and Profiles.
public class DietitianDirectoryFr060Tests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-06T08:00:00Z");
    private static readonly Guid Rana = Guid.Parse("d6000000-0000-4000-8000-000000000001");
    private static readonly Guid Karim = Guid.Parse("d6000000-0000-4000-8000-000000000002");
    private static readonly Guid Pending = Guid.Parse("d6000000-0000-4000-8000-000000000003");
    private static readonly Guid Clinic = Guid.Parse("c6000000-0000-4000-8000-000000000001");

    [Fact]
    public async Task Only_verified_dietitians_are_listed_with_their_details()
    {
        var database = await SeedAsync();

        var result = await Service(database).SearchAsync(database.UserId, new DietitianSearchRequest(), CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var value = result.Value!;
        Assert.Equal(2, value.TotalVerified);
        Assert.DoesNotContain(value.Dietitians, item => item.DietitianId == Pending);
        var rana = value.Dietitians.Single(item => item.DietitianId == Rana);
        Assert.Equal("Dr. Rana Haddad", rana.Name);
        Assert.Equal("Diabetes nutrition", rana.Specialization);
        Assert.Equal(["Arabic", "English"], rana.Languages);
        Assert.Equal(40m, rana.ConsultationPrice);
        Assert.Equal("USD", rana.ConsultationCurrency);
        Assert.Equal("Beirut Wellness Clinic", rana.ClinicName);
        Assert.True(rana.OffersOnline);
        Assert.False(rana.OffersInPerson);
        // Removed, past, and beyond-14-day slots are not counted.
        Assert.Equal(2, rana.OpenSlotsNextTwoWeeks);
        Assert.Equal(Now.UtcDateTime.AddDays(1), rana.NextAvailableAt);
    }

    [Fact]
    public async Task Soonest_availability_comes_first()
    {
        var database = await SeedAsync();
        var result = await Service(database).SearchAsync(database.UserId, new DietitianSearchRequest(), CancellationToken.None);
        Assert.Equal([Rana, Karim], result.Value!.Dietitians.Select(item => item.DietitianId).ToArray());
    }

    [Theory]
    [InlineData("diabetes", null, null, null, null, null, new[] { "Rana" })]
    [InlineData(null, "french", null, null, null, null, new[] { "Karim" })]
    [InlineData(null, "ARABIC", null, null, null, null, new[] { "Rana", "Karim" })]
    [InlineData(null, null, 50, "usd", null, null, new[] { "Rana" })]
    [InlineData(null, null, 50, "LBP", null, null, new string[0])]
    [InlineData(null, null, null, null, "online", null, new[] { "Rana" })]
    [InlineData(null, null, null, null, "in-person", null, new[] { "Karim" })]
    [InlineData(null, null, null, null, null, 2, new[] { "Rana" })]
    [InlineData(null, null, null, null, null, 10, new[] { "Rana", "Karim" })]
    public async Task Filters_narrow_the_list(
        string? specialty, string? language, int? maxPrice, string? currency, string? mode, int? within, string[] expected)
    {
        var database = await SeedAsync();
        var request = new DietitianSearchRequest
        {
            Specialty = specialty,
            Language = language,
            MaxPrice = maxPrice,
            Currency = currency,
            Mode = mode,
            AvailableWithinDays = within
        };

        var result = await Service(database).SearchAsync(database.UserId, request, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var byName = new Dictionary<Guid, string> { [Rana] = "Rana", [Karim] = "Karim" };
        Assert.Equal(expected.OrderBy(name => name), result.Value!.Dietitians.Select(item => byName[item.DietitianId]).OrderBy(name => name));
    }

    [Fact]
    public async Task Clinic_filter_and_filter_choices_come_from_verified_dietitians()
    {
        var database = await SeedAsync();
        var service = Service(database);

        var clinic = await service.SearchAsync(database.UserId, new DietitianSearchRequest { ClinicId = Clinic }, CancellationToken.None);
        Assert.Equal([Rana], clinic.Value!.Dietitians.Select(item => item.DietitianId).ToArray());

        var filters = clinic.Value.Filters;
        Assert.Equal(["Diabetes nutrition", "Sports nutrition"], filters.Specialties);
        Assert.Equal(["Arabic", "English", "French"], filters.Languages);
        Assert.Equal(["LBP", "USD"], filters.Currencies);
        Assert.Equal("Beirut Wellness Clinic", Assert.Single(filters.Clinics).Name);
    }

    [Theory]
    [InlineData(30, null, null, 0)]
    [InlineData(null, "Telepathy", null, 0)]
    [InlineData(null, null, 0, 0)]
    [InlineData(null, null, 61, 0)]
    public async Task Invalid_filters_are_refused(int? maxPrice, string? mode, int? within, int _)
    {
        var database = await SeedAsync();
        var result = await Service(database).SearchAsync(
            database.UserId,
            new DietitianSearchRequest { MaxPrice = maxPrice, Mode = mode, AvailableWithinDays = within },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, result.Outcome);
    }

    [Fact]
    public async Task Profile_shows_details_and_upcoming_open_times_only_for_verified_dietitians()
    {
        var database = await SeedAsync();
        var service = Service(database);

        var profile = await service.GetProfileAsync(database.UserId, Karim, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, profile.Outcome);
        Assert.Equal("Sports nutrition", profile.Value!.Dietitian.Specialization);
        Assert.Single(profile.Value.UpcomingAvailability);
        Assert.DoesNotContain(profile.Value.Notes, note => note.Contains("online or in-person", StringComparison.Ordinal));

        Assert.Equal(MealPlanOutcome.NotFound, (await service.GetProfileAsync(database.UserId, Pending, CancellationToken.None)).Outcome);
        Assert.Equal(MealPlanOutcome.NotFound, (await service.GetProfileAsync(database.UserId, Guid.NewGuid(), CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Occupied_open_availability_is_excluded_from_directory_and_profile()
    {
        var database = await SeedAsync();
        var now = Now.UtcDateTime;
        var occupiedStart = now.AddDays(1);
        await using (var db = database.CreateContext())
        {
            db.Appointments.Add(new Appointment
            {
                AppointmentID = Guid.NewGuid(),
                UserID = database.UserId,
                DietitianID = Rana,
                StartsAt = occupiedStart,
                EndsAt = occupiedStart.AddMinutes(45),
                Mode = "Online",
                Status = "Booked",
                ConsultationPriceSnapshot = 40m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 20m,
            });
            await db.SaveChangesAsync();
        }

        var service = Service(database);
        var search = await service.SearchAsync(database.UserId, new DietitianSearchRequest(), CancellationToken.None);
        var rana = search.Value!.Dietitians.Single(item => item.DietitianId == Rana);
        Assert.Equal(1, rana.OpenSlotsNextTwoWeeks);
        Assert.Equal(now.AddDays(3), rana.NextAvailableAt);
        Assert.Contains(search.Value.Dietitians, item => item.DietitianId == Rana);

        var profile = await service.GetProfileAsync(database.UserId, Rana, CancellationToken.None);
        Assert.DoesNotContain(
            profile.Value!.UpcomingAvailability,
            slot => slot.StartsAt == occupiedStart);
        Assert.Single(profile.Value.UpcomingAvailability);
    }

    [Fact]
    public async Task Cancelled_appointments_do_not_hide_directory_availability()
    {
        var database = await SeedAsync();
        var now = Now.UtcDateTime;
        var cancelledStart = now.AddDays(1);
        await using (var db = database.CreateContext())
        {
            db.Appointments.Add(new Appointment
            {
                AppointmentID = Guid.NewGuid(),
                UserID = database.UserId,
                DietitianID = Rana,
                StartsAt = cancelledStart,
                EndsAt = cancelledStart.AddMinutes(45),
                Mode = "Online",
                Status = "Cancelled",
                ConsultationPriceSnapshot = 40m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 20m,
            });
            await db.SaveChangesAsync();
        }

        var search = await Service(database).SearchAsync(
            database.UserId, new DietitianSearchRequest(), CancellationToken.None);
        var rana = search.Value!.Dietitians.Single(item => item.DietitianId == Rana);
        Assert.Equal(2, rana.OpenSlotsNextTwoWeeks);
        Assert.Equal(cancelledStart, rana.NextAvailableAt);
    }

    [Fact]
    public async Task Missing_names_are_explained_not_invented()
    {
        var database = await SeedAsync();
        var result = await new DietitianDirectoryService(database, new FixedTimeProvider(Now), new FakeNames(new Dictionary<Guid, string>()))
            .SearchAsync(database.UserId, new DietitianSearchRequest(), CancellationToken.None);

        Assert.All(result.Value!.Dietitians, item => Assert.Null(item.Name));
        Assert.Contains(result.Value.Notes, note => note.Contains("names are not available", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_empty_directory_says_so()
    {
        var database = await TestDb.CreateAsync();
        var result = await Service(database).SearchAsync(database.UserId, new DietitianSearchRequest(), CancellationToken.None);
        Assert.Empty(result.Value!.Dietitians);
        Assert.Contains(result.Value.Notes, note => note.Contains("No verified dietitians", StringComparison.Ordinal));
    }

    [Fact]
    public void Name_function_script_exposes_only_verified_dietitian_names_to_signed_in_users()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Scripts", "ApplyDietitianPublicNames.sql"));
        var sql = File.ReadAllText(path);
        Assert.Contains("SECURITY DEFINER", sql);
        Assert.Contains("SET search_path = pg_catalog, public, pg_temp", sql);
        Assert.Contains("\"VerificationStatus\" = 'Verified'", sql);
        Assert.Contains("account.\"Role\" = 'Dietitian'", sql);
        Assert.Contains("RETURNS TABLE (\"DietitianID\" uuid, \"FullName\" text)", sql);
        Assert.Contains("REVOKE ALL ON FUNCTION public.dietitian_public_names(uuid[]) FROM PUBLIC;", sql);
        Assert.Contains("REVOKE ALL ON FUNCTION public.dietitian_public_names(uuid[]) FROM anon;", sql);
        Assert.Contains("GRANT EXECUTE ON FUNCTION public.dietitian_public_names(uuid[]) TO authenticated;", sql);
        Assert.DoesNotContain("\"Email\"", sql, StringComparison.Ordinal);
    }

    private static DietitianDirectoryService Service(TestDb database) =>
        new(database, new FixedTimeProvider(Now), new FakeNames(new Dictionary<Guid, string> { [Rana] = "Dr. Rana Haddad", [Karim] = "Karim Saleh" }));

    private static async Task<TestDb> SeedAsync()
    {
        var database = await TestDb.CreateAsync();
        var now = Now.UtcDateTime;
        await using var db = database.CreateContext();
        db.Clinics.Add(new Clinic { ClinicID = Clinic, ClinicName = "Beirut Wellness Clinic", Address = "Hamra, Beirut", ManagerUserID = Guid.NewGuid() });
        db.Dietitians.AddRange(
            new Dietitian
            {
                DietitianID = Rana, Specialization = "Diabetes nutrition", VerificationStatus = "Verified",
                ConsultationPrice = 40m, ConsultationCurrency = "USD", ClinicID = Clinic, OffersOnline = true, OffersInPerson = false
            },
            new Dietitian
            {
                DietitianID = Karim, Specialization = "Sports nutrition", VerificationStatus = "Verified",
                ConsultationPrice = 2000000m, ConsultationCurrency = "LBP", OffersOnline = false, OffersInPerson = true
            },
            new Dietitian
            {
                DietitianID = Pending, Specialization = "Diabetes nutrition", VerificationStatus = "Pending",
                OffersOnline = true, OffersInPerson = true
            });
        db.DietitianLanguages.AddRange(
            new DietitianLanguage { DietitianID = Rana, LanguageName = "English" },
            new DietitianLanguage { DietitianID = Rana, LanguageName = "Arabic" },
            new DietitianLanguage { DietitianID = Karim, LanguageName = "Arabic" },
            new DietitianLanguage { DietitianID = Karim, LanguageName = "French" });
        db.DietitianAvailability.AddRange(
            Slot(Rana, now.AddDays(1), "Online"),
            Slot(Rana, now.AddDays(3), "Either"),
            Slot(Rana, now.AddDays(-1), "Online"),
            Slot(Rana, now.AddDays(20), "Online"),
            Slot(Rana, now.AddDays(2), "Online", "Removed"),
            Slot(Karim, now.AddDays(5), "InPerson"),
            Slot(Pending, now.AddDays(1), "Online"));
        await db.SaveChangesAsync();
        return database;
    }

    private static DietitianAvailability Slot(Guid dietitian, DateTime start, string mode, string status = "Open") => new()
    {
        AvailabilityID = Guid.NewGuid(),
        DietitianID = dietitian,
        StartsAt = start,
        EndsAt = start.AddMinutes(45),
        Mode = mode,
        Status = status
    };

    private sealed class FakeNames(IReadOnlyDictionary<Guid, string> names) : IDietitianNameSource
    {
        public Task<IReadOnlyDictionary<Guid, string>> LoadAsync(
            ApplicationDbContext db,
            IReadOnlyCollection<Guid> dietitianIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string>>(
                names.Where(pair => dietitianIds.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
