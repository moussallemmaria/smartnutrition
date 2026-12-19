using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-072 Dietitian Management Within Clinic: roster, eligible candidates, add and remove, with role, ownership and
/// history preservation checked in the backend. In-memory FR-069 fixture; no database is contacted.
/// </summary>
public sealed class ClinicDietitianTests
{
    private static readonly DateTime Created = DepositPaymentServiceTests.Start.UtcDateTime.AddDays(-30);
    private static readonly DateTime Now = DepositPaymentServiceTests.Start.UtcDateTime;

    private sealed class World
    {
        public DepositPaymentServiceTests.Fx Fx { get; private init; } = null!;
        public Guid AdminId { get; } = Guid.NewGuid();
        public Guid OtherAdminId { get; } = Guid.NewGuid();
        public Guid LonelyAdminId { get; } = Guid.NewGuid();
        public Guid PlatformAdminId { get; } = Guid.NewGuid();
        public Guid ClinicId { get; } = Guid.NewGuid();
        public Guid OtherClinicId { get; } = Guid.NewGuid();

        /// <summary>In clinic A, Verified, no upcoming appointments; has a past appointment, a payment and a client.</summary>
        public Guid HistoryDietitianId { get; } = Guid.NewGuid();
        public Guid HistoryAppointmentId { get; } = Guid.NewGuid();
        public Guid HistoryPaymentId { get; } = Guid.NewGuid();

        /// <summary>Independent, Verified, Dietitian account: the only eligible candidate.</summary>
        public Guid FreeDietitianId { get; } = Guid.NewGuid();
        public Guid PendingDietitianId { get; } = Guid.NewGuid();
        public Guid WrongRoleDietitianId { get; } = Guid.NewGuid();
        public Guid OtherClinicDietitianId { get; } = Guid.NewGuid();

        public ClinicDietitianService Service() => new(Fx, Fx.Clock);
        public ClinicManagementService Clinics() => new(Fx, Fx.Clock);

