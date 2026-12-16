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
/// FR-071 Clinic Management: the clinic administrator's clinics, dashboard overview and clinic information edits,
/// with role and ownership enforced in the backend. Runs on the in-memory FR-069 fixture; no database is contacted.
/// </summary>
public sealed class ClinicManagementTests
{
    private static readonly DateTime Created = DepositPaymentServiceTests.Start.UtcDateTime.AddDays(-30);
    private static readonly DateTime Now = DepositPaymentServiceTests.Start.UtcDateTime;

    private sealed class World
    {
        public DepositPaymentServiceTests.Fx Fx { get; private init; } = null!;
        public Guid AdminId { get; } = Guid.NewGuid();
        public Guid OtherAdminId { get; } = Guid.NewGuid();
        public Guid LonelyAdminId { get; } = Guid.NewGuid();
        public Guid TwoClinicAdminId { get; } = Guid.NewGuid();
        public Guid PlatformAdminId { get; } = Guid.NewGuid();
        public Guid ManagerWithUserRoleId { get; } = Guid.NewGuid();
        public Guid ClinicId { get; } = Guid.NewGuid();
        public Guid OtherClinicId { get; } = Guid.NewGuid();
        public Guid DriftClinicId { get; } = Guid.NewGuid();
        public Guid SecondDietitianId { get; } = Guid.NewGuid();
        public Guid OtherClinicDietitianId { get; } = Guid.NewGuid();
        public Guid AssignedOnlyClientId { get; } = Guid.NewGuid();
        public Guid OtherClinicClientId { get; } = Guid.NewGuid();

        public ClinicManagementService Service() => new(Fx, Fx.Clock);

