using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-073 Clinic Appointments (read-only): stored ownership, upcoming/past, dietitian filter, pagination,
/// former dietitians, no contact or payment data, role and ownership checks. In-memory; no database is contacted.
/// </summary>
public sealed class ClinicAppointmentsTests
{
    private static readonly DateTime Now = ClinicFr073World.Now;

    [Fact]
    public async Task Only_appointments_recorded_for_the_clinic_are_listed()
    {
        var world = await ClinicFr073World.CreateAsync();
        var service = world.Appointments();

        var upcoming = (await service.ListAsync(world.AdminId, world.ClinicId, "upcoming", null, null, default)).Value!;
        var past = (await service.ListAsync(world.AdminId, world.ClinicId, "past", null, null, default)).Value!;
        var all = upcoming.Items.Concat(past.Items).Select(item => item.AppointmentId).ToList();

        Assert.Equal([world.UpcomingBookedId, world.UpcomingFormerId], upcoming.Items.Select(item => item.AppointmentId));
        Assert.Equal([world.PastCancelledId, world.PastCompletedId, world.DeletedClientId], past.Items.Select(item => item.AppointmentId));
        // Unresolved (booked before ownership was recorded, dietitian in clinic A now), the fixture's own Unresolved
        // appointment, the other clinic's and an independent booking are never listed.
        Assert.DoesNotContain(world.UnresolvedId, all);
        Assert.DoesNotContain(world.Fx.AppointmentId, all);
        Assert.DoesNotContain(world.OtherClinicAppointmentId, all);
        Assert.DoesNotContain(world.IndependentId, all);
    }

    [Fact]
    public async Task A_former_dietitians_appointment_stays_with_the_clinic_and_is_marked()
    {
        var world = await ClinicFr073World.CreateAsync();

        var page = (await world.Appointments().ListAsync(world.AdminId, world.ClinicId, null, null, null, default)).Value!;

        var former = Assert.Single(page.Items, item => item.AppointmentId == world.UpcomingFormerId);
        Assert.False(former.DietitianInClinic);
        Assert.Equal("Former Dietitian", former.DietitianName);
        Assert.True(Assert.Single(page.Items, item => item.AppointmentId == world.UpcomingBookedId).DietitianInClinic);
        // The filter offers current dietitians first, then former ones.
        Assert.Equal(
            [(world.Fx.DietitianId, true), (world.SecondDietitianId, true), (world.FormerDietitianId, false)],
            page.Dietitians.Select(item => (item.DietitianId, item.InClinic)));
        Assert.DoesNotContain(page.Dietitians, item => item.DietitianId == world.OtherClinicDietitianId);
    }

    [Fact]
    public async Task Another_clinic_does_not_see_appointments_of_a_dietitian_it_did_not_own_at_booking()
    {
        var world = await ClinicFr073World.CreateAsync();

        var other = (await world.Appointments().ListAsync(world.OtherAdminId, world.OtherClinicId, "upcoming", null, null, default)).Value!;

        Assert.Equal([world.OtherClinicAppointmentId], other.Items.Select(item => item.AppointmentId));
    }