        public static async Task<World> CreateAsync()
        {
            // Fixture dietitian ("Dietitian", Verified) with a PendingDeposit appointment two days ahead.
            var world = new World { Fx = await DepositPaymentServiceTests.Fx.CreateAsync() };
            await using var db = world.Fx.Context();
            db.Users.AddRange(
                User(world.AdminId, "Clinic Admin A", "ClinicAdmin"),
                User(world.OtherAdminId, "Clinic Admin B", "ClinicAdmin"),
                User(world.LonelyAdminId, "No Clinic Admin", "ClinicAdmin"),
                User(world.PlatformAdminId, "Platform Admin", "Admin"),
                User(world.HistoryDietitianId, "Hana History", "Dietitian"),
                User(world.FreeDietitianId, "Fadi Free", "Dietitian"),
                User(world.PendingDietitianId, "Pia Pending", "Dietitian"),
                User(world.WrongRoleDietitianId, "Walid Wrongrole", "User"),
                User(world.OtherClinicDietitianId, "Omar Otherclinic", "Dietitian"));
            db.Clinics.AddRange(
                new Clinic { ClinicID = world.ClinicId, ClinicName = "Clinic A", Address = "Beirut", ManagerUserID = world.AdminId },
                new Clinic { ClinicID = world.OtherClinicId, ClinicName = "Clinic B", ManagerUserID = world.OtherAdminId });

            var fixture = await db.Dietitians.SingleAsync(item => item.DietitianID == world.Fx.DietitianId);
            fixture.ClinicID = world.ClinicId;
            fixture.Specialization = "Sports nutrition";
            db.Dietitians.AddRange(
                new Dietitian { DietitianID = world.HistoryDietitianId, VerificationStatus = "Verified", ClinicID = world.ClinicId, OffersInPerson = true },
                new Dietitian { DietitianID = world.FreeDietitianId, VerificationStatus = "Verified", Specialization = "Diabetes", OffersOnline = true, OffersInPerson = true },
                new Dietitian { DietitianID = world.PendingDietitianId, VerificationStatus = "Pending" },
                new Dietitian { DietitianID = world.WrongRoleDietitianId, VerificationStatus = "Verified" },
                new Dietitian { DietitianID = world.OtherClinicDietitianId, VerificationStatus = "Verified", ClinicID = world.OtherClinicId });
            db.DietitianLanguages.AddRange(
                new DietitianLanguage { DietitianID = world.FreeDietitianId, LanguageName = "French" },
                new DietitianLanguage { DietitianID = world.FreeDietitianId, LanguageName = "Arabic" });

            // History of the dietitian that will be removed: a completed past appointment, its payment and a client.
            db.Appointments.Add(new Appointment
            {
                AppointmentID = world.HistoryAppointmentId,
                UserID = world.Fx.UserId,
                DietitianID = world.HistoryDietitianId,
                StartsAt = Now.AddDays(-7),
                EndsAt = Now.AddDays(-7).AddHours(1),
                Mode = "InPerson",
                Status = "Completed",
                ConsultationPriceSnapshot = 55m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 27.50m,
                CreatedAt = Created,
            });
            db.Payments.Add(new Payment
            {
                PaymentID = world.HistoryPaymentId,
                UserID = world.Fx.UserId,
                AppointmentID = world.HistoryAppointmentId,
                Amount = 27.50m,
                Currency = "USD",
                Method = "Card",
                Purpose = "AppointmentDeposit",
                Provider = "Simulated",
                ProviderReference = "sim-" + Guid.NewGuid().ToString("N")[..10],
                Status = "Succeeded",
                CreatedAt = Created,
                VerifiedAt = Created.AddMinutes(1),
            });
            db.ClientAssignments.Add(new ClientAssignment { DietitianID = world.HistoryDietitianId, UserID = world.Fx.OtherUserId, AssignedAt = Created, Status = "Active" });
            // A cancelled future appointment does not block removal.
            db.Appointments.Add(new Appointment
            {
                AppointmentID = Guid.NewGuid(),
                UserID = world.Fx.UserId,
                DietitianID = world.HistoryDietitianId,
                StartsAt = Now.AddDays(5),
                EndsAt = Now.AddDays(5).AddHours(1),
                Mode = "Online",
                Status = "Cancelled",
                ConsultationPriceSnapshot = 55m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 27.50m,
                CreatedAt = Created,
            });
            await db.SaveChangesAsync();
            return world;
        }

        private static User User(Guid id, string name, string role) =>
            new() { UserID = id, FullName = name, Email = $"{id:N}@clinic.test", Role = role, CreatedAt = Created };

        public async Task<Guid?> ClinicOfAsync(Guid dietitianId)
        {
            await using var db = Fx.Context();
            return (await db.Dietitians.AsNoTracking().SingleAsync(item => item.DietitianID == dietitianId)).ClinicID;
        }

        public async Task<int> DashboardDietitiansAsync() =>
            (await Clinics().GetAsync(AdminId, ClinicId, CancellationToken.None)).Value!.Overview.DietitianCount;
    }

    // ---- roster and candidates ---------------------------------------------------------------------

    [Fact]
    public async Task The_roster_lists_this_clinics_dietitians_with_professional_details_only()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().ListAsync(world.AdminId, world.ClinicId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal(["Dietitian", "Hana History"], result.Value!.Items.Select(item => item.Name));
        var fixture = result.Value.Items[0];
        Assert.Equal(("Sports nutrition", "Verified", 1), (fixture.Specialization, fixture.VerificationStatus, fixture.UpcomingAppointmentCount));
        Assert.Equal(0, result.Value.Items[1].UpcomingAppointmentCount);
        var json = JsonSerializer.Serialize(result.Value);
        Assert.DoesNotContain("@", json);
        Assert.DoesNotContain("Omar", json);
    }

