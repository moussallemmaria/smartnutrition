using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>FR-060. Isolated in-memory fixtures only — never touches shared or production Supabase.</summary>
public class DietitianBrowseServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-08T12:00:00Z");

    [Fact]
    public async Task List_returns_only_verified_dietitians()
    {
        var db = await Fixture.CreateAsync();
        var verified = await db.SeedDietitianAsync(
            "Verified", "Sports Nutrition", "English", price: 50m, currency: "USD", fullName: "Dr Verified Sports");
        await db.SeedDietitianAsync("Pending", "Clinical", "Arabic", fullName: "Pending Hidden");
        await db.SeedDietitianAsync("Rejected", "Pediatric", "French", fullName: "Rejected Hidden");

        var result = await db.CreateService().ListAsync(db.UserId, null, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal(1, result.Value!.TotalVerified);
        var item = Assert.Single(result.Value.Items);
        Assert.Equal(verified, item.DietitianId);
        Assert.Equal("Dr Verified Sports", item.FullName);
        Assert.DoesNotContain("Email", JsonSerializer.Serialize(item), StringComparison.OrdinalIgnoreCase);
        Assert.Null(GetEmailProperty(item));
    }

    [Fact]
    public async Task Empty_catalog_reports_zero_total_verified_without_fabricating_rows()
    {
        var db = await Fixture.CreateAsync();
        var result = await db.CreateService().ListAsync(db.UserId, null, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Empty(result.Value!.Items);
        Assert.Equal(0, result.Value.TotalVerified);
    }

    [Fact]
    public async Task Occupied_open_windows_are_excluded_from_browse_and_profile_but_dietitian_remains_listed()
    {
        var db = await Fixture.CreateAsync();
        var dietitianId = await db.SeedDietitianAsync(
            "Verified",
            "Sports Nutrition",
            "English",
            online: true,
            inPerson: true,
            price: 55m,
            currency: "USD",
            openWindowHoursFromNow: 24,
            fullName: "Occupied Demo");
        var starts = Now.UtcDateTime.AddHours(24);
        await db.SeedAppointmentAsync(dietitianId, starts, starts.AddHours(1), "Booked");

        var list = await db.CreateService().ListAsync(db.UserId, null, CancellationToken.None);
        var item = Assert.Single(list.Value!.Items);
        Assert.Equal(dietitianId, item.DietitianId);
        Assert.False(item.HasOpenAvailability);

        var filtered = await db.CreateService().ListAsync(
            db.UserId, new DietitianBrowseQuery { HasOpenAvailability = true }, CancellationToken.None);
        Assert.Empty(filtered.Value!.Items);
        Assert.Equal(1, filtered.Value.TotalVerified);

        var profile = await db.CreateService().GetAsync(db.UserId, dietitianId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, profile.Outcome);
        Assert.Empty(profile.Value!.UpcomingAvailability);
    }

    [Fact]
    public async Task Unauthenticated_controller_returns_unauthorized()
    {
        var db = await Fixture.CreateAsync();
        var controller = new DietitianBrowseController(db.CreateService(), NullLogger<DietitianBrowseController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.List(null, null, null, null, null, null, null, null, null, CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Dietitian_role_cannot_browse()
    {
        var db = await Fixture.CreateAsync(callerRole: "Dietitian");
        await db.SeedDietitianAsync("Verified", "Sports", "English");
        var result = await db.CreateService().ListAsync(db.UserId, null, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotRegularUser, result.Outcome);
    }

    [Fact]
    public async Task Clinic_admin_and_admin_cannot_browse()
    {
        foreach (var role in new[] { "ClinicAdmin", "Admin" })
        {
            var db = await Fixture.CreateAsync(callerRole: role);
            await db.SeedDietitianAsync("Verified", "Sports", "English");
            var result = await db.CreateService().ListAsync(db.UserId, null, CancellationToken.None);
            Assert.Equal(MealPlanOutcome.NotRegularUser, result.Outcome);
        }
    }

    [Fact]
    public async Task Specialty_language_clinic_and_mode_filters_work()
    {
        var db = await Fixture.CreateAsync();
        var clinicA = await db.SeedClinicAsync("Beirut Wellness");
        var clinicB = await db.SeedClinicAsync("Tripoli Care");
        var sports = await db.SeedDietitianAsync(
            "Verified", "Sports Nutrition", "English", clinicId: clinicA, online: true, inPerson: false, price: 40m, currency: "USD");
        await db.SeedDietitianAsync(
            "Verified", "Clinical Nutrition", "Arabic", clinicId: clinicB, online: false, inPerson: true, price: 80m, currency: "USD");

        var bySpecialty = await db.CreateService().ListAsync(
            db.UserId, new DietitianBrowseQuery { Specialty = "Sports" }, CancellationToken.None);
        Assert.Equal(sports, Assert.Single(bySpecialty.Value!.Items).DietitianId);

        var byLanguage = await db.CreateService().ListAsync(
            db.UserId, new DietitianBrowseQuery { Language = "Arabic" }, CancellationToken.None);
        Assert.Single(byLanguage.Value!.Items);

        var byClinic = await db.CreateService().ListAsync(
            db.UserId, new DietitianBrowseQuery { Clinic = "Beirut" }, CancellationToken.None);
        Assert.Equal(sports, Assert.Single(byClinic.Value!.Items).DietitianId);

        var onlineOnly = await db.CreateService().ListAsync(
            db.UserId, new DietitianBrowseQuery { OffersOnline = true }, CancellationToken.None);
        Assert.Equal(sports, Assert.Single(onlineOnly.Value!.Items).DietitianId);
    }

    [Fact]
    public async Task Availability_and_price_filters_are_null_safe()
    {
        var db = await Fixture.CreateAsync();
        var withPrice = await db.SeedDietitianAsync(
            "Verified", "Sports", "English", price: 50m, currency: "USD", openWindowHoursFromNow: 2);
        await db.SeedDietitianAsync("Verified", "Clinical", "Arabic"); // no price, no availability

        var open = await db.CreateService().ListAsync(
            db.UserId, new DietitianBrowseQuery { HasOpenAvailability = true }, CancellationToken.None);
        Assert.Equal(withPrice, Assert.Single(open.Value!.Items).DietitianId);

        var priced = await db.CreateService().ListAsync(
            db.UserId, new DietitianBrowseQuery { MaxPrice = 60m, Currency = "USD" }, CancellationToken.None);
        var pricedItem = Assert.Single(priced.Value!.Items);
        Assert.Equal(withPrice, pricedItem.DietitianId);
        Assert.Equal(50m, pricedItem.ConsultationPrice);
        Assert.Equal("USD", pricedItem.ConsultationCurrency);

        var incompletePrice = await db.CreateService().ListAsync(
            db.UserId, new DietitianBrowseQuery { MaxPrice = 100m }, CancellationToken.None);
        Assert.All(incompletePrice.Value!.Items, item => Assert.NotNull(item.ConsultationPrice));
    }

    [Fact]
    public async Task Detail_hides_unverified_and_never_returns_email()
    {
        var db = await Fixture.CreateAsync();
        var verified = await db.SeedDietitianAsync("Verified", "Sports", "English", price: 25m, currency: "LBP");
        var pending = await db.SeedDietitianAsync("Pending", "Clinical", "Arabic");

        var ok = await db.CreateService().GetAsync(db.UserId, verified, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, ok.Outcome);
        Assert.Equal("Verified", ok.Value!.VerificationStatus);
        Assert.Null(GetEmailProperty(ok.Value));
        Assert.DoesNotContain("@", JsonSerializer.Serialize(ok.Value));

        var missing = await db.CreateService().GetAsync(db.UserId, pending, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, missing.Outcome);

        var unknown = await db.CreateService().GetAsync(db.UserId, Guid.NewGuid(), CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, unknown.Outcome);
    }

    [Fact]
    public async Task Price_without_currency_is_omitted()
    {
        var db = await Fixture.CreateAsync();
        var id = await db.SeedDietitianAsync("Verified", "Sports", "English", price: 10m, currency: null);
        // Force currency null while leaving price (bypass entity check via update after insert path).
        await using (var context = db.CreateContext())
        {
            var row = await context.Dietitians.SingleAsync(item => item.DietitianID == id);
            row.ConsultationCurrency = null;
            // EF check BothNullOrBothPresent is DB-level; InMemory may allow — service still nulls pair.
            await context.SaveChangesAsync();
        }

        var detail = await db.CreateService().GetAsync(db.UserId, id, CancellationToken.None);
        Assert.Null(detail.Value!.ConsultationPrice);
        Assert.Null(detail.Value.ConsultationCurrency);
    }

    [Fact]
    public async Task Unknown_caller_is_not_found()
    {
        var db = await Fixture.CreateAsync();
        await db.SeedDietitianAsync("Verified", "Sports", "English");
        var result = await db.CreateService().ListAsync(Guid.NewGuid(), null, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task Authenticated_non_regular_user_controller_returns_forbidden()
    {
        var db = await Fixture.CreateAsync(callerRole: "Dietitian");
        await db.SeedDietitianAsync("Verified", "Sports", "English");
        var controller = CreateAuthenticatedController(db, db.UserId);

        var result = await controller.List(null, null, null, null, null, null, null, null, null, CancellationToken.None);
        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, problem.StatusCode);
    }

    [Fact]
    public async Task Regular_user_journey_search_filters_profile_and_privacy()
    {
        var db = await Fixture.CreateAsync();
        var clinic = await db.SeedClinicAsync("Saida Clinic", "Saida Waterfront");
        var multi = await db.SeedDietitianAsync(
            "Verified",
            "Sports Nutrition",
            "English",
            clinicId: clinic,
            online: true,
            inPerson: true,
            price: 55m,
            currency: "USD",
            openWindowHoursFromNow: 3,
            fullName: "Maya Haddad",
            extraLanguages: ["Arabic"]);
        var onlineOnly = await db.SeedDietitianAsync(
            "Verified",
            "Weight Management",
            "French",
            online: true,
            inPerson: false,
            price: 40m,
            currency: "USD",
            fullName: "Omar Farah");
        var inPersonOnly = await db.SeedDietitianAsync(
            "Verified",
            "Pediatric Nutrition",
            "Arabic",
            clinicId: clinic,
            online: false,
            inPerson: true,
            fullName: "Lina Khoury");
        var noPrice = await db.SeedDietitianAsync(
            "Verified",
            "Clinical Nutrition",
            "English",
            online: true,
            inPerson: true,
            fullName: "No Price Dietitian");
        await db.SeedDietitianAsync("Pending", "Hidden Specialty", "English", fullName: "Should Not Appear");

        var service = db.CreateService();

        var all = await service.ListAsync(db.UserId, null, CancellationToken.None);
        Assert.Equal(4, all.Value!.Items.Count);
        Assert.All(all.Value.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.FullName)));
        Assert.DoesNotContain(all.Value.Items, item => item.FullName == "Should Not Appear");

        var byName = await service.ListAsync(
            db.UserId, new DietitianBrowseQuery { Q = "Maya" }, CancellationToken.None);
        Assert.Equal(multi, Assert.Single(byName.Value!.Items).DietitianId);

        var bySpecialty = await service.ListAsync(
            db.UserId, new DietitianBrowseQuery { Specialty = "Pediatric" }, CancellationToken.None);
        Assert.Equal(inPersonOnly, Assert.Single(bySpecialty.Value!.Items).DietitianId);

        var byLanguage = await service.ListAsync(
            db.UserId, new DietitianBrowseQuery { Language = "Arabic" }, CancellationToken.None);
        Assert.Equal(2, byLanguage.Value!.Items.Count);

        var byClinic = await service.ListAsync(
            db.UserId, new DietitianBrowseQuery { Clinic = "Saida" }, CancellationToken.None);
        Assert.Equal(2, byClinic.Value!.Items.Count);

        var online = await service.ListAsync(
            db.UserId, new DietitianBrowseQuery { OffersOnline = true, OffersInPerson = false }, CancellationToken.None);
        Assert.Equal(onlineOnly, Assert.Single(online.Value!.Items).DietitianId);

        var inPerson = await service.ListAsync(
            db.UserId, new DietitianBrowseQuery { OffersInPerson = true, OffersOnline = false }, CancellationToken.None);
        Assert.Equal(inPersonOnly, Assert.Single(inPerson.Value!.Items).DietitianId);

        var open = await service.ListAsync(
            db.UserId, new DietitianBrowseQuery { HasOpenAvailability = true }, CancellationToken.None);
        Assert.Equal(multi, Assert.Single(open.Value!.Items).DietitianId);

        var priced = await service.ListAsync(
            db.UserId, new DietitianBrowseQuery { MaxPrice = 50m, Currency = "USD" }, CancellationToken.None);
        Assert.Equal(onlineOnly, Assert.Single(priced.Value!.Items).DietitianId);

        var profile = await service.GetAsync(db.UserId, multi, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, profile.Outcome);
        Assert.Equal("Maya Haddad", profile.Value!.FullName);
        Assert.Equal("Sports Nutrition", profile.Value.Specialization);
        Assert.Contains("English", profile.Value.Languages);
        Assert.Contains("Arabic", profile.Value.Languages);
        Assert.Equal("Saida Clinic", profile.Value.ClinicName);
        Assert.Equal("Saida Waterfront", profile.Value.ClinicAddress);
        Assert.Equal(55m, profile.Value.ConsultationPrice);
        Assert.Equal("USD", profile.Value.ConsultationCurrency);
        Assert.True(profile.Value.OffersOnline);
        Assert.True(profile.Value.OffersInPerson);
        Assert.NotEmpty(profile.Value.UpcomingAvailability);
        Assert.Null(GetEmailProperty(profile.Value));
        Assert.DoesNotContain("@", JsonSerializer.Serialize(profile.Value));
        Assert.DoesNotContain("ClientAssignment", JsonSerializer.Serialize(profile.Value));

        var missingPrice = await service.GetAsync(db.UserId, noPrice, CancellationToken.None);
        Assert.Null(missingPrice.Value!.ConsultationPrice);
        Assert.Null(missingPrice.Value.ConsultationCurrency);

        await using (var context = db.CreateContext())
        {
            Assert.Empty(context.ClientAssignments);
            Assert.Empty(context.Appointments);
        }

        await service.ListAsync(db.UserId, null, CancellationToken.None);
        await service.GetAsync(db.UserId, multi, CancellationToken.None);

        await using (var context = db.CreateContext())
        {
            Assert.Empty(context.ClientAssignments);
            Assert.Empty(context.Appointments);
        }
    }

    [Fact]
    public async Task Authenticated_regular_user_controller_returns_ok_with_public_name()
    {
        var db = await Fixture.CreateAsync();
        await db.SeedDietitianAsync(
            "Verified", "Sports", "English", fullName: "Public Name Only");
        var controller = CreateAuthenticatedController(db, db.UserId);

        var result = await controller.List(null, null, null, null, null, null, null, null, null, CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(result);
        var body = Assert.IsType<DietitianListResponse>(ok.Value);
        Assert.Equal("Public Name Only", Assert.Single(body.Items).FullName);
    }

    private static DietitianBrowseController CreateAuthenticatedController(Fixture db, Guid userId)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")),
                new Claim("sub", userId.ToString("D")),
            ],
            SupabaseAccessTokenValidator.AuthenticationType);
        return new DietitianBrowseController(db.CreateService(), NullLogger<DietitianBrowseController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) },
            },
        };
    }

    private static object? GetEmailProperty(object value) =>
        value.GetType().GetProperty("Email")?.GetValue(value)
        ?? value.GetType().GetProperty("email")?.GetValue(value);

    private sealed class Fixture : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        private readonly FixedTimeProvider _clock = new(Now);

        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsConfigured => true;

        public static async Task<Fixture> CreateAsync(string callerRole = "User")
        {
            var fixture = new Fixture();
            await using var db = fixture.CreateContext();
            await db.Database.EnsureCreatedAsync();
            db.Users.Add(new User
            {
                UserID = fixture.UserId,
                FullName = "Regular Browser",
                Email = $"{fixture.UserId:N}@example.test",
                Role = callerRole,
                CreatedAt = Now.UtcDateTime,
            });
            await db.SaveChangesAsync();
            return fixture;
        }

        public ApplicationDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_name)
                .Options;
            return new ApplicationDbContext(options);
        }

        public DietitianBrowseService CreateService() => new(this, _clock);

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public async Task<Guid> SeedClinicAsync(string name, string? address = "Beirut")
        {
            var id = Guid.NewGuid();
            await using var db = CreateContext();
            var managerId = Guid.NewGuid();
            db.Users.Add(new User
            {
                UserID = managerId,
                FullName = "Clinic Manager",
                Email = $"{managerId:N}@clinic.test",
                Role = "ClinicAdmin",
                CreatedAt = Now.UtcDateTime,
            });
            db.Clinics.Add(new Clinic
            {
                ClinicID = id,
                ClinicName = name,
                Address = address,
                ManagerUserID = managerId,
            });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task<Guid> SeedDietitianAsync(
            string verificationStatus,
            string specialization,
            string language,
            Guid? clinicId = null,
            bool online = true,
            bool inPerson = true,
            decimal? price = null,
            string? currency = null,
            int? openWindowHoursFromNow = null,
            string? fullName = null,
            IReadOnlyList<string>? extraLanguages = null)
        {
            var id = Guid.NewGuid();
            await using var db = CreateContext();
            db.Users.Add(new User
            {
                UserID = id,
                FullName = fullName ?? $"Dietitian {specialization}",
                Email = $"{id:N}@dietitian.private",
                Role = "Dietitian",
                CreatedAt = Now.UtcDateTime,
            });
            db.Dietitians.Add(new Dietitian
            {
                DietitianID = id,
                Specialization = specialization,
                VerificationStatus = verificationStatus,
                ClinicID = clinicId,
                OffersOnline = online,
                OffersInPerson = inPerson,
                ConsultationPrice = price,
                ConsultationCurrency = currency,
            });
            db.DietitianLanguages.Add(new DietitianLanguage
            {
                DietitianID = id,
                LanguageName = language,
            });
            if (extraLanguages is not null)
            {
                foreach (var extra in extraLanguages)
                {
                    db.DietitianLanguages.Add(new DietitianLanguage
                    {
                        DietitianID = id,
                        LanguageName = extra,
                    });
                }
            }

            if (openWindowHoursFromNow is int hours)
            {
                db.DietitianAvailability.Add(new DietitianAvailability
                {
                    AvailabilityID = Guid.NewGuid(),
                    DietitianID = id,
                    StartsAt = Now.UtcDateTime.AddHours(hours),
                    EndsAt = Now.UtcDateTime.AddHours(hours + 1),
                    Mode = online ? "Online" : "InPerson",
                    Status = "Open",
                });
            }

            await db.SaveChangesAsync();
            return id;
        }

        public async Task SeedAppointmentAsync(
            Guid dietitianId,
            DateTime startsAt,
            DateTime endsAt,
            string status)
        {
            await using var db = CreateContext();
            db.Appointments.Add(new Appointment
            {
                AppointmentID = Guid.NewGuid(),
                UserID = UserId,
                DietitianID = dietitianId,
                StartsAt = startsAt,
                EndsAt = endsAt,
                Mode = "Online",
                Status = status,
                ConsultationPriceSnapshot = 55m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 27.5m,
            });
            await db.SaveChangesAsync();
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