    [Fact]
    public async Task Rows_carry_time_mode_status_client_and_dietitian_only()
    {
        var world = await ClinicFr073World.CreateAsync();

        var past = (await world.Appointments().ListAsync(world.AdminId, world.ClinicId, "past", null, null, default)).Value!;

        var cancelled = past.Items[0];
        Assert.Equal((Now.AddDays(-1), Now.AddDays(-1).AddHours(1), "Online", "Cancelled", true, "Payer"),
            (cancelled.StartsAt, cancelled.EndsAt, cancelled.Mode, cancelled.Status, cancelled.IsPast, cancelled.ClientName));
        Assert.Equal(ClinicAppointmentService.Messages.DeletedAccount, past.Items.Single(item => item.AppointmentId == world.DeletedClientId).ClientName);

        var json = JsonSerializer.Serialize(past);
        Assert.DoesNotContain("@", json);
        Assert.DoesNotContain("Price", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Deposit", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Payment", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Email", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("USD", json);
    }

    [Fact]
    public async Task The_dietitian_filter_narrows_the_list()
    {
        var world = await ClinicFr073World.CreateAsync();

        var former = (await world.Appointments().ListAsync(world.AdminId, world.ClinicId, "upcoming", world.FormerDietitianId, null, default)).Value!;
        var outsider = (await world.Appointments().ListAsync(world.AdminId, world.ClinicId, "upcoming", world.OtherClinicDietitianId, null, default)).Value!;

        Assert.Equal([world.UpcomingFormerId], former.Items.Select(item => item.AppointmentId));
        Assert.Empty(outsider.Items);
    }

    [Fact]
    public async Task Pages_hold_fifty_appointments_and_a_cursor_to_the_next_page()
    {
        var world = await ClinicFr073World.CreateAsync();
        await using (var db = world.Fx.Context())
        {
            for (var i = 0; i < 60; i++)
            {
                db.Appointments.Add(ClinicFr073World.Appointment(
                    Guid.NewGuid(), world.Fx.UserId, world.SecondDietitianId, "Booked", Now.AddDays(10).AddHours(i), world.ClinicId));
            }

            await db.SaveChangesAsync();
        }

        var service = world.Appointments();
        var first = (await service.ListAsync(world.AdminId, world.ClinicId, "upcoming", null, null, default)).Value!;
        var second = (await service.ListAsync(world.AdminId, world.ClinicId, "upcoming", null, first.NextCursor, default)).Value!;

        Assert.Equal(ClinicAppointmentService.PageSize, first.Items.Count);
        Assert.Equal("50", first.NextCursor);
        Assert.Equal(12, second.Items.Count);
        Assert.Null(second.NextCursor);
        Assert.Empty(first.Items.Select(item => item.AppointmentId).Intersect(second.Items.Select(item => item.AppointmentId)));
        var starts = first.Items.Concat(second.Items).Select(item => item.StartsAt).ToList();
        Assert.Equal(starts.OrderBy(value => value), starts);
    }

    [Theory]
    [InlineData("scope", "later", null)]
    [InlineData("cursor", null, "abc")]
    [InlineData("cursor", null, "-50")]
    [InlineData("cursor", null, "7")]
    [InlineData("cursor", null, "999999999")]
    public async Task An_unknown_scope_or_cursor_is_rejected(string field, string? scope, string? cursor)
    {
        var world = await ClinicFr073World.CreateAsync();

        var result = await world.Appointments().ListAsync(world.AdminId, world.ClinicId, scope, null, cursor, default);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(field));
    }

    [Fact]
    public async Task Other_roles_other_clinics_and_an_outage_are_refused()
    {
        var world = await ClinicFr073World.CreateAsync();
        var service = world.Appointments();

        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListAsync(world.Fx.UserId, world.ClinicId, null, null, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListAsync(world.Fx.DietitianId, world.ClinicId, null, null, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListAsync(world.PlatformAdminId, world.ClinicId, null, null, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.ListAsync(world.AdminId, world.OtherClinicId, null, null, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.ListAsync(world.TwoClinicAdminId, world.ClinicId, null, null, null, default)).Outcome);

        world.Fx.TrustedConfigured = false;
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await service.ListAsync(world.AdminId, world.ClinicId, null, null, null, default)).Outcome);
    }

    [Fact]
    public async Task The_endpoint_enforces_sign_in_role_and_ownership_and_has_no_write_operations()
    {
        var world = await ClinicFr073World.CreateAsync();
        using var host = await PaymentEndpointHost.StartAsync(world.Fx);
        var client = host.GetTestClient();
        async Task<HttpResponseMessage> Send(HttpMethod method, string path, Guid? user, string? json = null) =>
            await client.SendAsync(PaymentEndpointHost.Request(method, path, user, json));
        var own = $"/api/clinic-admin/clinics/{world.ClinicId}/appointments";
        var other = $"/api/clinic-admin/clinics/{world.OtherClinicId}/appointments";

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, own, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own, world.Fx.UserId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, own, world.Fx.DietitianId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, other, world.AdminId)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, own + "?scope=later", world.AdminId)).StatusCode);

        var list = await Send(HttpMethod.Get, own + "?scope=past", world.AdminId);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("no-store", list.Headers.CacheControl?.ToString() ?? string.Empty);
        using (var json = JsonDocument.Parse(await list.Content.ReadAsStringAsync()))
        {
            Assert.Equal("past", json.RootElement.GetProperty("scope").GetString());
            Assert.Equal(3, json.RootElement.GetProperty("items").GetArrayLength());
            var first = json.RootElement.GetProperty("items")[0];
            Assert.True(first.TryGetProperty("dietitianInClinic", out _));
            Assert.False(first.TryGetProperty("consultationPriceSnapshot", out _));
        }

        // Read-only: no way to create, change, cancel or reschedule through this route.
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Patch })
        {
            var response = await Send(method, $"{own}/{world.UpcomingBookedId}", world.AdminId, "{}");
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
            var root = await Send(method, own, world.AdminId, "{}");
            Assert.Contains(root.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        }

        await using var db = world.Fx.Context();
        Assert.Equal("Booked", db.Appointments.Single(item => item.AppointmentID == world.UpcomingBookedId).Status);
    }
}
