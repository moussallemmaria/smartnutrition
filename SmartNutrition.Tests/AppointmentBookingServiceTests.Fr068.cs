using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

// FR-068 Deposit. BR-050 50% of the frozen price; BR-051 confirmed only after the deposit is
// recorded; BR-052 a 30-minute hold (or until the start, if sooner) that expires for everyone and
// releases the slot; BR-053 one deposit per appointment; BR-054 test settlement only.
//
// The in-memory provider has no row locks, triggers or transactions. Interleavings are reproduced
// with an interceptor; the PostgreSQL guarantees (row lock, deposit_hold_expired trigger,
// rollback of the deposit row, unique deposit index) are checked separately against the isolated
// database in a transaction that is always rolled back.
public sealed partial class AppointmentBookingServiceTests
{
    private static readonly DateTimeOffset SlotStart = Now.AddDays(1);

    private static Task<Guid> SeedSlotAsync(Fixture fx, DateTimeOffset? start = null, int minutes = 60)
    {
        var startsAt = start ?? SlotStart;
        return fx.SeedAvailabilityAsync(startsAt, startsAt.AddMinutes(minutes), "Online");
    }

    private static Task<MealPlanResult<AppointmentBookingResponse>> CreateAtAsync(
        Fixture fx, Guid userId, Guid availabilityId, DateTimeOffset at) =>
        fx.CreateService(at).CreateAsync(
            userId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = "Online",
            },
            CancellationToken.None);

    private static Task<MealPlanResult<AppointmentBookingResponse>> PayAtAsync(
        Fixture fx, Guid userId, Guid appointmentId, DateTimeOffset at, AppointmentBookingService? service = null) =>
        (service ?? fx.CreateService(at)).PayDepositAsync(
            userId,
            appointmentId,
            new PayAppointmentDepositRequest { Method = "Card", IsolatedTestSettle = true },
            CancellationToken.None);

    private static async Task<Guid> SeedSecondUserAsync(Fixture fx)
    {
        var id = Guid.NewGuid();
        await fx.SeedRegularUserAsync(id, "FR068 Second User");
        return id;
    }

    private static async Task<Appointment> RowAsync(Fixture fx, Guid id)
    {
        await using var db = fx.CreateContext();
        return await db.Appointments.AsNoTracking().FirstAsync(item => item.AppointmentID == id);
    }

    private static async Task<Guid> SeedHoldAsync(
        Fixture fx, Guid userId, DateTimeOffset startsAt, DateTime? createdAt, string status = "PendingDeposit")
    {
        var id = Guid.NewGuid();
        await using var db = fx.CreateContext();
        db.Appointments.Add(new Appointment
        {
            AppointmentID = id,
            UserID = userId,
            DietitianID = fx.DietitianId,
            StartsAt = startsAt.UtcDateTime,
            EndsAt = startsAt.AddHours(1).UtcDateTime,
            Mode = "Online",
            Status = status,
            ConsultationPriceSnapshot = 55m,
            ConsultationCurrency = "USD",
            RequiredDepositAmount = 27.5m,
            CreatedAt = createdAt,
        });
        await db.SaveChangesAsync();
        return id;
    }

    // ---- The hold rule itself ------------------------------------------------------------------

    [Fact]
    public void Fr068_hold_ends_30_minutes_after_creation_or_at_the_start_if_sooner()
    {
        var created = Now.UtcDateTime;
        Assert.Equal(TimeSpan.FromMinutes(30), AppointmentHold.Duration);
        Assert.Equal(created.AddMinutes(30), AppointmentHold.ExpiresAt(created, created.AddDays(1)));
        Assert.Equal(created.AddMinutes(10), AppointmentHold.ExpiresAt(created, created.AddMinutes(10)));
        // Rows created before FR-068 have no CreatedAt: only the start applies (as LEAST ignores NULL).
        Assert.Equal(created.AddDays(1), AppointmentHold.ExpiresAt(null, created.AddDays(1)));

        var hold = new Appointment { Status = "PendingDeposit", CreatedAt = created, StartsAt = created.AddDays(1) };
        Assert.False(AppointmentHold.IsExpired(hold, created.AddMinutes(30).AddTicks(-1)));
        Assert.True(AppointmentHold.IsExpired(hold, created.AddMinutes(30)));
        Assert.False(AppointmentHold.IsExpired(BookedRow(), created.AddDays(2)));
    }

    private static Appointment BookedRow() =>
        new() { Status = "Booked", CreatedAt = Now.UtcDateTime, StartsAt = Now.UtcDateTime.AddDays(1) };

    [Fact]
    public async Task Fr068_blocking_and_expired_queries_are_exact_complements_for_holds()
    {
        var fx = await Fixture.CreateAsync();
        var now = Now.UtcDateTime;
        var fresh = await SeedHoldAsync(fx, fx.UserId, SlotStart, now.AddMinutes(-29));
        var boundary = await SeedHoldAsync(fx, fx.UserId, SlotStart.AddHours(2), now.AddMinutes(-30));
        var old = await SeedHoldAsync(fx, fx.UserId, SlotStart.AddHours(4), now.AddHours(-2));
        var legacyFuture = await SeedHoldAsync(fx, fx.UserId, SlotStart.AddHours(6), null);
        var legacyStarted = await SeedHoldAsync(fx, fx.UserId, Now.AddMinutes(-5), null);
        var startsNow = await SeedHoldAsync(fx, fx.UserId, Now, now.AddMinutes(-1));

        await using var db = fx.CreateContext();
        var blocking = await db.Appointments.Where(AppointmentHold.Blocks(now)).Select(item => item.AppointmentID).ToListAsync();
        var expired = await db.Appointments.Where(AppointmentHold.Expired(now)).Select(item => item.AppointmentID).ToListAsync();

        Assert.Equal(new[] { fresh, legacyFuture }.OrderBy(id => id), blocking.OrderBy(id => id));
        Assert.Equal(new[] { boundary, old, legacyStarted, startsNow }.OrderBy(id => id), expired.OrderBy(id => id));
    }

    // ---- BR-050 / BR-051 ---------------------------------------------------------------------

    [Fact]
    public async Task Fr068_new_booking_is_unconfirmed_with_a_30_minute_hold_and_half_price_deposit()
    {
        var fx = await Fixture.CreateAsync();
        var slot = await SeedSlotAsync(fx);

        var created = await CreateAtAsync(fx, fx.UserId, slot, Now);

        Assert.Equal(MealPlanOutcome.Success, created.Outcome);
        Assert.Equal("PendingDeposit", created.Value!.Status);
        Assert.Equal(27.5m, created.Value.RequiredDepositAmount);
        Assert.Equal(Now.AddMinutes(30), created.Value.HoldExpiresAt);
        Assert.False(created.Value.HoldExpired);
        Assert.Null(created.Value.PaymentId);
        Assert.Equal(Now.UtcDateTime, (await RowAsync(fx, created.Value.AppointmentId)).CreatedAt);
    }

    [Fact]
    public async Task Fr068_hold_for_a_slot_starting_within_30_minutes_ends_at_the_start()
    {
        var fx = await Fixture.CreateAsync();
        var slot = await SeedSlotAsync(fx, Now.AddMinutes(10));

        var created = await CreateAtAsync(fx, fx.UserId, slot, Now);

        Assert.Equal(Now.AddMinutes(10), created.Value!.HoldExpiresAt);
        var late = await PayAtAsync(fx, fx.UserId, created.Value.AppointmentId, Now.AddMinutes(10));
        Assert.Equal(MealPlanOutcome.Conflict, late.Outcome);
        Assert.Equal(AppointmentHold.ExpiredMessage, late.Message);
    }

    [Fact]
    public async Task Fr068_deposit_within_the_hold_records_exactly_half_and_confirms()
    {
        var fx = await Fixture.CreateAsync();
        await fx.SetPriceAsync(150000m, "LBP");
        var slot = await SeedSlotAsync(fx);
        var created = await CreateAtAsync(fx, fx.UserId, slot, Now);

        var paid = await PayAtAsync(fx, fx.UserId, created.Value!.AppointmentId, Now.AddMinutes(30).AddSeconds(-1));

        Assert.Equal(MealPlanOutcome.Success, paid.Outcome);
        Assert.Equal("Booked", paid.Value!.Status);
        Assert.Null(paid.Value.HoldExpiresAt);
        var deposit = Assert.Single(await DepositsAsync(fx));
        Assert.Equal(75000m, deposit.Amount);
        Assert.Equal("LBP", deposit.Currency);
        Assert.Equal("Succeeded", deposit.Status);
        Assert.Equal("IsolatedTest", deposit.Provider);
    }

    // ---- BR-052 expiry ------------------------------------------------------------------------

    [Fact]
    public async Task Fr068_expired_hold_cannot_be_paid_and_is_cancelled_without_touching_its_snapshot()
    {
        var fx = await Fixture.CreateAsync();
        var slot = await SeedSlotAsync(fx);
        var created = await CreateAtAsync(fx, fx.UserId, slot, Now);
        var before = await RowAsync(fx, created.Value!.AppointmentId);

        var late = await PayAtAsync(fx, fx.UserId, created.Value.AppointmentId, Now.AddMinutes(30));

        Assert.Equal(MealPlanOutcome.Conflict, late.Outcome);
        Assert.Equal(AppointmentHold.ExpiredMessage, late.Message);
        Assert.Empty(await DepositsAsync(fx));
        var after = await RowAsync(fx, created.Value.AppointmentId);
        Assert.Equal("Cancelled", after.Status);
        Assert.Equal(before.ConsultationPriceSnapshot, after.ConsultationPriceSnapshot);
        Assert.Equal(before.ConsultationCurrency, after.ConsultationCurrency);
        Assert.Equal(before.RequiredDepositAmount, after.RequiredDepositAmount);
        Assert.Equal(before.CreatedAt, after.CreatedAt);

        // Paying again later still refuses; nothing is charged.
        var again = await PayAtAsync(fx, fx.UserId, created.Value.AppointmentId, Now.AddMinutes(31));
        Assert.Equal(MealPlanOutcome.Conflict, again.Outcome);
        Assert.Empty(await DepositsAsync(fx));
    }

    [Fact]
    public async Task Fr068_unexpired_hold_blocks_another_user_and_an_expired_one_releases_the_slot()
    {
        var fx = await Fixture.CreateAsync();
        var other = await SeedSecondUserAsync(fx);
        var slot = await SeedSlotAsync(fx);
        var first = await CreateAtAsync(fx, fx.UserId, slot, Now);

        // Inside the hold: the time is not offered and cannot be booked by someone else.
        var during = await fx.CreateService(Now.AddMinutes(29)).ListBookableAsync(
            other, fx.DietitianId, "Online", CancellationToken.None);
        Assert.DoesNotContain(during.Value!.Items, item => item.AvailabilityId == slot);
        var blocked = await CreateAtAsync(fx, other, slot, Now.AddMinutes(29));
        Assert.Equal(MealPlanOutcome.Conflict, blocked.Outcome);

        // After the hold, with no sweep yet and no action by the first user, the slot is free again.
        var afterHold = await fx.CreateService(Now.AddMinutes(31)).ListBookableAsync(
            other, fx.DietitianId, "Online", CancellationToken.None);
        Assert.Contains(afterHold.Value!.Items, item => item.AvailabilityId == slot);
        var second = await CreateAtAsync(fx, other, slot, Now.AddMinutes(31));
        Assert.Equal(MealPlanOutcome.Success, second.Outcome);
        Assert.Equal(other, (await RowAsync(fx, second.Value!.AppointmentId)).UserID);

        var released = await RowAsync(fx, first.Value!.AppointmentId);
        Assert.Equal("Cancelled", released.Status);
        Assert.Equal(55m, released.ConsultationPriceSnapshot);

        // The first user can no longer pay for the released hold.
        var latePay = await PayAtAsync(fx, fx.UserId, first.Value.AppointmentId, Now.AddMinutes(32));
        Assert.Equal(MealPlanOutcome.Conflict, latePay.Outcome);
    }

    [Fact]
    public async Task Fr068_expired_hold_is_reported_as_expired_before_the_sweep_runs()
    {
        var fx = await Fixture.CreateAsync();
        var slot = await SeedSlotAsync(fx);
        var created = await CreateAtAsync(fx, fx.UserId, slot, Now);

        var view = await fx.CreateService(Now.AddMinutes(31)).GetMineAsync(
            fx.UserId, created.Value!.AppointmentId, CancellationToken.None);

        Assert.Equal("PendingDeposit", view.Value!.Status);
        Assert.True(view.Value.HoldExpired);
        Assert.Equal(Now.AddMinutes(30), view.Value.HoldExpiresAt);
    }

    [Fact]
    public async Task Fr068_sweeper_cancels_only_expired_holds_of_every_user_and_leaves_history_alone()
    {
        var fx = await Fixture.CreateAsync();
        var other = await SeedSecondUserAsync(fx);
        var now = Now.UtcDateTime;
        var expiredMine = await SeedHoldAsync(fx, fx.UserId, SlotStart, now.AddMinutes(-31));
        var expiredOther = await SeedHoldAsync(fx, other, SlotStart.AddHours(2), now.AddMinutes(-45));
        var legacyStarted = await SeedHoldAsync(fx, other, Now.AddMinutes(-1), null);
        var fresh = await SeedHoldAsync(fx, other, SlotStart.AddHours(4), now.AddMinutes(-5));
        var legacyFuture = await SeedHoldAsync(fx, fx.UserId, SlotStart.AddHours(6), null);
        var booked = await SeedHoldAsync(fx, fx.UserId, SlotStart.AddHours(8), null, "Booked");
        var rescheduled = await SeedHoldAsync(fx, fx.UserId, SlotStart.AddHours(10), null, "Rescheduled");
        var completed = await SeedHoldAsync(fx, fx.UserId, Now.AddDays(-2), null, "Completed");
        var snapshotsBefore = await SnapshotsAsync(fx);

        var released = await AppointmentHoldSweeper.SweepOnceAsync(fx, now, CancellationToken.None);

        Assert.Equal(3, released);
        Assert.Equal("Cancelled", (await RowAsync(fx, expiredMine)).Status);
        Assert.Equal("Cancelled", (await RowAsync(fx, expiredOther)).Status);
        Assert.Equal("Cancelled", (await RowAsync(fx, legacyStarted)).Status);
        Assert.Equal("PendingDeposit", (await RowAsync(fx, fresh)).Status);
        Assert.Equal("PendingDeposit", (await RowAsync(fx, legacyFuture)).Status);
        Assert.Equal("Booked", (await RowAsync(fx, booked)).Status);
        Assert.Equal("Rescheduled", (await RowAsync(fx, rescheduled)).Status);
        Assert.Equal("Completed", (await RowAsync(fx, completed)).Status);
        Assert.Equal(snapshotsBefore, await SnapshotsAsync(fx));
        Assert.Null((await RowAsync(fx, booked)).CreatedAt);

        // Running again finds nothing new.
        Assert.Equal(0, await AppointmentHoldSweeper.SweepOnceAsync(fx, now, CancellationToken.None));
    }

    [Fact]
    public async Task Fr068_sweeper_does_nothing_without_the_trusted_connection()
    {
        var fx = await Fixture.CreateAsync();
        var hold = await SeedHoldAsync(fx, fx.UserId, SlotStart, Now.UtcDateTime.AddHours(-1));
        fx.TrustedConfigured = false;

        Assert.Null(await AppointmentHoldSweeper.SweepOnceAsync(fx, Now.UtcDateTime, CancellationToken.None));
        Assert.Equal("PendingDeposit", (await RowAsync(fx, hold)).Status);
    }

    [Fact]
    public async Task Fr068_booking_again_releases_the_callers_own_expired_holds()
    {
        var fx = await Fixture.CreateAsync();
        var slotA = await SeedSlotAsync(fx);
        var slotB = await SeedSlotAsync(fx, SlotStart.AddHours(3));
        var first = await CreateAtAsync(fx, fx.UserId, slotA, Now);

        var second = await CreateAtAsync(fx, fx.UserId, slotB, Now.AddMinutes(40));

        Assert.Equal(MealPlanOutcome.Success, second.Outcome);
        Assert.Equal("Cancelled", (await RowAsync(fx, first.Value!.AppointmentId)).Status);
    }

    [Fact]
    public async Task Fr068_reschedule_onto_a_time_held_by_an_expired_hold_releases_it()
    {
        var fx = await Fixture.CreateAsync();
        var other = await SeedSecondUserAsync(fx);
        var original = await BookAndPayAsync(fx, await SeedSlotAsync(fx));
        var target = await SeedSlotAsync(fx, SlotStart.AddHours(5));
        var stale = await CreateAtAsync(fx, other, target, Now);

        var moved = await fx.CreateService(Now.AddMinutes(45)).RescheduleAsync(
            fx.UserId,
            original.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = target, Mode = "Online" },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.Success, moved.Outcome);
        Assert.Equal("Booked", moved.Value!.Status);
        Assert.Equal("Cancelled", (await RowAsync(fx, stale.Value!.AppointmentId)).Status);
        Assert.Equal(Now.AddMinutes(45).UtcDateTime, (await RowAsync(fx, moved.Value.AppointmentId)).CreatedAt);
    }

    // ---- BR-053 and concurrency ---------------------------------------------------------------

    [Fact]
    public async Task Fr068_paying_twice_records_one_deposit_and_returns_the_confirmation()
    {
        var fx = await Fixture.CreateAsync();
        var created = await CreateAtAsync(fx, fx.UserId, await SeedSlotAsync(fx), Now);

        var first = await PayAtAsync(fx, fx.UserId, created.Value!.AppointmentId, Now.AddMinutes(5));
        // Even after the hold would have ended, a confirmed appointment simply reports its confirmation.
        var second = await PayAtAsync(fx, fx.UserId, created.Value.AppointmentId, Now.AddMinutes(50));

        Assert.Equal("Booked", first.Value!.Status);
        Assert.Equal(MealPlanOutcome.Success, second.Outcome);
        Assert.Equal("Booked", second.Value!.Status);
        Assert.Single(await DepositsAsync(fx));
    }

    [Fact]
    public async Task Fr068_payment_confirmed_before_the_sweep_is_never_cancelled_by_it()
    {
        var fx = await Fixture.CreateAsync();
        var created = await CreateAtAsync(fx, fx.UserId, await SeedSlotAsync(fx), Now);
        await PayAtAsync(fx, fx.UserId, created.Value!.AppointmentId, Now.AddMinutes(29));

        var released = await AppointmentHoldSweeper.SweepOnceAsync(fx, Now.AddMinutes(31).UtcDateTime, CancellationToken.None);

        Assert.Equal(0, released);
        Assert.Equal("Booked", (await RowAsync(fx, created.Value.AppointmentId)).Status);
    }

    [Fact]
    public async Task Fr068_sweep_that_wins_the_race_stops_the_payment_from_confirming()
    {
        var fx = await Fixture.CreateAsync();
        var created = await CreateAtAsync(fx, fx.UserId, await SeedSlotAsync(fx), Now);
        var id = created.Value!.AppointmentId;

        // The payment passed its expiry check; before it confirms, the sweeper cancels the hold.
        var racing = new PaymentRace(fx, Now.AddMinutes(29), async () =>
        {
            await using var db = fx.CreateContext();
            var row = await db.Appointments.FirstAsync(item => item.AppointmentID == id);
            row.Status = "Cancelled";
            await db.SaveChangesAsync();
        });
        var paid = await PayAtAsync(fx, fx.UserId, id, Now.AddMinutes(29), racing.CreateService());

        Assert.True(racing.Interleaved);
        Assert.Equal(MealPlanOutcome.Conflict, paid.Outcome);
        Assert.Equal("Cancelled", (await RowAsync(fx, id)).Status);
        // On PostgreSQL the deposit row inserted before the lost confirmation is rolled back with the
        // transaction; the in-memory provider has no transactions, so that part is checked on PostgreSQL.
    }

    [Fact]
    public async Task Fr068_concurrent_payment_that_confirms_first_is_returned_as_the_confirmation()
    {
        var fx = await Fixture.CreateAsync();
        var created = await CreateAtAsync(fx, fx.UserId, await SeedSlotAsync(fx), Now);
        var id = created.Value!.AppointmentId;

        var racing = new PaymentRace(fx, Now.AddMinutes(10), async () =>
        {
            await using var db = fx.CreateContext();
            var row = await db.Appointments.FirstAsync(item => item.AppointmentID == id);
            row.Status = "Booked";
            await db.SaveChangesAsync();
        });
        var paid = await PayAtAsync(fx, fx.UserId, id, Now.AddMinutes(10), racing.CreateService());

        Assert.True(racing.Interleaved);
        Assert.Equal(MealPlanOutcome.Success, paid.Outcome);
        Assert.Equal("Booked", paid.Value!.Status);
    }

    // ---- BR-054 test settlement only -------------------------------------------------------------

    [Fact]
    public async Task Fr068_outside_the_isolated_environment_deposits_are_refused_in_plain_language()
    {
        var fx = await Fixture.CreateAsync(isolatedDeposits: false);
        var created = await CreateAtAsync(fx, fx.UserId, await SeedSlotAsync(fx), Now);

        var paid = await PayAtAsync(fx, fx.UserId, created.Value!.AppointmentId, Now.AddMinutes(1));

        Assert.Equal(MealPlanOutcome.InvalidRequest, paid.Outcome);
        Assert.Contains("not available yet", paid.Message);
        Assert.DoesNotContain("isolatedTestSettle", paid.Message);
        Assert.Empty(await DepositsAsync(fx));
        Assert.Equal("PendingDeposit", (await RowAsync(fx, created.Value.AppointmentId)).Status);
    }

    [Fact]
    public async Task Fr068_isolated_environment_still_requires_the_test_settlement_flag()
    {
        var fx = await Fixture.CreateAsync();
        var created = await CreateAtAsync(fx, fx.UserId, await SeedSlotAsync(fx), Now);

        var paid = await fx.CreateService(Now.AddMinutes(1)).PayDepositAsync(
            fx.UserId,
            created.Value!.AppointmentId,
            new PayAppointmentDepositRequest { Method = "Card", IsolatedTestSettle = false },
            CancellationToken.None);

        Assert.Equal(MealPlanOutcome.InvalidRequest, paid.Outcome);
        Assert.Contains("Only test deposits", paid.Message);
        Assert.Empty(await DepositsAsync(fx));
    }

    private static async Task<List<string>> SnapshotsAsync(Fixture fx)
    {
        await using var db = fx.CreateContext();
        return (await db.Appointments.AsNoTracking().OrderBy(item => item.AppointmentID).ToListAsync())
            .Select(item => $"{item.AppointmentID}|{item.ConsultationPriceSnapshot}|{item.ConsultationCurrency}|{item.RequiredDepositAmount}|{item.StartsAt:O}|{item.EndsAt:O}")
            .ToList();
    }

    /// <summary>
    /// Runs the real payment against the fixture. When the trusted transaction saves the deposit row,
    /// a concurrent request commits first (another context), as when two requests interleave.
    /// </summary>
    private sealed class PaymentRace(Fixture fx, DateTimeOffset now, Func<Task> concurrent) : IUserDatabase, ITrustedDatabase
    {
        public bool Interleaved { get; private set; }
        public bool IsConfigured => true;

        private Task RunConcurrentAsync() => concurrent();

        public AppointmentBookingService CreateService() =>
            new(
                this,
                this,
                new FixedTimeProvider(now),
                new FakeHostEnvironment("Fr060Isolated"),
                Options.Create(new AppointmentBookingOptions { IsolatedTestDepositsEnabled = true }));

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken) =>
            fx.BeginAsync(userId, cancellationToken);

        Task<UserDatabaseScope> ITrustedDatabase.BeginAsync(CancellationToken cancellationToken)
        {
            using var template = fx.CreateContext();
            var options = (DbContextOptions<ApplicationDbContext>)template.GetService<IDbContextOptions>();
            var builder = new DbContextOptionsBuilder<ApplicationDbContext>(options)
                .AddInterceptors(new ConcurrentFirst(this));
            return Task.FromResult(UserDatabaseScope.ForTests(new ApplicationDbContext(builder.Options)));
        }

        private sealed class ConcurrentFirst(PaymentRace owner) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
        {
            public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
                Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
                Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
            {
                var savingDeposit = eventData.Context!.ChangeTracker.Entries<Payment>()
                    .Any(entry => entry.State == EntityState.Added);
                if (savingDeposit && !owner.Interleaved)
                {
                    owner.Interleaved = true;
                    await owner.RunConcurrentAsync();
                }

                return result;
            }
        }
    }
}
