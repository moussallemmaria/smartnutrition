using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Clinics;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-073 Clinic Availability: one-off windows of the clinic's current dietitians, created, edited and removed by
/// the clinic administrator under the FR-062 rules and messages, with expected-value conflict detection.
/// In-memory: the advisory lock, row lock, exclusion constraint and audit trigger are database features covered by
/// ClinicOwnershipSchemaTests and, after approval, by the rolled-back database verification.
/// </summary>
public sealed class ClinicAvailabilityTests
{
    private static readonly DateTime Now = ClinicFr073World.Now;

    [Fact]
    public async Task The_list_shows_current_clinic_dietitians_and_their_windows_only()
    {
        var world = await ClinicFr073World.CreateAsync();
        var own = await world.AddWindowAsync(world.SecondDietitianId, Now.AddDays(1), Now.AddDays(1).AddHours(2));
        var ended = await world.AddWindowAsync(world.SecondDietitianId, Now.AddDays(-1), Now.AddDays(-1).AddHours(1));
        var former = await world.AddWindowAsync(world.FormerDietitianId, Now.AddDays(1), Now.AddDays(1).AddHours(1));
        var outsider = await world.AddWindowAsync(world.OtherClinicDietitianId, Now.AddDays(1), Now.AddDays(1).AddHours(1));
        // Overlaps the fixture's upcoming clinic booking (Now + 1 day).
        var blocked = await world.AddWindowAsync(world.Fx.DietitianId, Now.AddDays(1).AddMinutes(-30), Now.AddDays(1).AddHours(2));

        var page = (await world.Availability().ListAsync(world.AdminId, world.ClinicId, null, default)).Value!;

        Assert.Equal(
            [world.Fx.DietitianId, world.SecondDietitianId],
            page.Dietitians.Select(item => item.DietitianId));
        var ids = page.Items.Select(item => item.AvailabilityId).ToList();
        Assert.Contains(own, ids);
        Assert.Contains(blocked, ids);
        Assert.DoesNotContain(ended, ids);
        Assert.DoesNotContain(former, ids);
        Assert.DoesNotContain(outsider, ids);
        var blockedRow = page.Items.Single(item => item.AvailabilityId == blocked);
        Assert.Equal((true, false, false), (blockedRow.HasBlockingAppointment, blockedRow.CanEdit, blockedRow.CanRemove));
        var ownRow = page.Items.Single(item => item.AvailabilityId == own);
        Assert.Equal((false, true, true, "Second Dietitian"), (ownRow.HasBlockingAppointment, ownRow.CanEdit, ownRow.CanRemove, ownRow.DietitianName));

        var filtered = (await world.Availability().ListAsync(world.AdminId, world.ClinicId, world.SecondDietitianId, default)).Value!;
        Assert.Equal([own], filtered.Items.Select(item => item.AvailabilityId));
        var foreign = (await world.Availability().ListAsync(world.AdminId, world.ClinicId, world.OtherClinicDietitianId, default)).Value!;
        Assert.Empty(foreign.Items);
    }

    [Fact]
    public async Task An_administrator_adds_a_window_for_a_clinic_dietitian()
    {
        var world = await ClinicFr073World.CreateAsync();

        var result = await world.Availability().CreateAsync(world.AdminId, world.ClinicId, Create(world.SecondDietitianId, 3, 2, " inperson "), default);

        Assert.Equal(ClinicManagementOutcome.Ok, result.Outcome);
        Assert.Equal(ClinicAvailabilityService.Messages.Created, result.Value!.Message);
        var stored = await world.WindowAsync(result.Value.Window.AvailabilityId);
        Assert.Equal((world.SecondDietitianId, Now.AddDays(3), Now.AddDays(3).AddHours(2), "InPerson", "Open"),
            (stored.DietitianID, stored.StartsAt, stored.EndsAt, stored.Mode, stored.Status));
    }

    public static TheoryData<int, int, string, string> InvalidWindows => new()
    {
        { -1, 1, "Online", AvailabilityRules.Messages.NoPastStart },
        { 3, 0, "Online", AvailabilityRules.Messages.StartBeforeEnd },
        { 3, 1, "Phone", AvailabilityRules.Messages.InvalidMode },
        { 3, 1, "InPerson", AvailabilityRules.Messages.NoInPerson },
    };

