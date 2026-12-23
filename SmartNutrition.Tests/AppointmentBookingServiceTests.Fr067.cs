using System.Security.Claims;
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

// FR-067 Dietitian Pricing: own-price read/set/update/clear, validation, authorization, and how
// the price reaches FR-060 browse, FR-063 booking and FR-065 rescheduling. Reuses the booking
// Fixture (in-memory database; row-level security is not exercised here).
public sealed partial class AppointmentBookingServiceTests
{
    private static DietitianPricingService Pricing(Fixture fx) => new(fx);

    private static DietitianBrowseService Browse(Fixture fx) => new(fx, new FixedTimeProvider(Now));

    private static Task<MealPlanResult<DietitianPricingResponse>> SetPriceViaApiAsync(
        Fixture fx, Guid caller, decimal? price, string? currency) =>
        Pricing(fx).UpdateAsync(
            caller,
            new UpdateDietitianPricingRequest { ConsultationPrice = price, ConsultationCurrency = currency },
            CancellationToken.None);

    private static async Task<Dietitian> DietitianRowAsync(Fixture fx, Guid? id = null)
    {
        var target = id ?? fx.DietitianId;
        await using var db = fx.CreateContext();
        return await db.Dietitians.AsNoTracking().SingleAsync(item => item.DietitianID == target);
    }

    private static async Task SetVerificationAsync(Fixture fx, string status)
    {
        await using var db = fx.CreateContext();
        var row = await db.Dietitians.SingleAsync(item => item.DietitianID == fx.DietitianId);
        row.VerificationStatus = status;
        await db.SaveChangesAsync();
    }

    private static async Task<Guid> SeedAccountAsync(Fixture fx, string role)
    {
        var id = Guid.NewGuid();
        await using var db = fx.CreateContext();
        db.Users.Add(new User
        {
            UserID = id,
            FullName = $"FR067 {role}",
            Email = $"{id:N}@{role.ToLowerInvariant()}.test",
            Role = role,
            CreatedAt = Now.UtcDateTime,
        });
        await db.SaveChangesAsync();
        return id;
    }

    // ---- Read and write -------------------------------------------------------------------