    [Fact]
    public async Task Only_verified_dietitian_accounts_in_no_clinic_are_candidates()
    {
        var world = await World.CreateAsync();
        var service = world.Service();

        var all = await service.CandidatesAsync(world.AdminId, world.ClinicId, null, CancellationToken.None);
        var match = await service.CandidatesAsync(world.AdminId, world.ClinicId, " fadi ", CancellationToken.None);
        var none = await service.CandidatesAsync(world.AdminId, world.ClinicId, "zz", CancellationToken.None);

        var candidate = Assert.Single(all.Value!.Items);
        Assert.Equal((world.FreeDietitianId, "Fadi Free", "Diabetes"), (candidate.DietitianId, candidate.Name, candidate.Specialization));
        Assert.Equal(["Arabic", "French"], candidate.Languages);
        Assert.False(all.Value.HasMore);
        Assert.Single(match.Value!.Items);
        Assert.Empty(none.Value!.Items);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("LONG")]
    public async Task A_too_short_or_too_long_search_is_refused(string query)
    {
        var world = await World.CreateAsync();
        var longQuery = query == "LONG" ? new string('q', 81) : query;

        var result = await world.Service().CandidatesAsync(world.AdminId, world.ClinicId, longQuery, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey("query"));
    }

    // ---- add ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Adding_an_eligible_dietitian_updates_the_clinic_roster_and_dashboard_count()
    {
        var world = await World.CreateAsync();
        Assert.Equal(2, await world.DashboardDietitiansAsync());

        var result = await world.Service().AddAsync(world.AdminId, world.ClinicId, new AddClinicDietitianRequest { DietitianId = world.FreeDietitianId }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal(ClinicDietitianService.Messages.Added, result.Value!.Message);
        Assert.Contains(result.Value.Items, item => item.DietitianId == world.FreeDietitianId);
        Assert.Equal(world.ClinicId, await world.ClinicOfAsync(world.FreeDietitianId));
        Assert.Equal(3, await world.DashboardDietitiansAsync());
        Assert.Empty((await world.Service().CandidatesAsync(world.AdminId, world.ClinicId, null, CancellationToken.None)).Value!.Items);
    }

    [Fact]
    public async Task Adding_the_same_dietitian_twice_is_a_conflict_and_changes_nothing()
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        var request = new AddClinicDietitianRequest { DietitianId = world.FreeDietitianId };
        await service.AddAsync(world.AdminId, world.ClinicId, request, CancellationToken.None);

        var again = await service.AddAsync(world.AdminId, world.ClinicId, request, CancellationToken.None);

        Assert.Equal((ClinicManagementOutcome.Conflict, ClinicDietitianService.Messages.AlreadyInClinic), (again.Outcome, again.Message));
        Assert.Equal(3, await world.DashboardDietitiansAsync());
    }

    public static TheoryData<string> Unavailable => new() { "other-clinic", "pending", "wrong-role", "unknown", "admin-account", "existing-in-other-clinic-by-other-admin" };

    [Theory]
    [MemberData(nameof(Unavailable))]
    public async Task Ineligible_or_unknown_dietitians_get_the_same_answer_and_nothing_changes(string kind)
    {
        var world = await World.CreateAsync();
        var id = kind switch
        {
            "other-clinic" or "existing-in-other-clinic-by-other-admin" => world.OtherClinicDietitianId,
            "pending" => world.PendingDietitianId,
            "wrong-role" => world.WrongRoleDietitianId,
            "admin-account" => world.AdminId,
            _ => Guid.NewGuid(),
        };

        var result = await world.Service().AddAsync(world.AdminId, world.ClinicId, new AddClinicDietitianRequest { DietitianId = id }, CancellationToken.None);

        Assert.Equal((ClinicManagementOutcome.NotFound, ClinicDietitianService.Messages.NotAvailable), (result.Outcome, result.Message));
        Assert.Equal(2, await world.DashboardDietitiansAsync());
        Assert.Equal(world.OtherClinicId, await world.ClinicOfAsync(world.OtherClinicDietitianId));
        Assert.Null(await world.ClinicOfAsync(world.PendingDietitianId));
    }

