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

public sealed class DietitianAvailabilityServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Dietitian_can_list_only_own_open_availability()
    {
        var db = await Fixture.CreateDietitianAsync();
        var mine = await db.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        await db.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online", status: "Removed");
        var other = await Fixture.CreateDietitianAsync();
        await other.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");

        var result = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, result.Outcome);
        var item = Assert.Single(result.Value!.Items);
        Assert.Equal(mine, item.AvailabilityId);
        Assert.Equal("Online", item.Mode);
        Assert.Equal("Open", item.Status);
        Assert.True(item.CanEdit);
        Assert.True(item.CanRemove);
        Assert.False(item.HasBlockingAppointment);
    }

    [Fact]
    public async Task Dietitian_can_create_valid_availability()
    {
        var db = await Fixture.CreateDietitianAsync();
        var starts = Now.AddDays(3);
        var ends = starts.AddHours(1);

        var created = await db.CreateService().CreateAsync(
            db.DietitianId,
            new CreateDietitianAvailabilityRequest
            {
                StartsAt = starts,
                EndsAt = ends,
                Mode = "InPerson",
            },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, created.Outcome);
        Assert.Equal("InPerson", created.Value!.Mode);
        Assert.Equal("Open", created.Value.Status);
        Assert.Equal(starts, created.Value.StartsAt);
        Assert.Equal(ends, created.Value.EndsAt);

        var list = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);
        Assert.Contains(list.Value!.Items, item => item.AvailabilityId == created.Value.AvailabilityId);
    }

    [Fact]
    public async Task Dietitian_can_update_own_open_slot()
    {
        var db = await Fixture.CreateDietitianAsync();
        var id = await db.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        var starts = Now.AddDays(4);
        var ends = starts.AddHours(2);

        var updated = await db.CreateService().UpdateAsync(
            db.DietitianId,
            id,
            new UpdateDietitianAvailabilityRequest
            {
                StartsAt = starts,
                EndsAt = ends,
                Mode = "Either",
            },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, updated.Outcome);
        Assert.Equal("Either", updated.Value!.Mode);
        Assert.Equal(starts, updated.Value.StartsAt);
        Assert.Equal(ends, updated.Value.EndsAt);
    }

    [Fact]
    public async Task Dietitian_can_remove_own_eligible_slot()
    {
        var db = await Fixture.CreateDietitianAsync();
        var id = await db.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");

        var removed = await db.CreateService().RemoveAsync(db.DietitianId, id, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, removed.Outcome);
        Assert.Equal("Removed", removed.Value!.Status);

        var list = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);
        Assert.Empty(list.Value!.Items);

        var again = await db.CreateService().RemoveAsync(db.DietitianId, id, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, again.Outcome);
    }

    [Fact]
    public async Task Controller_rejects_unauthenticated_requests()
    {
        var db = await Fixture.CreateDietitianAsync();
        var controller = new DietitianAvailabilityController(
            db.CreateService(),
            NullLogger<DietitianAvailabilityController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity()),
                },
            },
        };

        var result = await controller.List(
            from: null,
            to: null,
            includeRemoved: false,
            cancellationToken: CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task Regular_user_is_rejected()
    {
        var regular = await Fixture.CreateCallerAsync("User");
        var result = await regular.CreateService().ListAsync(
            regular.CallerId, null, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotDietitian, result.Outcome);
    }

    [Fact]
    public async Task Dietitian_cannot_list_or_mutate_another_dietitian_slot()
    {
        var owner = await Fixture.CreateDietitianAsync();
        var slotId = await owner.SeedAvailabilityAsync(
            Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        var stranger = await Fixture.CreateDietitianAsync();

        var list = await stranger.CreateService().ListAsync(
            stranger.DietitianId, null, CancellationToken.None);
        Assert.Empty(list.Value!.Items);

        var update = await stranger.CreateService().UpdateAsync(
            stranger.DietitianId,
            slotId,
            new UpdateDietitianAvailabilityRequest
            {
                StartsAt = Now.AddDays(5),
                EndsAt = Now.AddDays(5).AddHours(1),
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, update.Outcome);

        var remove = await stranger.CreateService().RemoveAsync(
            stranger.DietitianId, slotId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, remove.Outcome);

        await using var context = owner.CreateContext();
        var row = Assert.Single(context.DietitianAvailability.Where(item => item.AvailabilityID == slotId));
        Assert.Equal("Open", row.Status);
        Assert.Equal(owner.DietitianId, row.DietitianID);
    }

    [Fact]
    public async Task Invalid_ranges_and_past_slots_are_rejected()
    {
        var db = await Fixture.CreateDietitianAsync();

        var inverted = await db.CreateService().CreateAsync(
            db.DietitianId,
            new CreateDietitianAvailabilityRequest
            {
                StartsAt = Now.AddDays(2).AddHours(2),
                EndsAt = Now.AddDays(2),
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, inverted.Outcome);

        var past = await db.CreateService().CreateAsync(
            db.DietitianId,
            new CreateDietitianAvailabilityRequest
            {
                StartsAt = Now.AddHours(-2),
                EndsAt = Now.AddHours(-1),
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, past.Outcome);

        var badMode = await db.CreateService().CreateAsync(
            db.DietitianId,
            new CreateDietitianAvailabilityRequest
            {
                StartsAt = Now.AddDays(1),
                EndsAt = Now.AddDays(1).AddHours(1),
                Mode = "Phone",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, badMode.Outcome);
    }

    [Fact]
    public async Task Overlapping_open_availability_is_rejected()
    {
        var db = await Fixture.CreateDietitianAsync();
        await db.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(2), "Online");

        var overlap = await db.CreateService().CreateAsync(
            db.DietitianId,
            new CreateDietitianAvailabilityRequest
            {
                StartsAt = Now.AddDays(1).AddMinutes(30),
                EndsAt = Now.AddDays(1).AddHours(3),
                Mode = "Online",
            },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Conflict, overlap.Outcome);
    }

    [Fact]
    public async Task Booked_appointment_blocks_edit_and_remove_without_mutating_appointment()
    {
        var db = await Fixture.CreateDietitianAsync();
        var starts = Now.AddDays(2);
        var ends = starts.AddHours(1);
        var slotId = await db.SeedAvailabilityAsync(starts, ends, "Online");
        var appointmentId = await db.SeedBlockingAppointmentAsync(starts.AddMinutes(15), ends.AddMinutes(-15));

        var update = await db.CreateService().UpdateAsync(
            db.DietitianId,
            slotId,
            new UpdateDietitianAvailabilityRequest
            {
                StartsAt = Now.AddDays(6),
                EndsAt = Now.AddDays(6).AddHours(1),
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, update.Outcome);

        var remove = await db.CreateService().RemoveAsync(db.DietitianId, slotId, CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Conflict, remove.Outcome);

        var list = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);
        var item = Assert.Single(list.Value!.Items);
        Assert.True(item.HasBlockingAppointment);
        Assert.False(item.CanEdit);
        Assert.False(item.CanRemove);

        await using var context = db.CreateContext();
        var appointment = Assert.Single(context.Appointments);
        Assert.Equal(appointmentId, appointment.AppointmentID);
        Assert.Equal("Booked", appointment.Status);
        Assert.Equal(starts.AddMinutes(15).UtcDateTime, appointment.StartsAt);
        Assert.Equal("Open", Assert.Single(context.DietitianAvailability).Status);
    }

    [Fact]
    public async Task Mode_respects_offers_online_and_in_person_flags()
    {
        var db = await Fixture.CreateDietitianAsync(offersOnline: true, offersInPerson: false);

        var online = await db.CreateService().CreateAsync(
            db.DietitianId,
            new CreateDietitianAvailabilityRequest
            {
                StartsAt = Now.AddDays(1),
                EndsAt = Now.AddDays(1).AddHours(1),
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, online.Outcome);

        var inPerson = await db.CreateService().CreateAsync(
            db.DietitianId,
            new CreateDietitianAvailabilityRequest
            {
                StartsAt = Now.AddDays(2),
                EndsAt = Now.AddDays(2).AddHours(1),
                Mode = "InPerson",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.InvalidRequest, inPerson.Outcome);
    }

    [Fact]
    public async Task Missing_availability_id_is_not_found()
    {
        var db = await Fixture.CreateDietitianAsync();
        var missing = await db.CreateService().UpdateAsync(
            db.DietitianId,
            Guid.NewGuid(),
            new UpdateDietitianAvailabilityRequest
            {
                StartsAt = Now.AddDays(1),
                EndsAt = Now.AddDays(1).AddHours(1),
                Mode = "Online",
            },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.NotFound, missing.Outcome);
    }

    [Fact]
    public async Task Clinic_independent_dietitian_can_manage_without_clinic_row()
    {
        var db = await Fixture.CreateDietitianAsync();
        var created = await db.CreateService().CreateAsync(
            db.DietitianId,
            new CreateDietitianAvailabilityRequest
            {
                StartsAt = Now.AddDays(1),
                EndsAt = Now.AddDays(1).AddHours(1),
                Mode = "Online",
            },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, created.Outcome);
        Assert.Null(created.Value!.ClinicName);
        Assert.Null(created.Value.ClinicAddress);
    }

    [Fact]
    public async Task Clinic_linked_dietitian_surfaces_clinic_on_slots()
    {
        var db = await Fixture.CreateDietitianAsync(withClinic: true);
        var id = await db.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "InPerson");

        var list = await db.CreateService().ListAsync(db.DietitianId, null, CancellationToken.None);
        var item = Assert.Single(list.Value!.Items);
        Assert.Equal(id, item.AvailabilityId);
        Assert.Equal("FR062 Demo Clinic", item.ClinicName);
        Assert.Equal("Beirut", item.ClinicAddress);
    }

    private sealed class Fixture : IUserDatabase
    {
        private readonly string _name = Guid.NewGuid().ToString("N");

        public Guid DietitianId { get; private set; } = Guid.NewGuid();
        public Guid CallerId => DietitianId;
        public bool IsConfigured => true;

        public static async Task<Fixture> CreateDietitianAsync(
            bool offersOnline = true,
            bool offersInPerson = true,
            bool withClinic = false)
        {
            var fixture = new Fixture();
            await using var db = fixture.CreateContext();
            await db.Database.EnsureCreatedAsync();
            Guid? clinicId = null;
            if (withClinic)
            {
                clinicId = Guid.NewGuid();
                var managerId = Guid.NewGuid();
                db.Users.Add(new User
                {
                    UserID = managerId,
                    FullName = "Clinic Manager",
                    Email = $"{managerId:N}@manager.test",
                    Role = "ClinicAdmin",
                    CreatedAt = Now.UtcDateTime,
                });
                db.Clinics.Add(new Clinic
                {
                    ClinicID = clinicId.Value,
                    ClinicName = "FR062 Demo Clinic",
                    Address = "Beirut",
                    ManagerUserID = managerId,
                });
            }

            db.Users.Add(new User
            {
                UserID = fixture.DietitianId,
                FullName = "FR062 Demo Dietitian",
                Email = $"{fixture.DietitianId:N}@dietitian.test",
                Role = "Dietitian",
                CreatedAt = Now.UtcDateTime,
            });
            db.Dietitians.Add(new Dietitian
            {
                DietitianID = fixture.DietitianId,
                VerificationStatus = "Verified",
                Specialization = "Sports Nutrition",
                OffersOnline = offersOnline,
                OffersInPerson = offersInPerson,
                ClinicID = clinicId,
            });
            await db.SaveChangesAsync();
            return fixture;
        }

        public static async Task<Fixture> CreateCallerAsync(string role)
        {
            var fixture = new Fixture();
            await using var db = fixture.CreateContext();
            await db.Database.EnsureCreatedAsync();
            db.Users.Add(new User
            {
                UserID = fixture.DietitianId,
                FullName = $"Caller {role}",
                Email = $"{fixture.DietitianId:N}@caller.test",
                Role = role,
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

        public DietitianAvailabilityService CreateService() =>
            new(this, new FixedTimeProvider(Now));

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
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

        public async Task<Guid> SeedBlockingAppointmentAsync(DateTimeOffset startsAt, DateTimeOffset endsAt)
        {
            var id = Guid.NewGuid();
            await using var db = CreateContext();
            db.Appointments.Add(new Appointment
            {
                AppointmentID = id,
                UserID = Guid.NewGuid(),
                DietitianID = DietitianId,
                StartsAt = startsAt.UtcDateTime,
                EndsAt = endsAt.UtcDateTime,
                Mode = "Online",
                Status = "Booked",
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
}