    [Theory]
    [MemberData(nameof(InvalidWindows))]
    public async Task Invalid_windows_get_the_fr062_messages(int startDays, int hours, string mode, string message)
    {
        var world = await ClinicFr073World.CreateAsync();

        // The fixture's dietitian offers online appointments only.
        var result = await world.Availability().CreateAsync(world.AdminId, world.ClinicId, Create(world.Fx.DietitianId, startDays, hours, mode), default);

        Assert.Equal(ClinicManagementOutcome.Invalid, result.Outcome);
        Assert.Equal(message, result.Message);
        await using var db = world.Fx.Context();
        Assert.Empty(db.DietitianAvailability);
    }

    [Fact]
    public async Task Overlapping_open_windows_are_refused_and_touching_ones_are_allowed()
    {
        var world = await ClinicFr073World.CreateAsync();
        await world.AddWindowAsync(world.SecondDietitianId, Now.AddDays(3), Now.AddDays(3).AddHours(2));
        await world.AddWindowAsync(world.SecondDietitianId, Now.AddDays(4), Now.AddDays(4).AddHours(1), status: "Removed");
        var service = world.Availability();

        var overlap = await service.CreateAsync(world.AdminId, world.ClinicId, Create(world.SecondDietitianId, 3, 1, "Online", minutes: 60), default);
        var touching = await service.CreateAsync(world.AdminId, world.ClinicId, Create(world.SecondDietitianId, 3, 1, "Online", minutes: 120), default);
        var overRemoved = await service.CreateAsync(world.AdminId, world.ClinicId, Create(world.SecondDietitianId, 4, 1, "Online"), default);

        Assert.Equal((ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.Overlap), (overlap.Outcome, overlap.Message));
        Assert.Equal(ClinicManagementOutcome.Ok, touching.Outcome);
        Assert.Equal(ClinicManagementOutcome.Ok, overRemoved.Outcome);
    }

    [Fact]
    public async Task Independent_and_other_clinic_dietitians_cannot_be_changed()
    {
        var world = await ClinicFr073World.CreateAsync();
        var formerWindow = await world.AddWindowAsync(world.FormerDietitianId, Now.AddDays(2), Now.AddDays(2).AddHours(1));
        var outsiderWindow = await world.AddWindowAsync(world.OtherClinicDietitianId, Now.AddDays(2), Now.AddDays(2).AddHours(1));
        var service = world.Availability();

        foreach (var dietitian in new[] { world.FormerDietitianId, world.OtherClinicDietitianId, world.Fx.UserId, Guid.NewGuid() })
        {
            var create = await service.CreateAsync(world.AdminId, world.ClinicId, Create(dietitian, 3, 1, "Online"), default);
            Assert.Equal((ClinicManagementOutcome.NotFound, ClinicAvailabilityService.Messages.DietitianNotInClinic), (create.Outcome, create.Message));
        }

        foreach (var window in new[] { formerWindow, outsiderWindow, Guid.NewGuid() })
        {
            var expected = new ClinicAvailabilityExpected { StartsAt = Now.AddDays(2), EndsAt = Now.AddDays(2).AddHours(1), Mode = "Online", Status = "Open" };
            var update = await service.UpdateAsync(world.AdminId, world.ClinicId, window, Update(5, 1, "Online", expected), default);
            var remove = await service.RemoveAsync(world.AdminId, world.ClinicId, window, new RemoveClinicAvailabilityRequest { Expected = expected }, default);
            Assert.Equal((ClinicManagementOutcome.NotFound, AvailabilityRules.Messages.NotFound), (update.Outcome, update.Message));
            Assert.Equal((ClinicManagementOutcome.NotFound, AvailabilityRules.Messages.NotFound), (remove.Outcome, remove.Message));
        }

        Assert.Equal("Open", (await world.WindowAsync(formerWindow)).Status);
        Assert.Equal((Now.AddDays(2), "Open"), ((await world.WindowAsync(outsiderWindow)).StartsAt, (await world.WindowAsync(outsiderWindow)).Status));
        var missing = await service.CreateAsync(world.AdminId, world.ClinicId, new CreateClinicAvailabilityRequest { StartsAt = Now.AddDays(3), EndsAt = Now.AddDays(3).AddHours(1), Mode = "Online" }, default);
        Assert.Equal(ClinicManagementOutcome.Invalid, missing.Outcome);
    }