        public static async Task<World> CreateAsync()
        {
            // The fixture's dietitian (Verified) and its PendingDeposit appointment two days ahead.
            var world = new World { Fx = await DepositPaymentServiceTests.Fx.CreateAsync() };
            await using var db = world.Fx.Context();
            db.Users.AddRange(
                User(world.AdminId, "ClinicAdmin"),
                User(world.OtherAdminId, "ClinicAdmin"),
                User(world.LonelyAdminId, "ClinicAdmin"),
                User(world.TwoClinicAdminId, "ClinicAdmin"),
                User(world.PlatformAdminId, "Admin"),
                User(world.ManagerWithUserRoleId, "User"),
                User(world.SecondDietitianId, "Dietitian"),
                User(world.OtherClinicDietitianId, "Dietitian"),
                new User { UserID = world.AssignedOnlyClientId, FullName = "Amal Assigned", Email = "amal@user.test", Role = "User", CreatedAt = Created },
                new User { UserID = world.OtherClinicClientId, FullName = "Bassel Elsewhere", Email = "bassel@user.test", Role = "User", CreatedAt = Created });
            db.ClientAssignments.AddRange(
                new ClientAssignment { DietitianID = world.SecondDietitianId, UserID = world.AssignedOnlyClientId, AssignedAt = Created, Status = "Active" },
                new ClientAssignment { DietitianID = world.OtherClinicDietitianId, UserID = world.OtherClinicClientId, AssignedAt = Created, Status = "Active" });
            db.Clinics.AddRange(
                new Clinic { ClinicID = world.ClinicId, ClinicName = "Clinic A", Address = "Beirut", ManagerUserID = world.AdminId },
                new Clinic { ClinicID = world.OtherClinicId, ClinicName = "Clinic B", Address = "Jounieh", ManagerUserID = world.OtherAdminId },
                new Clinic { ClinicID = Guid.NewGuid(), ClinicName = "Zahle Branch", ManagerUserID = world.TwoClinicAdminId },
                new Clinic { ClinicID = Guid.NewGuid(), ClinicName = "Byblos Branch", ManagerUserID = world.TwoClinicAdminId },
                // A data mistake: this clinic names a manager whose stored role is User. It must not be manageable.
                new Clinic { ClinicID = world.DriftClinicId, ClinicName = "Drift Clinic", ManagerUserID = world.ManagerWithUserRoleId });

            var fixtureDietitian = await db.Dietitians.SingleAsync(item => item.DietitianID == world.Fx.DietitianId);
            fixtureDietitian.ClinicID = world.ClinicId;
            db.Dietitians.AddRange(
                new Dietitian { DietitianID = world.SecondDietitianId, VerificationStatus = "Pending", ClinicID = world.ClinicId },
                new Dietitian { DietitianID = world.OtherClinicDietitianId, VerificationStatus = "Verified", ClinicID = world.OtherClinicId });

            // FR-073: ownership is the clinic recorded on each appointment. Clinic A: 3 upcoming Booked appointments
            // count (one by a dietitian who has since moved to clinic B); past, cancelled and pending ones do not.
            db.Appointments.AddRange(
                Appointment(world.Fx.DietitianId, "Booked", Now.AddDays(1), world.ClinicId),
                Appointment(world.SecondDietitianId, "Booked", Now.AddHours(3), world.ClinicId),
                Appointment(world.Fx.DietitianId, "Booked", Now.AddDays(-1), world.ClinicId),
                Appointment(world.Fx.DietitianId, "Cancelled", Now.AddDays(4), world.ClinicId),
                Appointment(world.Fx.DietitianId, "Completed", Now.AddDays(-3), world.ClinicId),
                // Former dietitian of clinic A, now in clinic B: still clinic A's appointment.
                Appointment(world.OtherClinicDietitianId, "Booked", Now.AddDays(6), world.ClinicId),
                // Clinic B.
                Appointment(world.OtherClinicDietitianId, "Booked", Now.AddDays(2), world.OtherClinicId),
                Appointment(world.OtherClinicDietitianId, "Booked", Now.AddDays(3), world.OtherClinicId),
                // Booked before ownership was recorded (Unresolved): belongs to no clinic, although the dietitian
                // is in clinic A now. Before FR-073 this was counted for clinic A.
                Appointment(world.Fx.DietitianId, "Booked", Now.AddDays(5), null),
                // A deleted (anonymised) client's appointment in clinic A: no account, never listed.
                Anonymised(world.Fx.DietitianId, Now.AddDays(-10), world.ClinicId));
            await db.SaveChangesAsync();
            return world;

            Appointment Appointment(Guid dietitianId, string status, DateTime starts, Guid? clinicId) => new()
            {
                AppointmentID = Guid.NewGuid(),
                UserID = world.Fx.UserId,
                DietitianID = dietitianId,
                StartsAt = starts,
                EndsAt = starts.AddHours(1),
                Mode = "Online",
                Status = status,
                ConsultationPriceSnapshot = 55m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 27.50m,
                CreatedAt = Created,
                ClinicID = clinicId,
                ClinicAttribution = clinicId is null ? "Unresolved" : "Booking",
            };
        }

        private static Appointment Anonymised(Guid dietitianId, DateTime starts, Guid clinicId) => new()
        {
            AppointmentID = Guid.NewGuid(),
            UserID = null,
            DietitianID = dietitianId,
            StartsAt = starts,
            EndsAt = starts.AddHours(1),
            Mode = "Online",
            Status = "Completed",
            ConsultationPriceSnapshot = 55m,
            ConsultationCurrency = "USD",
            RequiredDepositAmount = 27.50m,
            CreatedAt = Created,
            ClinicID = clinicId,
            ClinicAttribution = "Booking",
        };

        private static User User(Guid id, string role) =>
            new() { UserID = id, FullName = $"{role} {id:N}"[..20], Email = $"{id:N}@clinic.test", Role = role, CreatedAt = Created };

        public async Task<Clinic> ClinicAsync(Guid clinicId)
        {
            await using var db = Fx.Context();
            return await db.Clinics.AsNoTracking().SingleAsync(item => item.ClinicID == clinicId);
        }
    }

    // ---- list and dashboard ------------------------------------------------------------------------

    [Fact]
    public async Task A_clinic_administrator_lists_only_their_own_clinic()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().ListAsync(world.AdminId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var clinic = Assert.Single(result.Value!.Clinics);
        Assert.Equal((world.ClinicId, "Clinic A", "Beirut"), (clinic.ClinicId, clinic.Name, clinic.Address));
    }