    [Fact]
    public async Task A_missing_dietitian_id_is_invalid()
    {
        var world = await World.CreateAsync();

        var empty = await world.Service().AddAsync(world.AdminId, world.ClinicId, new AddClinicDietitianRequest { DietitianId = Guid.Empty }, CancellationToken.None);
        var none = await world.Service().AddAsync(world.AdminId, world.ClinicId, null, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, empty.Outcome);
        Assert.Equal(ClinicManagementOutcome.Invalid, none.Outcome);
        Assert.True(empty.Errors!.ContainsKey("dietitianId"));
    }

    // ---- remove ------------------------------------------------------------------------------------

    [Fact]
    public async Task Removing_keeps_the_account_and_every_historical_record()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().RemoveAsync(world.AdminId, world.ClinicId, world.HistoryDietitianId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal(ClinicDietitianService.Messages.Removed, result.Value!.Message);
        Assert.DoesNotContain(result.Value.Items, item => item.DietitianId == world.HistoryDietitianId);
        Assert.Null(await world.ClinicOfAsync(world.HistoryDietitianId));
        Assert.Equal(1, await world.DashboardDietitiansAsync());

        await using var db = world.Fx.Context();
        var account = await db.Users.AsNoTracking().SingleAsync(item => item.UserID == world.HistoryDietitianId);
        Assert.Equal("Dietitian", account.Role);
        var profile = await db.Dietitians.AsNoTracking().SingleAsync(item => item.DietitianID == world.HistoryDietitianId);
        Assert.Equal(("Verified", true), (profile.VerificationStatus, profile.OffersInPerson));
        var appointment = await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == world.HistoryAppointmentId);
        Assert.Equal(("Completed", world.HistoryDietitianId), (appointment.Status, appointment.DietitianID));
        var payment = await db.Payments.AsNoTracking().SingleAsync(item => item.PaymentID == world.HistoryPaymentId);
        Assert.Equal(("Succeeded", 27.50m, world.HistoryAppointmentId), (payment.Status, payment.Amount, payment.AppointmentID));
        Assert.Equal("Active", (await db.ClientAssignments.AsNoTracking().SingleAsync(item => item.DietitianID == world.HistoryDietitianId)).Status);
        Assert.Equal(2, await db.Appointments.CountAsync(item => item.DietitianID == world.HistoryDietitianId));
    }

    [Fact]
    public async Task A_dietitian_with_upcoming_appointments_is_not_removed_and_nothing_is_cancelled()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().RemoveAsync(world.AdminId, world.ClinicId, world.Fx.DietitianId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(ClinicDietitianService.Messages.HasUpcoming(1), result.Message);
        Assert.Contains("1 upcoming appointment.", result.Message);
        Assert.Equal(world.ClinicId, await world.ClinicOfAsync(world.Fx.DietitianId));
        await using var db = world.Fx.Context();
        Assert.Equal("PendingDeposit", (await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == world.Fx.AppointmentId)).Status);
    }

    [Fact]
    public async Task Once_the_appointment_has_started_the_dietitian_can_be_removed()
    {
        var world = await World.CreateAsync();
        world.Fx.Clock.Set(DepositPaymentServiceTests.Start.AddDays(3));

        var result = await world.Service().RemoveAsync(world.AdminId, world.ClinicId, world.Fx.DietitianId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Null(await world.ClinicOfAsync(world.Fx.DietitianId));
    }

    // ---- BR-105: independent appointments do not block leaving a clinic ---------------------------

    private static async Task AttributeAsync(World world, Guid appointmentId, Guid? clinicId, string attribution)
    {
        await using var db = world.Fx.Context();
        var appointment = await db.Appointments.SingleAsync(item => item.AppointmentID == appointmentId);
        appointment.ClinicID = clinicId;
        appointment.ClinicAttribution = attribution;
        await db.SaveChangesAsync();
    }

    private static async Task<Guid> AddUpcomingAsync(World world, Guid? clinicId, string attribution, string status = "Booked")
    {
        var id = Guid.NewGuid();
        await using var db = world.Fx.Context();
        db.Appointments.Add(new Appointment
        {
            AppointmentID = id,
            UserID = world.Fx.UserId,
            DietitianID = world.Fx.DietitianId,
            StartsAt = Now.AddDays(10),
            EndsAt = Now.AddDays(10).AddHours(1),
            Mode = "Online",
            Status = status,
            ConsultationPriceSnapshot = 40m,
            ConsultationCurrency = "USD",
            RequiredDepositAmount = 20m,
            CreatedAt = Created,
            ClinicID = clinicId,
            ClinicAttribution = attribution,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static async Task<string> SnapshotAsync(World world)
    {
        await using var db = world.Fx.Context();
        var appointments = await db.Appointments.AsNoTracking().OrderBy(item => item.AppointmentID).ToListAsync();
        var payments = await db.Payments.AsNoTracking().OrderBy(item => item.PaymentID).ToListAsync();
        return JsonSerializer.Serialize(new { appointments, payments });
    }

    [Fact]
    public async Task BR105_an_upcoming_appointment_attributed_to_the_clinic_blocks_removal()
    {
        var world = await World.CreateAsync();
        await AttributeAsync(world, world.Fx.AppointmentId, world.ClinicId, DomainRules.ClinicAttributions.Booking);
        var before = await SnapshotAsync(world);

        var result = await world.Service().RemoveAsync(world.AdminId, world.ClinicId, world.Fx.DietitianId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(ClinicDietitianService.Messages.HasUpcoming(1), result.Message);
        Assert.Equal(world.ClinicId, await world.ClinicOfAsync(world.Fx.DietitianId));
        Assert.Equal(before, await SnapshotAsync(world));
    }

    [Fact]
    public async Task BR105_independent_upcoming_appointments_do_not_block_removal_and_stay_unchanged()
    {
        var world = await World.CreateAsync();
        await AttributeAsync(world, world.Fx.AppointmentId, null, DomainRules.ClinicAttributions.Independent);
        var booked = await AddUpcomingAsync(world, null, DomainRules.ClinicAttributions.Independent);
        var before = await SnapshotAsync(world);

        var result = await world.Service().RemoveAsync(world.AdminId, world.ClinicId, world.Fx.DietitianId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Null(await world.ClinicOfAsync(world.Fx.DietitianId));
        // Nothing is cancelled, re-attributed or re-priced: appointments and payments are byte-identical.
        Assert.Equal(before, await SnapshotAsync(world));
        await using var db = world.Fx.Context();
        var row = await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == booked);
        Assert.Equal(("Booked", (Guid?)null, "Independent", 40m, 20m, "USD"),
            (row.Status, row.ClinicID, row.ClinicAttribution, row.ConsultationPriceSnapshot, row.RequiredDepositAmount, row.ConsultationCurrency));
    }

    [Fact]
    public async Task BR105_with_both_kinds_only_clinic_appointments_are_counted_and_removal_is_blocked()
    {
        var world = await World.CreateAsync();
        await AttributeAsync(world, world.Fx.AppointmentId, world.ClinicId, DomainRules.ClinicAttributions.Booking);
        await AddUpcomingAsync(world, null, DomainRules.ClinicAttributions.Independent);
        await AddUpcomingAsync(world, null, DomainRules.ClinicAttributions.Independent, "PendingDeposit");

        var result = await world.Service().RemoveAsync(world.AdminId, world.ClinicId, world.Fx.DietitianId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(ClinicDietitianService.Messages.HasUpcoming(1), result.Message);
        Assert.Equal(world.ClinicId, await world.ClinicOfAsync(world.Fx.DietitianId));
    }

    [Fact]
    public async Task BR105_the_roster_counts_only_appointments_that_block_removal()
    {
        var world = await World.CreateAsync();
        await AttributeAsync(world, world.Fx.AppointmentId, world.ClinicId, DomainRules.ClinicAttributions.Booking);
        await AddUpcomingAsync(world, null, DomainRules.ClinicAttributions.Independent);
        await AddUpcomingAsync(world, null, DomainRules.ClinicAttributions.Independent, "PendingDeposit");

        var row = (await world.Service().ListAsync(world.AdminId, world.ClinicId, CancellationToken.None)).Value!
            .Items.Single(item => item.DietitianId == world.Fx.DietitianId);
        Assert.Equal(1, row.UpcomingAppointmentCount);

        // With only independent bookings left the roster shows none, so the app offers Remove.
        await AttributeAsync(world, world.Fx.AppointmentId, null, DomainRules.ClinicAttributions.Independent);
        row = (await world.Service().ListAsync(world.AdminId, world.ClinicId, CancellationToken.None)).Value!
            .Items.Single(item => item.DietitianId == world.Fx.DietitianId);
        Assert.Equal(0, row.UpcomingAppointmentCount);
    }

    [Theory]
    [InlineData("Unresolved", false)] // legacy row with no clinic recorded
    [InlineData("Booking", true)] // recorded against another clinic
    [InlineData("Independent", true)] // inconsistent row: a clinic is recorded, so it is not exempt
    public async Task BR105_only_appointments_with_no_clinic_and_Independent_attribution_are_exempt(string attribution, bool recordOtherClinic)
    {
        var world = await World.CreateAsync();
        await AttributeAsync(world, world.Fx.AppointmentId, recordOtherClinic ? world.OtherClinicId : null, attribution);

        var result = await world.Service().RemoveAsync(world.AdminId, world.ClinicId, world.Fx.DietitianId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Conflict, result.Outcome);
        Assert.Equal(world.ClinicId, await world.ClinicOfAsync(world.Fx.DietitianId));
    }

    [Fact]
    public async Task BR105_adding_and_removing_membership_never_changes_an_existing_independent_appointment()
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        await AttributeAsync(world, world.Fx.AppointmentId, null, DomainRules.ClinicAttributions.Independent);
        Assert.Equal(ClinicManagementOutcome.Ok, (await service.RemoveAsync(world.AdminId, world.ClinicId, world.Fx.DietitianId, CancellationToken.None)).Outcome);
        var booked = await AddUpcomingAsync(world, null, DomainRules.ClinicAttributions.Independent);
        var before = await SnapshotAsync(world);

        var added = await service.AddAsync(world.AdminId, world.ClinicId, new AddClinicDietitianRequest { DietitianId = world.Fx.DietitianId }, CancellationToken.None);
        Assert.Equal(ClinicManagementOutcome.Ok, added.Outcome);
        Assert.Equal(before, await SnapshotAsync(world));

        var removed = await service.RemoveAsync(world.AdminId, world.ClinicId, world.Fx.DietitianId, CancellationToken.None);
        Assert.Equal(ClinicManagementOutcome.Ok, removed.Outcome);
        Assert.Null(await world.ClinicOfAsync(world.Fx.DietitianId));
        Assert.Equal(before, await SnapshotAsync(world));
        await using var db = world.Fx.Context();
        Assert.Equal((Guid?)null, (await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == booked)).ClinicID);
    }

    [Fact]
    public async Task A_removed_dietitian_can_be_added_again()
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        await service.RemoveAsync(world.AdminId, world.ClinicId, world.HistoryDietitianId, CancellationToken.None);

        Assert.Contains((await service.CandidatesAsync(world.AdminId, world.ClinicId, "hana", CancellationToken.None)).Value!.Items, item => item.DietitianId == world.HistoryDietitianId);
        var again = await service.AddAsync(world.AdminId, world.ClinicId, new AddClinicDietitianRequest { DietitianId = world.HistoryDietitianId }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, again.Outcome);
        Assert.Equal(world.ClinicId, await world.ClinicOfAsync(world.HistoryDietitianId));
    }

    [Fact]
    public async Task Another_clinics_or_an_unknown_dietitian_cannot_be_removed()
    {
        var world = await World.CreateAsync();
        var service = world.Service();

        var other = await service.RemoveAsync(world.AdminId, world.ClinicId, world.OtherClinicDietitianId, CancellationToken.None);
        var unknown = await service.RemoveAsync(world.AdminId, world.ClinicId, Guid.NewGuid(), CancellationToken.None);
        var free = await service.RemoveAsync(world.AdminId, world.ClinicId, world.FreeDietitianId, CancellationToken.None);

        Assert.All(new[] { other, unknown, free }, item => Assert.Equal((ClinicManagementOutcome.NotFound, ClinicDietitianService.Messages.NotInClinic), (item.Outcome, item.Message)));
        Assert.Equal(world.OtherClinicId, await world.ClinicOfAsync(world.OtherClinicDietitianId));
    }

    // ---- roles and ownership -----------------------------------------------------------------------

    public static TheoryData<string> Callers => new() { "user", "dietitian", "admin", "unknown" };

    [Theory]
    [MemberData(nameof(Callers))]
    public async Task Users_dietitians_and_admins_cannot_view_or_change_the_roster(string caller)
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        var id = caller switch
        {
            "user" => world.Fx.UserId,
            "dietitian" => world.FreeDietitianId,
            "admin" => world.PlatformAdminId,
            _ => Guid.NewGuid(),
        };

        var outcomes = new[]
        {
            (await service.ListAsync(id, world.ClinicId, CancellationToken.None)).Outcome,
            (await service.CandidatesAsync(id, world.ClinicId, null, CancellationToken.None)).Outcome,
            (await service.AddAsync(id, world.ClinicId, new AddClinicDietitianRequest { DietitianId = world.FreeDietitianId }, CancellationToken.None)).Outcome,
            (await service.RemoveAsync(id, world.ClinicId, world.HistoryDietitianId, CancellationToken.None)).Outcome,
        };

        Assert.All(outcomes, outcome => Assert.Equal(ClinicManagementOutcome.Forbidden, outcome));
        Assert.Null(await world.ClinicOfAsync(world.FreeDietitianId));
        Assert.Equal(world.ClinicId, await world.ClinicOfAsync(world.HistoryDietitianId));
    }

    [Fact]
    public async Task Another_administrator_and_an_administrator_without_a_clinic_get_not_found()
    {
        var world = await World.CreateAsync();
        var service = world.Service();

        foreach (var admin in new[] { world.OtherAdminId, world.LonelyAdminId })
        {
            Assert.Equal(ClinicManagementOutcome.NotFound, (await service.ListAsync(admin, world.ClinicId, CancellationToken.None)).Outcome);
            Assert.Equal(ClinicManagementOutcome.NotFound, (await service.CandidatesAsync(admin, world.ClinicId, null, CancellationToken.None)).Outcome);
            Assert.Equal(
                ClinicManagementOutcome.NotFound,
                (await service.AddAsync(admin, world.ClinicId, new AddClinicDietitianRequest { DietitianId = world.FreeDietitianId }, CancellationToken.None)).Outcome);
            Assert.Equal(ClinicManagementOutcome.NotFound, (await service.RemoveAsync(admin, world.ClinicId, world.HistoryDietitianId, CancellationToken.None)).Outcome);
        }

        // Administrator A cannot add into or remove from clinic B either.
        Assert.Equal(
            ClinicManagementOutcome.NotFound,
            (await service.AddAsync(world.AdminId, world.OtherClinicId, new AddClinicDietitianRequest { DietitianId = world.FreeDietitianId }, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.RemoveAsync(world.AdminId, world.OtherClinicId, world.OtherClinicDietitianId, CancellationToken.None)).Outcome);
        Assert.Null(await world.ClinicOfAsync(world.FreeDietitianId));
        Assert.Equal(world.ClinicId, await world.ClinicOfAsync(world.HistoryDietitianId));
        Assert.Equal(world.OtherClinicId, await world.ClinicOfAsync(world.OtherClinicDietitianId));
    }

    [Fact]
    public async Task Without_the_trusted_connection_every_call_is_unavailable()
    {
        var world = await World.CreateAsync();
        world.Fx.TrustedConfigured = false;
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Unavailable, (await service.ListAsync(world.AdminId, world.ClinicId, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await service.CandidatesAsync(world.AdminId, world.ClinicId, null, CancellationToken.None)).Outcome);
        Assert.Equal(
            ClinicManagementOutcome.Unavailable,
            (await service.AddAsync(world.AdminId, world.ClinicId, new AddClinicDietitianRequest { DietitianId = world.FreeDietitianId }, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await service.RemoveAsync(world.AdminId, world.ClinicId, world.HistoryDietitianId, CancellationToken.None)).Outcome);
    }

    // ---- HTTP --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_endpoints_enforce_sign_in_role_ownership_and_conflicts()
    {
        var world = await World.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(world.Fx);
        var client = host.GetTestClient();
        async Task<HttpResponseMessage> Send(HttpMethod method, string path, Guid? user, string? json = null) =>
            await client.SendAsync(PaymentEndpointHost.Request(method, path, user, json));
        var roster = $"/api/clinic-admin/clinics/{world.ClinicId}/dietitians";
        var add = $$"""{"dietitianId":"{{world.FreeDietitianId}}"}""";

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, roster, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, roster, world.Fx.UserId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, roster, world.Fx.DietitianId, add)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, roster, world.OtherAdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, roster, world.LonelyAdminId, add)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, roster + "/candidates?query=a", world.AdminId)).StatusCode);

        var list = await Send(HttpMethod.Get, roster, world.AdminId);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("no-store", list.Headers.CacheControl?.ToString() ?? string.Empty);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, roster + "/candidates", world.AdminId)).StatusCode);

        var added = await Send(HttpMethod.Post, roster, world.AdminId, add);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        using (var json = JsonDocument.Parse(await added.Content.ReadAsStringAsync()))
        {
            Assert.Equal(3, json.RootElement.GetProperty("items").GetArrayLength());
        }

        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, roster, world.AdminId, add)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, roster, world.AdminId, $$"""{"dietitianId":"{{world.PendingDietitianId}}"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, roster, world.AdminId, "{}")).StatusCode);

        var blocked = await Send(HttpMethod.Delete, $"{roster}/{world.Fx.DietitianId}", world.AdminId);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("upcoming appointment", await blocked.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Delete, $"{roster}/{world.HistoryDietitianId}", world.AdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Delete, $"{roster}/{world.HistoryDietitianId}", world.AdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Delete, $"{roster}/{world.FreeDietitianId}", world.PlatformAdminId)).StatusCode);

        // FR-071 dashboard and FR-070 payments keep working for the administrator.
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, $"/api/clinic-admin/clinics/{world.ClinicId}", world.AdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/account/payments", world.AdminId)).StatusCode);
    }

    [Fact]
    public void Program_registers_the_service_and_no_migration_is_added()
    {
        var root = RepoRoot();
        Assert.Contains("AddScoped<SmartNutrition.Clinics.ClinicDietitianService>()", File.ReadAllText(Path.Combine(root, "Program.cs")));
        var controller = File.ReadAllText(Path.Combine(root, "Controllers", "ClinicDietitiansController.cs"));
        Assert.Contains("[Authorize]", controller);
        Assert.DoesNotContain("AllowAnonymous", controller);
        // FR-072 added no migration; the only clinic migration is FR-073's appointment ownership.
        Assert.All(
            Directory.GetFiles(Path.Combine(root, "Migrations"), "*Clinic*"),
            file => Assert.True(
                Path.GetFileName(file).StartsWith("20261215122420_AddAppointmentClinicOwnership", StringComparison.Ordinal)
                || Path.GetFileName(file).StartsWith("20261216101325_AddPlatformClinicFees", StringComparison.Ordinal),
                Path.GetFileName(file)));
        // Removal never deletes rows: the service only changes Dietitians.ClinicID.
        var service = File.ReadAllText(Path.Combine(root, "Clinics", "ClinicDietitianService.cs"));
        Assert.DoesNotContain(".Remove(", service);
        Assert.DoesNotContain("ExecuteDelete", service);
        Assert.DoesNotContain("DELETE", service);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SmartNutrition.csproj")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