    [Fact]
    public async Task An_edit_applies_only_to_the_window_as_last_seen()
    {
        var world = await ClinicFr073World.CreateAsync();
        var window = await world.AddWindowAsync(world.SecondDietitianId, Now.AddDays(3), Now.AddDays(3).AddHours(1));
        var seen = new ClinicAvailabilityExpected { StartsAt = Now.AddDays(3), EndsAt = Now.AddDays(3).AddHours(1), Mode = "Online", Status = "Open" };
        var service = world.Availability();

        var noExpected = await service.UpdateAsync(world.AdminId, world.ClinicId, window, Update(4, 2, "Either", null), default);
        var stale = await service.UpdateAsync(world.AdminId, world.ClinicId, window,
            Update(4, 2, "Either", new ClinicAvailabilityExpected { StartsAt = seen.StartsAt, EndsAt = seen.EndsAt, Mode = "InPerson", Status = "Open" }), default);
        var saved = await service.UpdateAsync(world.AdminId, world.ClinicId, window, Update(4, 2, "Either", seen), default);
        var replay = await service.UpdateAsync(world.AdminId, world.ClinicId, window, Update(5, 1, "Online", seen), default);

        Assert.Equal(ClinicManagementOutcome.Invalid, noExpected.Outcome);
        Assert.Equal((ClinicManagementOutcome.Conflict, ClinicAvailabilityService.Messages.Changed), (stale.Outcome, stale.Message));
        Assert.Equal(ClinicManagementOutcome.Ok, saved.Outcome);
        Assert.Equal((ClinicManagementOutcome.Conflict, ClinicAvailabilityService.Messages.Changed), (replay.Outcome, replay.Message));
        var stored = await world.WindowAsync(window);
        Assert.Equal((Now.AddDays(4), Now.AddDays(4).AddHours(2), "Either", "Open"), (stored.StartsAt, stored.EndsAt, stored.Mode, stored.Status));
    }

    [Fact]
    public async Task A_window_with_a_pending_or_booked_appointment_cannot_be_edited_or_removed()
    {
        var world = await ClinicFr073World.CreateAsync();
        // The fixture's PendingDeposit appointment is at Now + 2 days, 1 hour.
        var start = Now.AddDays(2).AddMinutes(-30);
        var window = await world.AddWindowAsync(world.Fx.DietitianId, start, start.AddHours(2));
        var seen = new ClinicAvailabilityExpected { StartsAt = start, EndsAt = start.AddHours(2), Mode = "Online", Status = "Open" };
        var service = world.Availability();

        var update = await service.UpdateAsync(world.AdminId, world.ClinicId, window, Update(6, 1, "Online", seen), default);
        var remove = await service.RemoveAsync(world.AdminId, world.ClinicId, window, new RemoveClinicAvailabilityRequest { Expected = seen }, default);

        Assert.Equal((ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.BlockedChange), (update.Outcome, update.Message));
        Assert.Equal((ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.BlockedRemove), (remove.Outcome, remove.Message));
        Assert.Equal(("Open", start), ((await world.WindowAsync(window)).Status, (await world.WindowAsync(window)).StartsAt));
    }