    [Fact]
    public async Task An_administrator_without_a_clinic_gets_an_empty_list_not_an_error()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().ListAsync(world.LonelyAdminId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Empty(result.Value!.Clinics);
    }

    [Fact]
    public async Task An_administrator_of_two_clinics_gets_both_in_name_order()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().ListAsync(world.TwoClinicAdminId, CancellationToken.None);

        Assert.Equal(["Byblos Branch", "Zahle Branch"], result.Value!.Clinics.Select(item => item.Name));
    }

    [Fact]
    public async Task The_dashboard_counts_only_this_clinics_dietitians_and_upcoming_booked_appointments()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().GetAsync(world.AdminId, world.ClinicId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var dashboard = result.Value!;
        Assert.Equal((world.ClinicId, "Clinic A", "Beirut"), (dashboard.Clinic.ClinicId, dashboard.Clinic.Name, dashboard.Clinic.Address));
        Assert.Equal(2, dashboard.Overview.DietitianCount);
        Assert.Equal(1, dashboard.Overview.VerifiedDietitianCount);
        // FR-073: recorded ownership. The former dietitian's booking counts; the Unresolved booking and the
        // fixture's own (Unresolved, PendingDeposit) appointment do not.
        Assert.Equal(3, dashboard.Overview.UpcomingBookedAppointmentCount);
        Assert.Equal(Now, dashboard.Overview.AsOf);
    }

    [Fact]
    public async Task The_dashboard_of_a_clinic_with_no_dietitians_shows_zeros()
    {
        var world = await World.CreateAsync();
        var list = await world.Service().ListAsync(world.TwoClinicAdminId, CancellationToken.None);

        var result = await world.Service().GetAsync(world.TwoClinicAdminId, list.Value!.Clinics[0].ClinicId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal((0, 0, 0), (result.Value!.Overview.DietitianCount, result.Value.Overview.VerifiedDietitianCount, result.Value.Overview.UpcomingBookedAppointmentCount));
        Assert.Null(result.Value.Clinic.Address);
    }

    [Fact]
    public async Task Another_clinic_or_an_unknown_clinic_is_not_found()
    {
        var world = await World.CreateAsync();
        var service = world.Service();

        var other = await service.GetAsync(world.AdminId, world.OtherClinicId, CancellationToken.None);
        var unknown = await service.GetAsync(world.AdminId, Guid.NewGuid(), CancellationToken.None);
        var lonely = await service.GetAsync(world.LonelyAdminId, world.ClinicId, CancellationToken.None);

        Assert.All(new[] { other, unknown, lonely }, result =>
        {
            Assert.Equal(ClinicManagementOutcome.NotFound, result.Outcome);
            Assert.Equal(ClinicManagementService.Messages.NotFound, result.Message);
            Assert.Null(result.Value);
        });
    }

    // ---- clients -----------------------------------------------------------------------------------

    [Fact]
    public async Task Clinic_clients_are_those_with_an_appointment_or_active_assignment_with_its_dietitians()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().ListClientsAsync(world.AdminId, world.ClinicId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        var page = result.Value!;
        Assert.False(page.Truncated);
        Assert.Equal(["Amal Assigned", "Payer"], page.Items.Select(item => item.Name));
        // A current relationship only: an active assignment with a dietitian in the clinic now, no appointments.
        var assigned = page.Items[0];
        Assert.Equal((0, 0, (DateTime?)null, (DateTime?)null), (assigned.AppointmentCount, assigned.UpcomingBookedAppointmentCount, assigned.NextAppointmentAt, assigned.LastAppointmentAt));
        Assert.Single(assigned.DietitianNames);
        Assert.True(assigned.HasCurrentAssignment);
        Assert.Single(assigned.AssignedDietitianNames);

        // Payer: the six appointments recorded for clinic A (one with the former dietitian). Clinic B's, the
        // Unresolved booking and the fixture's own Unresolved appointment are not counted.
        var payer = page.Items[1];
        Assert.Equal(world.Fx.UserId, payer.ClientId);
        Assert.Equal(6, payer.AppointmentCount);
        Assert.Equal(3, payer.UpcomingBookedAppointmentCount);
        Assert.Equal(Now.AddHours(3), payer.NextAppointmentAt);
        Assert.Equal(Now.AddDays(-1), payer.LastAppointmentAt);
        Assert.Equal(3, payer.DietitianNames.Count);
        Assert.False(payer.HasCurrentAssignment);
        Assert.Empty(payer.AssignedDietitianNames);
    }

    [Fact]
    public async Task The_client_list_never_includes_other_clinics_clients_or_contact_details()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().ListClientsAsync(world.AdminId, world.ClinicId, CancellationToken.None);

        Assert.DoesNotContain(result.Value!.Items, item => item.ClientId == world.OtherClinicClientId);
        var json = JsonSerializer.Serialize(result.Value);
        Assert.DoesNotContain("@", json);
        Assert.DoesNotContain("Bassel", json);
    }

    [Fact]
    public async Task Clients_of_another_clinic_are_not_found_and_other_roles_are_refused()
    {
        var world = await World.CreateAsync();
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.ListClientsAsync(world.AdminId, world.OtherClinicId, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.ListClientsAsync(world.LonelyAdminId, world.ClinicId, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListClientsAsync(world.Fx.DietitianId, world.ClinicId, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListClientsAsync(world.Fx.UserId, world.ClinicId, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListClientsAsync(world.PlatformAdminId, world.ClinicId, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task A_clinic_without_dietitians_has_no_clients()
    {
        var world = await World.CreateAsync();
        var clinicId = (await world.Service().ListAsync(world.TwoClinicAdminId, CancellationToken.None)).Value!.Clinics[0].ClinicId;

        var result = await world.Service().ListClientsAsync(world.TwoClinicAdminId, clinicId, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Empty(result.Value!.Items);
    }

    // ---- roles -------------------------------------------------------------------------------------

    public static TheoryData<string> NonClinicAdminCallers => new() { "user", "dietitian", "admin", "manager-with-user-role", "unknown" };

    [Theory]
    [MemberData(nameof(NonClinicAdminCallers))]
    public async Task Users_dietitians_admins_and_unknown_accounts_are_refused(string caller)
    {
        var world = await World.CreateAsync();
        var service = world.Service();
        var id = caller switch
        {
            "user" => world.Fx.UserId,
            "dietitian" => world.Fx.DietitianId,
            "admin" => world.PlatformAdminId,
            "manager-with-user-role" => world.ManagerWithUserRoleId,
            _ => Guid.NewGuid(),
        };
        var clinicId = caller == "manager-with-user-role" ? world.DriftClinicId : world.ClinicId;

        var list = await service.ListAsync(id, CancellationToken.None);
        var get = await service.GetAsync(id, clinicId, CancellationToken.None);
        var update = await service.UpdateAsync(id, clinicId, new UpdateClinicRequest { Name = "Taken over" }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Forbidden, list.Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, get.Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, update.Outcome);
        Assert.Equal(ClinicManagementService.Messages.Forbidden, update.Message);
        Assert.NotEqual("Taken over", (await world.ClinicAsync(clinicId)).ClinicName);
    }

    [Fact]
    public async Task Without_the_trusted_connection_every_call_is_unavailable()
    {
        var world = await World.CreateAsync();
        world.Fx.TrustedConfigured = false;
        var service = world.Service();

        Assert.Equal(ClinicManagementOutcome.Unavailable, (await service.ListAsync(world.AdminId, CancellationToken.None)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await service.GetAsync(world.AdminId, world.ClinicId, CancellationToken.None)).Outcome);
        Assert.Equal(
            ClinicManagementOutcome.Unavailable,
            (await service.UpdateAsync(world.AdminId, world.ClinicId, new UpdateClinicRequest { Name = "Clinic A2" }, CancellationToken.None)).Outcome);
        Assert.Equal("Clinic A", (await world.ClinicAsync(world.ClinicId)).ClinicName);
    }

    // ---- updates -----------------------------------------------------------------------------------

    [Fact]
    public async Task The_administrator_updates_their_clinic_name_and_address_and_nothing_else()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().UpdateAsync(
            world.AdminId,
            world.ClinicId,
            new UpdateClinicRequest { Name = "  SmartNutrition Clinic A  ", Address = "  Hamra Street, Beirut " },
            CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal(("SmartNutrition Clinic A", "Hamra Street, Beirut"), (result.Value!.Name, result.Value.Address));
        var stored = await world.ClinicAsync(world.ClinicId);
        Assert.Equal(("SmartNutrition Clinic A", "Hamra Street, Beirut", world.AdminId), (stored.ClinicName, stored.Address, stored.ManagerUserID));
        var other = await world.ClinicAsync(world.OtherClinicId);
        Assert.Equal(("Clinic B", "Jounieh"), (other.ClinicName, other.Address));
    }

    [Fact]
    public async Task A_blank_address_is_stored_as_no_address()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().UpdateAsync(world.AdminId, world.ClinicId, new UpdateClinicRequest { Name = "Clinic A", Address = "   " }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Null((await world.ClinicAsync(world.ClinicId)).Address);
    }

    [Fact]
    public async Task Another_administrators_clinic_cannot_be_changed()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().UpdateAsync(world.AdminId, world.OtherClinicId, new UpdateClinicRequest { Name = "Hijacked" }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.NotFound, result.Outcome);
        Assert.Equal("Clinic B", (await world.ClinicAsync(world.OtherClinicId)).ClinicName);
    }

    [Fact]
    public async Task Invalid_values_on_another_clinic_still_answer_not_found()
    {
        var world = await World.CreateAsync();

        var result = await world.Service().UpdateAsync(world.AdminId, world.OtherClinicId, new UpdateClinicRequest { Name = "" }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.NotFound, result.Outcome);
        Assert.Null(result.Errors);
    }

    public static TheoryData<string?, string?, string> InvalidValues => new()
    {
        { null, null, "name" },
        { "   ", null, "name" },
        { "A", null, "name" },
        { new string('n', 161), null, "name" },
        { "Clinic\nA", null, "name" },
        { "Clinic A", new string('a', 301), "address" },
        { "Clinic A", "Line 1\u0007", "address" },
    };

    [Theory]
    [MemberData(nameof(InvalidValues))]
    public async Task Invalid_values_are_refused_with_a_field_error_and_change_nothing(string? name, string? address, string field)
    {
        var world = await World.CreateAsync();

        var result = await world.Service().UpdateAsync(world.AdminId, world.ClinicId, new UpdateClinicRequest { Name = name, Address = address }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(field));
        var stored = await world.ClinicAsync(world.ClinicId);
        Assert.Equal(("Clinic A", "Beirut"), (stored.ClinicName, stored.Address));
    }

    [Fact]
    public async Task Boundary_lengths_are_accepted()
    {
        var world = await World.CreateAsync();
        var name = new string('n', ClinicManagementService.NameMaxLength);
        var address = new string('a', ClinicManagementService.AddressMaxLength);

        var longest = await world.Service().UpdateAsync(world.AdminId, world.ClinicId, new UpdateClinicRequest { Name = name, Address = address }, CancellationToken.None);
        var shortest = await world.Service().UpdateAsync(world.AdminId, world.ClinicId, new UpdateClinicRequest { Name = "AB" }, CancellationToken.None);

        Assert.Equal(ClinicManagementOutcome.Ok, longest.Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, shortest.Outcome);
        Assert.Equal("AB", (await world.ClinicAsync(world.ClinicId)).ClinicName);
    }

    // ---- HTTP --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_endpoints_enforce_sign_in_role_and_ownership()
    {
        var world = await World.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(world.Fx);
        var client = host.GetTestClient();
        async Task<HttpResponseMessage> Send(HttpMethod method, string path, Guid? user, string? json = null) =>
            await client.SendAsync(PaymentEndpointHost.Request(method, path, user, json));
        var own = $"/api/clinic-admin/clinics/{world.ClinicId}";
        var other = $"/api/clinic-admin/clinics/{world.OtherClinicId}";

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/api/clinic-admin/clinics", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "/api/clinic-admin/clinics", world.Fx.UserId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own, world.Fx.DietitianId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own, world.PlatformAdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, other, world.AdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Put, other, world.AdminId, """{"name":"Hijacked"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Put, own, null, """{"name":"Anonymous"}""")).StatusCode);

        var list = await Send(HttpMethod.Get, "/api/clinic-admin/clinics", world.AdminId);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("no-store", list.Headers.CacheControl?.ToString() ?? string.Empty);
        using (var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync()))
        {
            var clinic = Assert.Single(json.RootElement.GetProperty("clinics").EnumerateArray());
            Assert.Equal(world.ClinicId, clinic.GetProperty("clinicId").GetGuid());
        }

        var lonely = await Send(HttpMethod.Get, "/api/clinic-admin/clinics", world.LonelyAdminId);
        using (var json = JsonDocument.Parse(await lonely.Content.ReadAsStringAsync()))
        {
            Assert.Equal(0, json.RootElement.GetProperty("clinics").GetArrayLength());
        }

        var dashboard = await Send(HttpMethod.Get, own, world.AdminId);
        using (var json = JsonDocument.Parse(await dashboard.Content.ReadAsStringAsync()))
        {
            Assert.Equal("Clinic A", json.RootElement.GetProperty("clinic").GetProperty("name").GetString());
            Assert.Equal(2, json.RootElement.GetProperty("overview").GetProperty("dietitianCount").GetInt32());
            Assert.Equal(3, json.RootElement.GetProperty("overview").GetProperty("upcomingBookedAppointmentCount").GetInt32());
        }

        var invalid = await Send(HttpMethod.Put, own, world.AdminId, """{"name":"A","address":null}""");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using (var json = JsonDocument.Parse(await invalid.Content.ReadAsStringAsync()))
        {
            Assert.Equal(ClinicManagementService.Messages.NameLength, json.RootElement.GetProperty("errors").GetProperty("name")[0].GetString());
        }

        var saved = await Send(HttpMethod.Put, own, world.AdminId, """{"name":"Clinic A Renamed","address":"Achrafieh"}""");
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var stored = await world.ClinicAsync(world.ClinicId);
        Assert.Equal(("Clinic A Renamed", "Achrafieh"), (stored.ClinicName, stored.Address));
        Assert.Equal("Clinic B", (await world.ClinicAsync(world.OtherClinicId)).ClinicName);

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, own + "/clients", world.AdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, other + "/clients", world.AdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own + "/clients", world.Fx.DietitianId)).StatusCode);

        // FR-070 is unchanged: the clinic administrator still reaches their clinic's payments.
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/account/payments", world.AdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/account/payments", world.LonelyAdminId)).StatusCode);
    }

    [Fact]
    public async Task Unavailable_answers_503_with_retry_after()
    {
        var world = await World.CreateAsync();
        world.Fx.TrustedConfigured = false;
        using var host = await PaymentEndpointHost.StartAsync(world.Fx);

        var response = await host.GetTestClient().SendAsync(PaymentEndpointHost.Request(HttpMethod.Get, "/api/clinic-admin/clinics", world.AdminId));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.NotNull(response.Headers.RetryAfter);
    }

    [Fact]
    public void Program_registers_the_clinic_service_and_the_controller_requires_sign_in()
    {
        var program = File.ReadAllText(Path.Combine(RepoRoot(), "Program.cs"));
        Assert.Contains("AddScoped<SmartNutrition.Clinics.ClinicManagementService>()", program);
        var controller = File.ReadAllText(Path.Combine(RepoRoot(), "Controllers", "ClinicManagementController.cs"));
        Assert.Contains("[Authorize]", controller);
        Assert.Contains("[Route(\"api/clinic-admin/clinics\")]", controller);
        Assert.DoesNotContain("AllowAnonymous", controller);
        // FR-071 added no migration; the only clinic migration is FR-073's appointment ownership.
        Assert.All(
            Directory.GetFiles(Path.Combine(RepoRoot(), "Migrations"), "*Clinic*"),
            file => Assert.True(
                Path.GetFileName(file).StartsWith("20261215122420_AddAppointmentClinicOwnership", StringComparison.Ordinal)
                || Path.GetFileName(file).StartsWith("20261216101325_AddPlatformClinicFees", StringComparison.Ordinal),
                Path.GetFileName(file)));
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