    [Fact]
    public async Task Fr067_dietitian_reads_own_price_with_deposit_preview_and_both_consultation_types()
    {
        var fx = await Fixture.CreateAsync();

        var result = await Pricing(fx).GetAsync(fx.DietitianId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var pricing = result.Value!;
        Assert.True(pricing.HasPrice);
        Assert.Equal(55m, pricing.ConsultationPrice);
        Assert.Equal("USD", pricing.ConsultationCurrency);
        Assert.Equal(27.50m, pricing.RequiredDepositAmount);
        Assert.Equal(50, pricing.DepositPercent);
        Assert.True(pricing.AppliesToOnline);
        Assert.True(pricing.AppliesToInPerson);
        Assert.Equal("Verified", pricing.VerificationStatus);
        Assert.True(pricing.VisibleToUsers);
        Assert.Equal(["USD", "LBP"], pricing.SupportedCurrencies.Select(item => item.Code));
    }

    [Fact]
    public async Task Fr067_dietitian_sets_a_first_price_updates_it_changes_currency_and_clears_it()
    {
        var fx = await Fixture.CreateAsync();
        await SetPriceViaApiAsync(fx, fx.DietitianId, null, null);
        var none = await Pricing(fx).GetAsync(fx.DietitianId, CancellationToken.None);
        Assert.False(none.Value!.HasPrice);
        Assert.Null(none.Value.ConsultationPrice);
        Assert.Null(none.Value.ConsultationCurrency);
        Assert.Null(none.Value.RequiredDepositAmount);
        Assert.False(none.Value.VisibleToUsers);

        var first = await SetPriceViaApiAsync(fx, fx.DietitianId, 100m, "USD");
        Assert.Equal(MealPlanOutcome.Success, first.Outcome);
        Assert.Equal(100m, first.Value!.ConsultationPrice);
        Assert.Equal(50m, first.Value.RequiredDepositAmount);

        var updated = await SetPriceViaApiAsync(fx, fx.DietitianId, 80.5m, "usd");
        Assert.Equal(80.50m, updated.Value!.ConsultationPrice);
        Assert.Equal("USD", updated.Value.ConsultationCurrency);
        Assert.Equal(40.25m, updated.Value.RequiredDepositAmount);

        var lbp = await SetPriceViaApiAsync(fx, fx.DietitianId, 100_000m, "LBP");
        Assert.Equal(100_000m, lbp.Value!.ConsultationPrice);
        Assert.Equal("LBP", lbp.Value.ConsultationCurrency);
        Assert.Equal(50_000m, lbp.Value.RequiredDepositAmount);
        var stored = await DietitianRowAsync(fx);
        Assert.Equal(100_000m, stored.ConsultationPrice);
        Assert.Equal("LBP", stored.ConsultationCurrency);

        var cleared = await SetPriceViaApiAsync(fx, fx.DietitianId, null, null);
        Assert.Equal(MealPlanOutcome.Success, cleared.Outcome);
        Assert.False(cleared.Value!.HasPrice);
        stored = await DietitianRowAsync(fx);
        Assert.Null(stored.ConsultationPrice);
        Assert.Null(stored.ConsultationCurrency);
        // The profile itself stays.
        Assert.Equal("Verified", stored.VerificationStatus);
    }

    // ---- Authorization ----------------------------------------------------------------------

    [Theory]
    [InlineData("User")]
    [InlineData("ClinicAdmin")]
    [InlineData("Admin")]
    public async Task Fr067_non_dietitian_roles_cannot_read_or_edit_a_price(string role)
    {
        var fx = await Fixture.CreateAsync();
        var caller = await SeedAccountAsync(fx, role);

        var read = await Pricing(fx).GetAsync(caller, CancellationToken.None);
        var write = await SetPriceViaApiAsync(fx, caller, 999m, "USD");

        Assert.Equal(MealPlanOutcome.NotDietitian, read.Outcome);
        Assert.Equal(MealPlanOutcome.NotDietitian, write.Outcome);
        Assert.Equal(55m, (await DietitianRowAsync(fx)).ConsultationPrice);
    }

    [Fact]
    public async Task Fr067_clinic_manager_of_the_dietitians_clinic_still_cannot_edit_the_price()
    {
        var fx = await Fixture.CreateAsync();
        var manager = await SeedAccountAsync(fx, "ClinicAdmin");
        await using (var db = fx.CreateContext())
        {
            var clinicId = Guid.NewGuid();
            db.Clinics.Add(new Clinic { ClinicID = clinicId, ClinicName = "FR067 Clinic", ManagerUserID = manager });
            (await db.Dietitians.SingleAsync(item => item.DietitianID == fx.DietitianId)).ClinicID = clinicId;
            await db.SaveChangesAsync();
        }

        var write = await SetPriceViaApiAsync(fx, manager, 10m, "USD");

        Assert.Equal(MealPlanOutcome.NotDietitian, write.Outcome);
        Assert.Equal(55m, (await DietitianRowAsync(fx)).ConsultationPrice);
    }

    [Fact]
    public async Task Fr067_a_dietitian_only_ever_changes_their_own_price()
    {
        var fx = await Fixture.CreateAsync();
        var other = Guid.NewGuid();
        await fx.SeedDietitianAsync(other, "FR067 Other Dietitian");

        var result = await SetPriceViaApiAsync(fx, other, 20m, "USD");

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal(20m, (await DietitianRowAsync(fx, other)).ConsultationPrice);
        var mine = await DietitianRowAsync(fx);
        Assert.Equal(55m, mine.ConsultationPrice);
        Assert.Equal("USD", mine.ConsultationCurrency);
        // The request has no dietitian id at all, so there is nothing to point at another row.
        Assert.DoesNotContain(
            typeof(UpdateDietitianPricingRequest).GetProperties(),
            property => property.Name.Contains("Dietitian", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Fr067_missing_account_or_dietitian_profile_is_not_found_and_writes_nothing()
    {
        var fx = await Fixture.CreateAsync();
        var noProfile = await SeedAccountAsync(fx, "Dietitian");

        var unknown = await SetPriceViaApiAsync(fx, Guid.NewGuid(), 10m, "USD");
        var missingProfile = await SetPriceViaApiAsync(fx, noProfile, 10m, "USD");
        var missingRead = await Pricing(fx).GetAsync(noProfile, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.NotFound, unknown.Outcome);
        Assert.Equal(MealPlanOutcome.NotFound, missingProfile.Outcome);
        Assert.Equal("Your dietitian profile was not found.", missingProfile.Message);
        Assert.Equal(MealPlanOutcome.NotFound, missingRead.Outcome);
        await using var db = fx.CreateContext();
        Assert.False(await db.Dietitians.AnyAsync(item => item.DietitianID == noProfile));
    }

    [Fact]
    public async Task Fr067_controller_maps_success_forbidden_invalid_and_not_found()
    {
        var fx = await Fixture.CreateAsync();
        var user = await SeedAccountAsync(fx, "User");
        var noProfile = await SeedAccountAsync(fx, "Dietitian");

        var ok = await PricingController(fx, fx.DietitianId).Update(
            new UpdateDietitianPricingRequest { ConsultationPrice = 70m, ConsultationCurrency = "USD" },
            CancellationToken.None);
        var forbidden = await PricingController(fx, user).Update(
            new UpdateDietitianPricingRequest { ConsultationPrice = 70m, ConsultationCurrency = "USD" },
            CancellationToken.None);
        var invalid = await PricingController(fx, fx.DietitianId).Update(
            new UpdateDietitianPricingRequest { ConsultationPrice = 0m, ConsultationCurrency = "USD" },
            CancellationToken.None);
        var missing = await PricingController(fx, noProfile).Get(CancellationToken.None);

        Assert.Equal(70m, Assert.IsType<DietitianPricingResponse>(Assert.IsType<OkObjectResult>(ok).Value).ConsultationPrice);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(forbidden).StatusCode);
        var bad = Assert.IsType<ObjectResult>(invalid);
        Assert.Equal(StatusCodes.Status400BadRequest, bad.StatusCode);
        Assert.Equal("The price must be greater than zero.", Assert.IsType<ProblemDetails>(bad.Value).Title);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsType<ObjectResult>(missing).StatusCode);
    }

    private static DietitianPricingController PricingController(Fixture fx, Guid userId)
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")),
                new Claim("sub", userId.ToString("D")),
            ],
            SupabaseAccessTokenValidator.AuthenticationType);
        return new DietitianPricingController(Pricing(fx), NullLogger<DietitianPricingController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) },
            },
        };
    }

    // ---- Validation -------------------------------------------------------------------------

    [Theory]
    [InlineData("0", "USD", "The price must be greater than zero.")]
    [InlineData("-5", "USD", "The price must be greater than zero.")]
    [InlineData("0", "LBP", "The price must be greater than zero.")]
    [InlineData("1000.01", "USD", "The price cannot be more than 1,000 USD.")]
    [InlineData("100000001", "LBP", "The price cannot be more than 100,000,000 LBP.")]
    [InlineData("10.555", "USD", "USD prices can have at most 2 decimal places.")]
    [InlineData("1500.5", "LBP", "LBP prices must be whole numbers.")]
    [InlineData("50", "EUR", "Currency must be USD or LBP.")]
    [InlineData("50", "US", "Currency must be USD or LBP.")]
    [InlineData("50", null, "Choose USD or LBP for the price.")]
    [InlineData("50", "  ", "Choose USD or LBP for the price.")]
    [InlineData(null, "USD", "Enter a price, or clear both the price and the currency.")]
    public async Task Fr067_invalid_prices_are_rejected_and_nothing_is_stored(
        string? price, string? currency, string message)
    {
        var fx = await Fixture.CreateAsync();

        var result = await SetPriceViaApiAsync(
            fx, fx.DietitianId, price is null ? null : decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), currency);

        Assert.Equal(MealPlanOutcome.InvalidRequest, result.Outcome);
        Assert.Equal(message, result.Message);
        var stored = await DietitianRowAsync(fx);
        Assert.Equal(55m, stored.ConsultationPrice);
        Assert.Equal("USD", stored.ConsultationCurrency);
    }

    [Theory]
    [InlineData("0.01", "USD")]
    [InlineData("1000", "USD")]
    [InlineData("1000.00", "USD")]
    [InlineData("99.99", "USD")]
    [InlineData("1", "LBP")]
    [InlineData("100000000", "LBP")]
    [InlineData("1500000.00", "LBP")]
    public async Task Fr067_boundary_prices_are_accepted(string price, string currency)
    {
        var fx = await Fixture.CreateAsync();
        var amount = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture);

        var result = await SetPriceViaApiAsync(fx, fx.DietitianId, amount, currency);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal(amount, (await DietitianRowAsync(fx)).ConsultationPrice);
    }

    // ---- Data integrity ---------------------------------------------------------------------

    [Fact]
    public async Task Fr067_updating_the_price_changes_only_the_two_price_fields()
    {
        var fx = await Fixture.CreateAsync();
        await fx.AttachClinicAsync("Clinic Street 12");
        await using (var db = fx.CreateContext())
        {
            var row = await db.Dietitians.SingleAsync(item => item.DietitianID == fx.DietitianId);
            row.Specialization = "Sports nutrition";
            row.OffersInPerson = false;
            await db.SaveChangesAsync();
        }

        var before = await DietitianRowAsync(fx);
        await SetPriceViaApiAsync(fx, fx.DietitianId, 120m, "USD");
        var after = await DietitianRowAsync(fx);

        Assert.Equal(120m, after.ConsultationPrice);
        Assert.Equal(before.VerificationStatus, after.VerificationStatus);
        Assert.Equal(before.Specialization, after.Specialization);
        Assert.Equal(before.ClinicID, after.ClinicID);
        Assert.Equal(before.OffersOnline, after.OffersOnline);
        Assert.Equal(before.OffersInPerson, after.OffersInPerson);
    }

    [Fact]
    public async Task Fr067_price_change_keeps_existing_snapshots_and_new_bookings_use_the_new_price()
    {
        var fx = await Fixture.CreateAsync();
        var bookedWindow = await fx.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        var pendingWindow = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var newWindow = await fx.SeedAvailabilityAsync(Now.AddDays(3), Now.AddDays(3).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, bookedWindow);
        var pending = await BookPendingForAnotherUserAsync(fx, pendingWindow);

        var changed = await SetPriceViaApiAsync(fx, fx.DietitianId, 80m, "USD");
        Assert.Equal(MealPlanOutcome.Success, changed.Outcome);

        await using (var db = fx.CreateContext())
        {
            var bookedRow = await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == booked.AppointmentId);
            var pendingRow = await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == pending);
            foreach (var row in new[] { bookedRow, pendingRow })
            {
                Assert.Equal(55m, row.ConsultationPriceSnapshot);
                Assert.Equal("USD", row.ConsultationCurrency);
                Assert.Equal(27.50m, row.RequiredDepositAmount);
            }

            Assert.Equal("PendingDeposit", pendingRow.Status);
        }

        // The paid deposit is untouched.
        Assert.Equal(27.50m, Assert.Single(await DepositsAsync(fx)).Amount);

        var listing = await fx.CreateService().ListBookableAsync(fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Equal(80m, listing.Value!.ConsultationPrice);
        Assert.Equal(40m, listing.Value.RequiredDepositAmount);

        var fresh = await CreatePendingAsync(fx, newWindow);
        Assert.Equal(80m, fresh.ConsultationPriceSnapshot);
        Assert.Equal("USD", fresh.ConsultationCurrency);
        Assert.Equal(40m, fresh.RequiredDepositAmount);

        // A currency change also applies only to new bookings, with no conversion.
        await SetPriceViaApiAsync(fx, fx.DietitianId, 3_000_000m, "LBP");
        var lbp = await fx.CreateService().ListBookableAsync(fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Equal(3_000_000m, lbp.Value!.ConsultationPrice);
        Assert.Equal("LBP", lbp.Value.ConsultationCurrency);
        Assert.Equal(1_500_000m, lbp.Value.RequiredDepositAmount);
        await using var verify = fx.CreateContext();
        Assert.Equal(80m, (await verify.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == fresh.AppointmentId)).ConsultationPriceSnapshot);
    }

    // A second regular user holds a PendingDeposit appointment while the price changes.
    private static async Task<Guid> BookPendingForAnotherUserAsync(Fixture fx, Guid availabilityId)
    {
        var otherUser = Guid.NewGuid();
        await fx.SeedRegularUserAsync(otherUser, "FR067 Second Regular");
        var created = await fx.CreateService().CreateAsync(
            otherUser,
            new CreateAppointmentBookingRequest { DietitianId = fx.DietitianId, AvailabilityId = availabilityId, Mode = "Online" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, created.Outcome);
        Assert.Equal("PendingDeposit", created.Value!.Status);
        return created.Value.AppointmentId;
    }

    [Fact]
    public async Task Fr067_cleared_price_blocks_new_bookings_but_keeps_existing_appointments_and_profile()
    {
        var fx = await Fixture.CreateAsync();
        var bookedWindow = await fx.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        var newWindow = await fx.SeedAvailabilityAsync(Now.AddDays(3), Now.AddDays(3).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, bookedWindow);

        await SetPriceViaApiAsync(fx, fx.DietitianId, null, null);

        var listing = await fx.CreateService().ListBookableAsync(fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, listing.Outcome);
        var create = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest { DietitianId = fx.DietitianId, AvailabilityId = newWindow, Mode = "Online" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, create.Outcome);
        Assert.Equal("This dietitian does not have a consultation price configured.", create.Message);

        var mine = await fx.CreateService().GetMineAsync(fx.UserId, booked.AppointmentId, CancellationToken.None);
        Assert.Equal("Booked", mine.Value!.Status);
        Assert.Equal(55m, mine.Value.ConsultationPriceSnapshot);
        Assert.Equal(27.50m, mine.Value.RequiredDepositAmount);

        // The profile is still listed and viewable, just without a price.
        var browse = await Browse(fx).ListAsync(fx.UserId, null, CancellationToken.None);
        var summary = Assert.Single(browse.Value!.Items, item => item.DietitianId == fx.DietitianId);
        Assert.Null(summary.ConsultationPrice);
        Assert.Null(summary.ConsultationCurrency);
        var profile = await Browse(fx).GetAsync(fx.UserId, fx.DietitianId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, profile.Outcome);
        Assert.Null(profile.Value!.ConsultationPrice);
    }

    [Fact]
    public async Task Fr067_reschedule_keeps_original_price_and_deposit_after_a_change_or_a_cleared_price()
    {
        var fx = await Fixture.CreateAsync();
        var originalWindow = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var newWindow = await fx.SeedAvailabilityAsync(Now.AddDays(4), Now.AddDays(4).AddHours(1), "Online");
        var booked = await BookAndPayAsync(fx, originalWindow);

        await SetPriceViaApiAsync(fx, fx.DietitianId, 90m, "USD");
        var withNewPrice = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None, booked.AppointmentId);
        Assert.Equal(MealPlanOutcome.Success, withNewPrice.Outcome);
        Assert.Equal(55m, withNewPrice.Value!.ConsultationPrice);
        Assert.Equal(27.50m, withNewPrice.Value.RequiredDepositAmount);

        await SetPriceViaApiAsync(fx, fx.DietitianId, null, null);
        var withCleared = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None, booked.AppointmentId);
        Assert.Equal(MealPlanOutcome.Success, withCleared.Outcome);
        Assert.Contains(withCleared.Value!.Items, item => item.AvailabilityId == newWindow);
        Assert.Equal(55m, withCleared.Value.ConsultationPrice);
        Assert.Equal("USD", withCleared.Value.ConsultationCurrency);

        var result = await fx.CreateService().RescheduleAsync(
            fx.UserId,
            booked.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = newWindow, Mode = "Online" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        Assert.Equal(55m, result.Value!.ConsultationPriceSnapshot);
        Assert.Equal("USD", result.Value.ConsultationCurrency);
        Assert.Equal(27.50m, result.Value.RequiredDepositAmount);
        Assert.Equal(27.50m, Assert.Single(await DepositsAsync(fx)).Amount);
    }

    [Fact]
    public async Task Fr067_a_zero_price_in_the_database_is_not_presented_as_bookable()
    {
        var fx = await Fixture.CreateAsync();
        await fx.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        await fx.SetPriceAsync(0m, "USD");

        var listing = await fx.CreateService().ListBookableAsync(fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        var browse = await Browse(fx).ListAsync(fx.UserId, null, CancellationToken.None);
        var pricing = await Pricing(fx).GetAsync(fx.DietitianId, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.InvalidRequest, listing.Outcome);
        Assert.Null(Assert.Single(browse.Value!.Items).ConsultationPrice);
        Assert.False(pricing.Value!.HasPrice);
    }

    // ---- Verification -----------------------------------------------------------------------

    [Fact]
    public async Task Fr067_pending_dietitian_can_set_a_price_that_stays_hidden_and_unbookable_until_verified()
    {
        var fx = await Fixture.CreateAsync();
        var window = await fx.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        await SetVerificationAsync(fx, "Pending");

        var set = await SetPriceViaApiAsync(fx, fx.DietitianId, 60m, "USD");
        Assert.Equal(MealPlanOutcome.Success, set.Outcome);
        Assert.Equal("Pending", set.Value!.VerificationStatus);
        Assert.False(set.Value.VisibleToUsers);
        // Setting a price never changes verification.
        Assert.Equal("Pending", (await DietitianRowAsync(fx)).VerificationStatus);

        var browse = await Browse(fx).ListAsync(fx.UserId, null, CancellationToken.None);
        Assert.DoesNotContain(browse.Value!.Items, item => item.DietitianId == fx.DietitianId);
        var profile = await Browse(fx).GetAsync(fx.UserId, fx.DietitianId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, profile.Outcome);
        var listing = await fx.CreateService().ListBookableAsync(fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, listing.Outcome);
        var create = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest { DietitianId = fx.DietitianId, AvailabilityId = window, Mode = "Online" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, create.Outcome);

        // Once verified (outside this feature), the configured price is visible and used.
        await SetVerificationAsync(fx, "Verified");
        var verified = await Browse(fx).ListAsync(fx.UserId, null, CancellationToken.None);
        var summary = Assert.Single(verified.Value!.Items, item => item.DietitianId == fx.DietitianId);
        Assert.Equal(60m, summary.ConsultationPrice);
        Assert.Equal("USD", summary.ConsultationCurrency);
        var booked = await CreatePendingAsync(fx, window);
        Assert.Equal(60m, booked.ConsultationPriceSnapshot);
        Assert.Equal(30m, booked.RequiredDepositAmount);
        Assert.True((await Pricing(fx).GetAsync(fx.DietitianId, CancellationToken.None)).Value!.VisibleToUsers);
    }

    [Fact]
    public void Fr067_rules_normalise_scale_and_currency_case()
    {
        var usd = ConsultationPriceRules.Validate(80.5m, " usd ");
        Assert.True(usd.Ok);
        Assert.Equal(80.50m, usd.Price);
        Assert.Equal("USD", usd.Currency);

        var cleared = ConsultationPriceRules.Validate(null, null);
        Assert.True(cleared.Clears);

        var lbp = ConsultationPriceRules.Validate(2_000_000.00m, "LBP");
        Assert.True(lbp.Ok);
        Assert.Equal(2_000_000m, lbp.Price);
    }
}