    [Fact]
    public async Task Removal_is_soft_and_happens_once()
    {
        var world = await ClinicFr073World.CreateAsync();
        var window = await world.AddWindowAsync(world.SecondDietitianId, Now.AddDays(3), Now.AddDays(3).AddHours(1));
        var seen = new ClinicAvailabilityExpected { StartsAt = Now.AddDays(3), EndsAt = Now.AddDays(3).AddHours(1), Mode = "Online", Status = "Open" };
        var service = world.Availability();

        var removed = await service.RemoveAsync(world.AdminId, world.ClinicId, window, new RemoveClinicAvailabilityRequest { Expected = seen }, default);
        var again = await service.RemoveAsync(world.AdminId, world.ClinicId, window, new RemoveClinicAvailabilityRequest { Expected = seen }, default);
        var edit = await service.UpdateAsync(world.AdminId, world.ClinicId, window, Update(4, 1, "Online", seen), default);

        Assert.Equal((ClinicManagementOutcome.Ok, ClinicAvailabilityService.Messages.Removed, "Removed"), (removed.Outcome, removed.Value!.Message, removed.Value.Window.Status));
        Assert.Equal((ClinicManagementOutcome.Conflict, AvailabilityRules.Messages.AlreadyRemoved), (again.Outcome, again.Message));
        Assert.Equal((ClinicManagementOutcome.NotFound, AvailabilityRules.Messages.NotFound), (edit.Outcome, edit.Message));
        await using var db = world.Fx.Context();
        Assert.Equal("Removed", (await db.DietitianAvailability.SingleAsync(item => item.AvailabilityID == window)).Status);
    }

