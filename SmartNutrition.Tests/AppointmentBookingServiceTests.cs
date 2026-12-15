using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

public sealed partial class AppointmentBookingServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Regular_user_can_list_bookable_online_and_inperson_windows()
    {
        var fx = await Fixture.CreateAsync();
        await fx.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "InPerson");
        await fx.SeedAvailabilityAsync(Now.AddDays(3), Now.AddDays(3).AddHours(1), "Either");

        var online = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, online.Outcome);
        Assert.Equal(2, online.Value!.Items.Count); // Online + Either
        Assert.Equal(27.50m, online.Value.RequiredDepositAmount);
        Assert.True(online.Value.OffersOnline);
        Assert.True(online.Value.OffersInPerson);

        var inPerson = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "InPerson", CancellationToken.None);
        Assert.Equal(2, inPerson.Value!.Items.Count); // InPerson + Either
    }

    [Fact]
    public async Task Fr064_persists_mode_and_exposes_type_specific_consultation_details()
    {
        var fx = await Fixture.CreateAsync();
        await fx.AttachClinicAsync("Clinic Street 12");

        var onlineId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        var inPersonId = await fx.SeedAvailabilityAsync(
            Now.AddDays(2), Now.AddDays(2).AddHours(1), "InPerson");

        var online = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = onlineId,
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, online.Outcome);
        Assert.Equal("Online", online.Value!.Mode);
        Assert.Equal("Online consultation", online.Value.ConsultationDetail);
        Assert.Null(online.Value.ClinicAddress);

        var inPerson = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = inPersonId,
                Mode = "InPerson",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, inPerson.Outcome);
        Assert.Equal("InPerson", inPerson.Value!.Mode);
        Assert.Equal("Clinic Street 12", inPerson.Value.ClinicAddress);
        Assert.Contains("In-person consultation", inPerson.Value.ConsultationDetail);

        var mine = await fx.CreateService().GetMineAsync(
            fx.UserId, inPerson.Value.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, mine.Outcome);
        Assert.Equal("InPerson", mine.Value!.Mode);
        Assert.Equal("Clinic Street 12", mine.Value.ClinicAddress);

        var dietitian = await fx.CreateService().GetForDietitianAsync(
            fx.DietitianId, inPerson.Value.AppointmentId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, dietitian.Outcome);
        Assert.Equal("InPerson", dietitian.Value!.Mode);
        Assert.Equal(fx.UserId, dietitian.Value.ClientUserId);

        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await fx.CreateService().GetForDietitianAsync(
                fx.DietitianId, Guid.NewGuid(), CancellationToken.None)).Outcome);

        var otherDietitian = Guid.NewGuid();
        await fx.SeedDietitianAsync(otherDietitian, "Other Dietitian");
        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await fx.CreateService().GetForDietitianAsync(
                otherDietitian, inPerson.Value.AppointmentId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.NotDietitian,
            (await fx.CreateService().GetForDietitianAsync(
                fx.UserId, inPerson.Value.AppointmentId, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Fr064_rejects_appointment_type_not_offered_by_dietitian()
    {
        var fx = await Fixture.CreateAsync();
        await fx.SetOffersAsync(offersOnline: true, offersInPerson: false);
        var availabilityId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Either");

        var rejected = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "InPerson", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, rejected.Outcome);

        var created = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "InPerson",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, created.Outcome);

        var online = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, online.Outcome);
        Assert.True(online.Value!.OffersOnline);
        Assert.False(online.Value.OffersInPerson);
    }

    [Fact]
    public async Task Successful_booking_with_isolated_test_deposit_reaches_Booked()
    {
        var fx = await Fixture.CreateAsync();
        var availabilityId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");

        var created = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "Online",
                IdempotencyKey = "book-1",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, created.Outcome);
        Assert.Equal("PendingDeposit", created.Value!.Status);
        Assert.Equal(27.50m, created.Value.RequiredDepositAmount);

        var paid = await fx.CreateService().PayDepositAsync(
            fx.UserId,
            created.Value.AppointmentId,
            new PayAppointmentDepositRequest { Method = "Card", IsolatedTestSettle = true },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, paid.Outcome);
        Assert.Equal("Booked", paid.Value!.Status);
        Assert.True(paid.Value.IsolatedTestDeposit);
        Assert.Equal("Succeeded", paid.Value.PaymentStatus);

        var bookable = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.DoesNotContain(bookable.Value!.Items, item => item.AvailabilityId == availabilityId);

        var mine = await fx.CreateService().ListMineAsync(fx.UserId, CancellationToken.None);
        Assert.Contains(mine.Value!.Items, item =>
            item.AppointmentId == created.Value.AppointmentId && item.Status == "Booked");
    }

    [Fact]
    public async Task Idempotent_create_and_duplicate_deposit_do_not_double_book()
    {
        var fx = await Fixture.CreateAsync();
        var availabilityId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");

        var first = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "Online",
                IdempotencyKey = "same-key",
            },
            CancellationToken.None);
        var second = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "Online",
                IdempotencyKey = "same-key",
            },
            CancellationToken.None);
        Assert.Equal(first.Value!.AppointmentId, second.Value!.AppointmentId);

        var paid1 = await fx.CreateService().PayDepositAsync(
            fx.UserId,
            first.Value.AppointmentId,
            new PayAppointmentDepositRequest { Method = "Whish", IsolatedTestSettle = true },
            CancellationToken.None);
        var paid2 = await fx.CreateService().PayDepositAsync(
            fx.UserId,
            first.Value.AppointmentId,
            new PayAppointmentDepositRequest { Method = "Whish", IsolatedTestSettle = true },
            CancellationToken.None);
        Assert.Equal("Booked", paid1.Value!.Status);
        Assert.Equal("Booked", paid2.Value!.Status);

        await using var db = fx.CreateContext();
        Assert.Equal(1, await db.Appointments.CountAsync());
        Assert.Equal(1, await db.Payments.CountAsync(item => item.Status == "Succeeded"));
    }

    [Fact]
    public async Task Rejects_removed_past_wrong_mode_other_dietitian_and_invalid_method()
    {
        var fx = await Fixture.CreateAsync();
        var other = await Fixture.CreateAsync();
        var removed = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online", status: "Removed");
        var past = await fx.SeedAvailabilityAsync(
            Now.AddHours(-2), Now.AddHours(-1), "Online");
        var onlineOnly = await fx.SeedAvailabilityAsync(
            Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var foreign = await other.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");

        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await fx.CreateService().CreateAsync(
                fx.UserId,
                new CreateAppointmentBookingRequest
                {
                    DietitianId = fx.DietitianId,
                    AvailabilityId = removed,
                    Mode = "Online",
                },
                CancellationToken.None)).Outcome);

        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await fx.CreateService().CreateAsync(
                fx.UserId,
                new CreateAppointmentBookingRequest
                {
                    DietitianId = fx.DietitianId,
                    AvailabilityId = past,
                    Mode = "Online",
                },
                CancellationToken.None)).Outcome);

        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await fx.CreateService().CreateAsync(
                fx.UserId,
                new CreateAppointmentBookingRequest
                {
                    DietitianId = fx.DietitianId,
                    AvailabilityId = onlineOnly,
                    Mode = "InPerson",
                },
                CancellationToken.None)).Outcome);

        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await fx.CreateService().CreateAsync(
                fx.UserId,
                new CreateAppointmentBookingRequest
                {
                    DietitianId = fx.DietitianId,
                    AvailabilityId = foreign,
                    Mode = "Online",
                },
                CancellationToken.None)).Outcome);

        var ok = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = onlineOnly,
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(
            MealPlanOutcome.InvalidRequest,
            (await fx.CreateService().PayDepositAsync(
                fx.UserId,
                ok.Value!.AppointmentId,
                new PayAppointmentDepositRequest { Method = "Cash", IsolatedTestSettle = true },
                CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Concurrent_style_second_booking_of_same_window_conflicts()
    {
        var fx = await Fixture.CreateAsync();
        var availabilityId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Either");

        var first = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, first.Outcome);

        var otherUser = Guid.NewGuid();
        await fx.SeedRegularUserAsync(otherUser, "Other User");
        var second = await fx.CreateService().CreateAsync(
            otherUser,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "InPerson",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, second.Outcome);
    }

    [Fact]
    public async Task Bookable_list_excludes_open_windows_overlapping_booked_or_pending_deposit()
    {
        var fx = await Fixture.CreateAsync();
        var freeId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        var bookedOverlapId = await fx.SeedAvailabilityAsync(
            Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var pendingOverlapId = await fx.SeedAvailabilityAsync(
            Now.AddDays(3), Now.AddDays(3).AddHours(1), "Online");
        var cancelledOverlapId = await fx.SeedAvailabilityAsync(
            Now.AddDays(4), Now.AddDays(4).AddHours(1), "Online");
        var touchingAfterId = await fx.SeedAvailabilityAsync(
            Now.AddDays(5).AddHours(1), Now.AddDays(5).AddHours(2), "Online");

        await fx.SeedAppointmentAsync(
            Now.AddDays(2), Now.AddDays(2).AddHours(1), "Booked");
        await fx.SeedAppointmentAsync(
            Now.AddDays(3).AddMinutes(10), Now.AddDays(3).AddMinutes(50), "PendingDeposit");
        await fx.SeedAppointmentAsync(
            Now.AddDays(4), Now.AddDays(4).AddHours(1), "Cancelled");
        await fx.SeedAppointmentAsync(
            Now.AddDays(5), Now.AddDays(5).AddHours(1), "Booked");

        var list = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, list.Outcome);
        var ids = list.Value!.Items.Select(item => item.AvailabilityId).ToHashSet();
        Assert.Contains(freeId, ids);
        Assert.Contains(cancelledOverlapId, ids);
        Assert.Contains(touchingAfterId, ids);
        Assert.DoesNotContain(bookedOverlapId, ids);
        Assert.DoesNotContain(pendingOverlapId, ids);
    }

    [Fact]
    public async Task Successful_booking_removes_slot_from_subsequent_bookable_queries()
    {
        var fx = await Fixture.CreateAsync();
        var availabilityId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Either");

        var before = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Contains(before.Value!.Items, item => item.AvailabilityId == availabilityId);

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
        Assert.Equal("PendingDeposit", created.Value!.Status);

        var after = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.DoesNotContain(after.Value!.Items, item => item.AvailabilityId == availabilityId);

        Assert.Equal(
            MealPlanOutcome.Conflict,
            (await fx.CreateService().CreateAsync(
                fx.UserId,
                new CreateAppointmentBookingRequest
                {
                    DietitianId = fx.DietitianId,
                    AvailabilityId = availabilityId,
                    Mode = "Online",
                },
                CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Other_dietitian_appointments_do_not_block_this_dietitian_windows()
    {
        var fx = await Fixture.CreateAsync();
        var availabilityId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");

        var otherDietitian = Guid.NewGuid();
        await fx.SeedDietitianAsync(otherDietitian, "Other Dietitian");
        await fx.SeedAppointmentAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Booked", otherDietitian);

        var list = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Contains(list.Value!.Items, item => item.AvailabilityId == availabilityId);
    }

    [Fact]
    public async Task Bookable_list_keeps_online_and_inperson_mode_filters_independent()
    {
        var fx = await Fixture.CreateAsync();
        var onlineId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        var inPersonId = await fx.SeedAvailabilityAsync(
            Now.AddDays(2), Now.AddDays(2).AddHours(1), "InPerson");

        var online = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Contains(online.Value!.Items, item => item.AvailabilityId == onlineId);
        Assert.DoesNotContain(online.Value.Items, item => item.AvailabilityId == inPersonId);

        var inPerson = await fx.CreateService().ListBookableAsync(
            fx.UserId, fx.DietitianId, "InPerson", CancellationToken.None);
        Assert.Contains(inPerson.Value!.Items, item => item.AvailabilityId == inPersonId);
        Assert.DoesNotContain(inPerson.Value.Items, item => item.AvailabilityId == onlineId);
    }

    [Fact]
    public async Task Stale_bookable_selection_is_rejected_when_slot_becomes_occupied()
    {
        var fx = await Fixture.CreateAsync();
        var availabilityId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");

        await fx.SeedAppointmentAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Booked");

        var created = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, created.Outcome);
    }

    [Fact]
    public async Task Dietitian_and_cross_user_access_are_rejected()
    {
        var fx = await Fixture.CreateAsync();
        var availabilityId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        var created = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "Online",
            },
            CancellationToken.None);

        Assert.Equal(
            MealPlanOutcome.NotRegularUser,
            (await fx.CreateService().ListMineAsync(fx.DietitianId, CancellationToken.None)).Outcome);

        var stranger = Guid.NewGuid();
        await fx.SeedRegularUserAsync(stranger, "Stranger");
        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await fx.CreateService().GetMineAsync(
                stranger, created.Value!.AppointmentId, CancellationToken.None)).Outcome);
        Assert.Equal(
            MealPlanOutcome.NotFound,
            (await fx.CreateService().PayDepositAsync(
                stranger,
                created.Value.AppointmentId,
                new PayAppointmentDepositRequest { Method = "OMT", IsolatedTestSettle = true },
                CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Dietitian_inbox_lists_own_bookings_only()
    {
        var fx = await Fixture.CreateAsync();
        var availabilityId = await fx.SeedAvailabilityAsync(
            Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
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

        var inbox = await fx.CreateService().ListForDietitianAsync(fx.DietitianId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, inbox.Outcome);
        Assert.Contains(inbox.Value!.Items, item => item.AppointmentId == created.Value!.AppointmentId);
        Assert.All(inbox.Value.Items, item => Assert.Equal(fx.DietitianId, item.DietitianId));
        Assert.All(inbox.Value.Items, item => Assert.NotNull(item.ClientUserId));

        Assert.Equal(
            MealPlanOutcome.NotDietitian,
            (await fx.CreateService().ListForDietitianAsync(fx.UserId, CancellationToken.None)).Outcome);

        var otherDietitian = Guid.NewGuid();
        await fx.SeedDietitianAsync(otherDietitian, "Other Dietitian");
        var otherInbox = await fx.CreateService().ListForDietitianAsync(otherDietitian, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, otherInbox.Outcome);
        Assert.DoesNotContain(
            otherInbox.Value!.Items,
            item => item.AppointmentId == created.Value!.AppointmentId);
    }

    [Fact]
    public void Deposit_math_matches_half_consultation_price()
    {
        Assert.Equal(27.50m, AppointmentBookingService.DepositOf(55m));
        Assert.Equal(20.00m, AppointmentBookingService.DepositOf(40m));
    }

    [Fact]
    public async Task Pay_without_isolated_flag_is_rejected_when_live_provider_absent()
    {
        var fx = await Fixture.CreateAsync(isolatedDeposits: false);
        var availabilityId = await fx.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        var created = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "Online",
            },
            CancellationToken.None);

        var paid = await fx.CreateService().PayDepositAsync(
            fx.UserId,
            created.Value!.AppointmentId,
            new PayAppointmentDepositRequest { Method = "Card", IsolatedTestSettle = false },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, paid.Outcome);
    }

    private sealed class Fixture : IUserDatabase, ITrustedDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");
        // Shared by every fixture (each still has its own database name), so EF keeps one internal service
        // provider; the root is passed explicitly so contexts with and without the query counter share data.
        private static readonly Microsoft.EntityFrameworkCore.Storage.InMemoryDatabaseRoot _root = new();
        private readonly bool _isolatedDeposits;

        public Guid DietitianId { get; private set; } = Guid.NewGuid();
        public Guid UserId { get; private set; } = Guid.NewGuid();
        public bool IsConfigured => true;

        /// <summary>FR-065 tests: simulate an environment without the trusted connection.</summary>
        public bool TrustedConfigured { get; set; } = true;

        bool ITrustedDatabase.IsConfigured => TrustedConfigured;

        public async Task SetPriceAsync(decimal price, string currency)
        {
            await using var db = CreateContext();
            var dietitian = await db.Dietitians.FirstAsync(item => item.DietitianID == DietitianId);
            dietitian.ConsultationPrice = price;
            dietitian.ConsultationCurrency = currency;
            await db.SaveChangesAsync();
        }

        private Fixture(bool isolatedDeposits) => _isolatedDeposits = isolatedDeposits;

        public static async Task<Fixture> CreateAsync(bool isolatedDeposits = true)
        {
            var fixture = new Fixture(isolatedDeposits);
            await using var db = fixture.CreateContext();
            await db.Database.EnsureCreatedAsync();
            db.Users.Add(new User
            {
                UserID = fixture.DietitianId,
                FullName = "FR063 Demo Dietitian",
                Email = $"{fixture.DietitianId:N}@dietitian.test",
                Role = "Dietitian",
                CreatedAt = Now.UtcDateTime,
            });
            db.Dietitians.Add(new Dietitian
            {
                DietitianID = fixture.DietitianId,
                VerificationStatus = "Verified",
                ConsultationPrice = 55m,
                ConsultationCurrency = "USD",
                OffersOnline = true,
                OffersInPerson = true,
            });
            db.Users.Add(new User
            {
                UserID = fixture.UserId,
                FullName = "FR063 Demo Regular",
                Email = $"{fixture.UserId:N}@user.test",
                Role = "User",
                CreatedAt = Now.UtcDateTime,
            });
            await db.SaveChangesAsync();
            return fixture;
        }

        public async Task SeedRegularUserAsync(Guid userId, string name)
        {
            await using var db = CreateContext();
            if (await db.Users.AnyAsync(item => item.UserID == userId))
            {
                return;
            }

            db.Users.Add(new User
            {
                UserID = userId,
                FullName = name,
                Email = $"{userId:N}@user.test",
                Role = "User",
                CreatedAt = Now.UtcDateTime,
            });
            await db.SaveChangesAsync();
        }

        public async Task SeedDietitianAsync(Guid dietitianId, string name)
        {
            await using var db = CreateContext();
            if (!await db.Users.AnyAsync(item => item.UserID == dietitianId))
            {
                db.Users.Add(new User
                {
                    UserID = dietitianId,
                    FullName = name,
                    Email = $"{dietitianId:N}@dietitian.test",
                    Role = "Dietitian",
                    CreatedAt = Now.UtcDateTime,
                });
            }

            if (!await db.Dietitians.AnyAsync(item => item.DietitianID == dietitianId))
            {
                db.Dietitians.Add(new Dietitian
                {
                    DietitianID = dietitianId,
                    VerificationStatus = "Verified",
                    ConsultationPrice = 55m,
                    ConsultationCurrency = "USD",
                    OffersOnline = true,
                    OffersInPerson = true,
                });
            }

            await db.SaveChangesAsync();
        }

        public async Task AttachClinicAsync(string address)
        {
            await using var db = CreateContext();
            var clinicId = Guid.NewGuid();
            db.Clinics.Add(new Clinic
            {
                ClinicID = clinicId,
                ClinicName = "FR064 Clinic",
                Address = address,
                ManagerUserID = DietitianId,
            });
            var dietitian = await db.Dietitians.FirstAsync(item => item.DietitianID == DietitianId);
            dietitian.ClinicID = clinicId;
            await db.SaveChangesAsync();
        }

        public async Task SetOffersAsync(bool offersOnline, bool offersInPerson)
        {
            await using var db = CreateContext();
            var dietitian = await db.Dietitians.FirstAsync(item => item.DietitianID == DietitianId);
            dietitian.OffersOnline = offersOnline;
            dietitian.OffersInPerson = offersInPerson;
            await db.SaveChangesAsync();
        }

        /// <summary>When set, every query run through the fixture's contexts is counted (list batching tests).</summary>
        public QueryCounter? Queries { get; set; }

        public ApplicationDbContext CreateContext()
        {
            var builder = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_name, _root);
            if (Queries is not null)
            {
                // No compiled-query cache, so each execution is compiled (and counted) again.
                builder.UseMemoryCache(QueryCounter.NoQueryCache).AddInterceptors(Queries);
            }

            return new ApplicationDbContext(builder.Options);
        }

        public AppointmentBookingService CreateService(DateTimeOffset? now = null) =>
            new(
                this,
                this,
                new FixedTimeProvider(now ?? Now),
                new FakeHostEnvironment(_isolatedDeposits ? "Fr060Isolated" : "Production"),
                Options.Create(new AppointmentBookingOptions
                {
                    IsolatedTestDepositsEnabled = _isolatedDeposits,
                }));

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        Task<UserDatabaseScope> ITrustedDatabase.BeginAsync(CancellationToken cancellationToken) =>
            Task.FromResult(UserDatabaseScope.ForTests(CreateContext()));

        public async Task<Guid> SeedAvailabilityAsync(
            DateTimeOffset startsAt,
            DateTimeOffset endsAt,
            string mode,
            string status = "Open")
        {
            var id = Guid.NewGuid();
            await using var db = CreateContext();
            db.DietitianAvailability.Add(new DietitianAvailability
            {
                AvailabilityID = id,
                DietitianID = DietitianId,
                StartsAt = startsAt.UtcDateTime,
                EndsAt = endsAt.UtcDateTime,
                Mode = mode,
                Status = status,
            });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task<Guid> SeedAppointmentAsync(
            DateTimeOffset startsAt,
            DateTimeOffset endsAt,
            string status,
            Guid? dietitianId = null)
        {
            var id = Guid.NewGuid();
            await using var db = CreateContext();
            db.Appointments.Add(new Appointment
            {
                AppointmentID = id,
                UserID = UserId,
                DietitianID = dietitianId ?? DietitianId,
                StartsAt = startsAt.UtcDateTime,
                EndsAt = endsAt.UtcDateTime,
                Mode = "Online",
                Status = status,
                ConsultationPriceSnapshot = 55m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 27.5m,
            });
            await db.SaveChangesAsync();
            return id;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class FakeHostEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "SmartNutrition.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