    [Fact]
    public async Task Other_roles_other_clinics_and_an_outage_are_refused()
    {
        var world = await ClinicFr073World.CreateAsync();
        var window = await world.AddWindowAsync(world.SecondDietitianId, Now.AddDays(3), Now.AddDays(3).AddHours(1));
        var seen = new ClinicAvailabilityExpected { StartsAt = Now.AddDays(3), EndsAt = Now.AddDays(3).AddHours(1), Mode = "Online", Status = "Open" };
        var service = world.Availability();

        foreach (var caller in new[] { world.Fx.UserId, world.SecondDietitianId, world.PlatformAdminId })
        {
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.ListAsync(caller, world.ClinicId, null, default)).Outcome);
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.CreateAsync(caller, world.ClinicId, Create(world.SecondDietitianId, 4, 1, "Online"), default)).Outcome);
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.UpdateAsync(caller, world.ClinicId, window, Update(4, 1, "Online", seen), default)).Outcome);
            Assert.Equal(ClinicManagementOutcome.Forbidden, (await service.RemoveAsync(caller, world.ClinicId, window, new RemoveClinicAvailabilityRequest { Expected = seen }, default)).Outcome);
        }

        // The other clinic's administrator cannot reach clinic A, even with clinic A's IDs.
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.ListAsync(world.OtherAdminId, world.ClinicId, null, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.RemoveAsync(world.OtherAdminId, world.ClinicId, window, new RemoveClinicAvailabilityRequest { Expected = seen }, default)).Outcome);
        Assert.Equal(ClinicManagementOutcome.NotFound, (await service.RemoveAsync(world.OtherAdminId, world.OtherClinicId, window, new RemoveClinicAvailabilityRequest { Expected = seen }, default)).Outcome);
        Assert.Equal("Open", (await world.WindowAsync(window)).Status);

        world.Fx.TrustedConfigured = false;
        Assert.Equal(ClinicManagementOutcome.Unavailable, (await service.ListAsync(world.AdminId, world.ClinicId, null, default)).Outcome);
    }

    [Fact]
    public async Task The_endpoints_enforce_sign_in_role_ownership_and_conflicts()
    {
        var world = await ClinicFr073World.CreateAsync();
        var window = await world.AddWindowAsync(world.SecondDietitianId, Now.AddDays(3), Now.AddDays(3).AddHours(1));
        using var host = await PaymentEndpointHost.StartAsync(world.Fx);
        var client = host.GetTestClient();
        async Task<HttpResponseMessage> Send(HttpMethod method, string path, Guid? user, string? json = null) =>
            await client.SendAsync(PaymentEndpointHost.Request(method, path, user, json));
        var root = $"/api/clinic-admin/clinics/{world.ClinicId}/availability";
        string Iso(DateTime value) => value.ToString("O");
        var seen = $$"""{"startsAt":"{{Iso(Now.AddDays(3))}}","endsAt":"{{Iso(Now.AddDays(3).AddHours(1))}}","mode":"Online","status":"Open"}""";

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, root, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, root, world.SecondDietitianId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, $"/api/clinic-admin/clinics/{world.OtherClinicId}/availability", world.AdminId)).StatusCode);

        var list = await Send(HttpMethod.Get, root, world.AdminId);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains("no-store", list.Headers.CacheControl?.ToString() ?? string.Empty);

        var created = await Send(HttpMethod.Post, root, world.AdminId,
            $$"""{"dietitianId":"{{world.SecondDietitianId}}","startsAt":"{{Iso(Now.AddDays(5))}}","endsAt":"{{Iso(Now.AddDays(5).AddHours(1))}}","mode":"Online"}""");
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);

        var invalid = await Send(HttpMethod.Post, root, world.AdminId,
            $$"""{"dietitianId":"{{world.SecondDietitianId}}","startsAt":"{{Iso(Now.AddDays(-5))}}","endsAt":"{{Iso(Now.AddDays(-5).AddHours(1))}}","mode":"Online"}""");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using (var json = JsonDocument.Parse(await invalid.Content.ReadAsStringAsync()))
        {
            Assert.Equal(AvailabilityRules.Messages.NoPastStart, json.RootElement.GetProperty("title").GetString());
        }

        var stale = await Send(HttpMethod.Put, $"{root}/{window}", world.AdminId,
            $$$"""{"startsAt":"{{{Iso(Now.AddDays(6))}}}","endsAt":"{{{Iso(Now.AddDays(6).AddHours(1))}}}","mode":"Online","expected":{"startsAt":"{{{Iso(Now.AddDays(3))}}}","endsAt":"{{{Iso(Now.AddDays(3).AddHours(2))}}}","mode":"Online","status":"Open"}}""");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var updated = await Send(HttpMethod.Put, $"{root}/{window}", world.AdminId,
            $$"""{"startsAt":"{{Iso(Now.AddDays(6))}}","endsAt":"{{Iso(Now.AddDays(6).AddHours(1))}}","mode":"Online","expected":{{seen}}}""");
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var moved = $$"""{"startsAt":"{{Iso(Now.AddDays(6))}}","endsAt":"{{Iso(Now.AddDays(6).AddHours(1))}}","mode":"Online","status":"Open"}""";
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, $"/api/clinic-admin/clinics/{world.OtherClinicId}/availability/{window}/remove", world.OtherAdminId, $$"""{"expected":{{moved}}}""")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, $"{root}/{window}/remove", world.AdminId, $$"""{"expected":{{moved}}}""")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, $"{root}/{window}/remove", world.AdminId, $$"""{"expected":{{moved}}}""")).StatusCode);
        Assert.Equal("Removed", (await world.WindowAsync(window)).Status);
    }

    [Fact]
    public void The_fr062_messages_are_unchanged()
    {
        Assert.Equal("Start and end times are required.", AvailabilityRules.Messages.TimesRequired);
        Assert.Equal("Start time must be before end time.", AvailabilityRules.Messages.StartBeforeEnd);
        Assert.Equal("Availability cannot start in the past.", AvailabilityRules.Messages.NoPastStart);
        Assert.Equal("Mode must be Online, InPerson, or Either.", AvailabilityRules.Messages.InvalidMode);
        Assert.Equal("This dietitian profile does not offer online appointments.", AvailabilityRules.Messages.NoOnline);
        Assert.Equal("This dietitian profile does not offer in-person appointments.", AvailabilityRules.Messages.NoInPerson);
        Assert.Equal("This dietitian profile does not offer online or in-person appointments.", AvailabilityRules.Messages.NoModes);
        Assert.Equal("That availability overlaps another open slot.", AvailabilityRules.Messages.Overlap);
        Assert.Equal("That availability slot was not found.", AvailabilityRules.Messages.NotFound);
        Assert.Equal("That availability slot is already removed.", AvailabilityRules.Messages.AlreadyRemoved);
        Assert.Equal("That slot has a pending or booked appointment and cannot be changed.", AvailabilityRules.Messages.BlockedChange);
        Assert.Equal("That slot has a pending or booked appointment and cannot be removed.", AvailabilityRules.Messages.BlockedRemove);
    }

    [Fact]
    public async Task D6_a_dietitian_who_leaves_the_clinic_during_the_save_gets_not_found_not_a_server_error()
    {
        var world = await ClinicFr073World.CreateAsync();
        var window = await world.AddWindowAsync(world.SecondDietitianId, Now.AddDays(3), Now.AddDays(3).AddHours(1));
        var seen = new ClinicAvailabilityExpected { StartsAt = Now.AddDays(3), EndsAt = Now.AddDays(3).AddHours(1), Mode = "Online", Status = "Open" };
        var service = world.Availability();
        // The audit trigger refuses: the declared administrator no longer manages the dietitian's clinic.
        world.Fx.Failure = context => context.ChangeTracker.Entries<DietitianAvailability>().Any(entry => entry.State is EntityState.Added or EntityState.Modified)
            ? new DbUpdateException("refused", new Npgsql.PostgresException(AvailabilityRules.ChangeNotAuthorised, "ERROR", "ERROR", Npgsql.PostgresErrorCodes.RaiseException))
            : null;

        var create = await service.CreateAsync(world.AdminId, world.ClinicId, Create(world.SecondDietitianId, 5, 1, "Online"), default);
        var update = await service.UpdateAsync(world.AdminId, world.ClinicId, window, Update(4, 1, "Online", seen), default);
        var remove = await service.RemoveAsync(world.AdminId, world.ClinicId, window, new RemoveClinicAvailabilityRequest { Expected = seen }, default);

        Assert.Equal((ClinicManagementOutcome.NotFound, ClinicAvailabilityService.Messages.DietitianNotInClinic), (create.Outcome, create.Message));
        Assert.Equal((ClinicManagementOutcome.NotFound, AvailabilityRules.Messages.NotFound), (update.Outcome, update.Message));
        Assert.Equal((ClinicManagementOutcome.NotFound, AvailabilityRules.Messages.NotFound), (remove.Outcome, remove.Message));
        world.Fx.Failure = null;
        var stored = await world.WindowAsync(window);
        Assert.Equal((Now.AddDays(3), "Open"), (stored.StartsAt, stored.Status));
        await using var db = world.Fx.Context();
        Assert.Equal(1, await db.DietitianAvailability.CountAsync(item => item.DietitianID == world.SecondDietitianId));
    }

    [Fact]
    public async Task D6_any_other_database_refusal_is_not_mistaken_for_a_membership_change()
    {
        var world = await ClinicFr073World.CreateAsync();
        world.Fx.Failure = context => context.ChangeTracker.Entries<DietitianAvailability>().Any(entry => entry.State == EntityState.Added)
            ? new DbUpdateException("refused", new Npgsql.PostgresException("something_else", "ERROR", "ERROR", Npgsql.PostgresErrorCodes.RaiseException))
            : null;

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            world.Availability().CreateAsync(world.AdminId, world.ClinicId, Create(world.SecondDietitianId, 5, 1, "Online"), default));
    }

    [Theory]
    [InlineData("availability_change_not_authorised", "P0001", true)]
    [InlineData("availability_change_not_authorised", "23P01", false)]
    [InlineData("clinic_change_not_authorised", "P0001", false)]
    [InlineData("appointment_reschedule_not_authorised", "P0001", false)]
    public void D6_only_the_audit_trigger_refusal_maps_to_not_in_clinic(string message, string sqlState, bool expected)
    {
        var exception = new DbUpdateException("refused", new Npgsql.PostgresException(message, "ERROR", "ERROR", sqlState));

        Assert.Equal(expected, AvailabilityRules.IsChangeNotAuthorised(exception));
        Assert.False(AvailabilityRules.IsChangeNotAuthorised(new DbUpdateException(message)));
    }

    private static CreateClinicAvailabilityRequest Create(Guid dietitianId, int startDays, int hours, string mode, int minutes = 0) => new()
    {
        DietitianId = dietitianId,
        StartsAt = new DateTimeOffset(Now.AddDays(startDays).AddMinutes(minutes), TimeSpan.Zero),
        EndsAt = new DateTimeOffset(Now.AddDays(startDays).AddMinutes(minutes).AddHours(hours), TimeSpan.Zero),
        Mode = mode,
    };

    private static UpdateClinicAvailabilityRequest Update(int startDays, int hours, string mode, ClinicAvailabilityExpected? expected) => new()
    {
        StartsAt = new DateTimeOffset(Now.AddDays(startDays), TimeSpan.Zero),
        EndsAt = new DateTimeOffset(Now.AddDays(startDays).AddHours(hours), TimeSpan.Zero),
        Mode = mode,
        Expected = expected,
    };
}
