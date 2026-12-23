using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;
using SmartNutrition.Models.Professional;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;

namespace SmartNutrition.Tests;

// FR-063 duplicate protection, corrected 2026-12-12 during FR-067 verification: a booking key that
// points at a Cancelled / Rescheduled / Completed appointment must start a genuinely new booking
// (fresh id, current price), while a real duplicate of an in-progress request is still replayed,
// including when two identical requests race to insert.
public sealed partial class AppointmentBookingServiceTests
{
    private static Task<MealPlanResult<AppointmentBookingResponse>> CreateWithKeyAsync(
        Fixture fx, Guid availabilityId, string key, string mode = "Online", AppointmentBookingService? service = null) =>
        (service ?? fx.CreateService()).CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest
            {
                DietitianId = fx.DietitianId,
                AvailabilityId = availabilityId,
                Mode = mode,
                IdempotencyKey = key,
            },
            CancellationToken.None);

    private static async Task<Appointment> AppointmentRowAsync(Fixture fx, Guid id)
    {
        await using var db = fx.CreateContext();
        return await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == id);
    }

    private static async Task<int> AppointmentCountAsync(Fixture fx)
    {
        await using var db = fx.CreateContext();
        return await db.Appointments.CountAsync();
    }

    [Fact]
    public async Task Idempotency_double_tap_on_an_in_progress_booking_returns_the_same_appointment()
    {
        var fx = await Fixture.CreateAsync();
        var window = await fx.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");

        var first = await CreateWithKeyAsync(fx, window, "visit-1");
        var second = await CreateWithKeyAsync(fx, window, "visit-1");

        Assert.Equal(MealPlanOutcome.Success, second.Outcome);
        Assert.Equal(first.Value!.AppointmentId, second.Value!.AppointmentId);
        Assert.Equal("PendingDeposit", second.Value.Status);
        Assert.Equal(1, await AppointmentCountAsync(fx));

        // Still replayed once paid (a late duplicate after the deposit).
        await fx.CreateService().PayDepositAsync(
            fx.UserId, first.Value.AppointmentId,
            new PayAppointmentDepositRequest { Method = "Card", IsolatedTestSettle = true },
            CancellationToken.None);
        var late = await CreateWithKeyAsync(fx, window, "visit-1");
        Assert.Equal(first.Value.AppointmentId, late.Value!.AppointmentId);
        Assert.Equal("Booked", late.Value.Status);
        Assert.Equal(1, await AppointmentCountAsync(fx));
    }

    [Fact]
    public async Task Idempotency_rebooking_a_slot_freed_by_reschedule_creates_a_new_appointment_at_the_current_price()
    {
        var fx = await Fixture.CreateAsync();
        var slot = await fx.SeedAvailabilityAsync(Now.AddDays(2), Now.AddDays(2).AddHours(1), "Online");
        var other = await fx.SeedAvailabilityAsync(Now.AddDays(4), Now.AddDays(4).AddHours(1), "Online");
        const string sameKey = "dietitian:slot:Online"; // the old app's per-slot key

        var original = await CreateWithKeyAsync(fx, slot, sameKey);
        await fx.CreateService().PayDepositAsync(
            fx.UserId, original.Value!.AppointmentId,
            new PayAppointmentDepositRequest { Method = "Card", IsolatedTestSettle = true },
            CancellationToken.None);
        var moved = await fx.CreateService().RescheduleAsync(
            fx.UserId, original.Value.AppointmentId,
            new RescheduleAppointmentRequest { AvailabilityId = other, Mode = "Online" },
            CancellationToken.None);
        Assert.Equal(MealPlanOutcome.Success, moved.Outcome);
        await fx.SetPriceAsync(80m, "USD");

        var rebooked = await CreateWithKeyAsync(fx, slot, sameKey);

        Assert.Equal(MealPlanOutcome.Success, rebooked.Outcome);
        Assert.NotEqual(original.Value.AppointmentId, rebooked.Value!.AppointmentId);
        Assert.Equal("PendingDeposit", rebooked.Value.Status);
        Assert.Equal(80m, rebooked.Value.ConsultationPriceSnapshot);
        Assert.Equal(40m, rebooked.Value.RequiredDepositAmount);

        // History is untouched.
        var old = await AppointmentRowAsync(fx, original.Value.AppointmentId);
        Assert.Equal("Rescheduled", old.Status);
        Assert.Equal(55m, old.ConsultationPriceSnapshot);
        Assert.Equal(27.50m, old.RequiredDepositAmount);
        var replacement = await AppointmentRowAsync(fx, moved.Value!.AppointmentId);
        Assert.Equal(55m, replacement.ConsultationPriceSnapshot);

        // A duplicate of the new attempt replays the new appointment, not the old one.
        var duplicate = await CreateWithKeyAsync(fx, slot, sameKey);
        Assert.Equal(rebooked.Value.AppointmentId, duplicate.Value!.AppointmentId);
        Assert.Equal(3, await AppointmentCountAsync(fx));
    }

    [Fact]
    public async Task Idempotency_rebooking_after_cancellation_creates_a_new_appointment_and_only_an_unexpired_hold_is_replayed()
    {
        var fx = await Fixture.CreateAsync();
        var slot = await fx.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        const string key = "per-slot-key";

        var first = await CreateWithKeyAsync(fx, slot, key);
        var cancelled = await fx.CreateService().CancelAsync(fx.UserId, first.Value!.AppointmentId, CancellationToken.None);
        Assert.Equal("Cancelled", cancelled.Value!.Status);
        await fx.SetPriceAsync(80m, "USD");

        var second = await CreateWithKeyAsync(fx, slot, key);
        Assert.Equal(MealPlanOutcome.Success, second.Outcome);
        Assert.NotEqual(first.Value.AppointmentId, second.Value!.AppointmentId);
        Assert.Equal(80m, second.Value.ConsultationPriceSnapshot);
        Assert.Equal(40m, second.Value.RequiredDepositAmount);
        Assert.Equal(55m, (await AppointmentRowAsync(fx, first.Value.AppointmentId)).ConsultationPriceSnapshot);

        // The new hold is unpaid but still inside its 30-minute hold (FR-068), so it is still in
        // progress: a duplicate 20 minutes on replays it rather than creating a second hold.
        var third = await CreateWithKeyAsync(fx, slot, key, service: fx.CreateService(Now.AddMinutes(20)));
        Assert.Equal(MealPlanOutcome.Success, third.Outcome);
        Assert.Equal(second.Value.AppointmentId, third.Value!.AppointmentId);
        Assert.Equal("PendingDeposit", third.Value.Status);
        Assert.Equal(2, await AppointmentCountAsync(fx));

        // FR-068: 45 minutes on, that hold has expired. It is cancelled and never replayed; the same
        // key now books the slot afresh.
        var fourth = await CreateWithKeyAsync(fx, slot, key, service: fx.CreateService(Now.AddMinutes(45)));
        Assert.Equal(MealPlanOutcome.Success, fourth.Outcome);
        Assert.NotEqual(second.Value.AppointmentId, fourth.Value!.AppointmentId);
        Assert.Equal("PendingDeposit", fourth.Value.Status);
        Assert.Equal("Cancelled", (await AppointmentRowAsync(fx, second.Value.AppointmentId)).Status);
        Assert.Equal(3, await AppointmentCountAsync(fx));
    }

    [Fact]
    public async Task Idempotency_never_replays_a_key_used_for_another_dietitian()
    {
        var fx = await Fixture.CreateAsync();
        var slot = await fx.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");
        var otherDietitian = Guid.NewGuid();
        await fx.SeedDietitianAsync(otherDietitian, "FR063 Other Dietitian");
        var otherSlot = Guid.NewGuid();
        await using (var db = fx.CreateContext())
        {
            db.DietitianAvailability.Add(new DietitianAvailability
            {
                AvailabilityID = otherSlot,
                DietitianID = otherDietitian,
                StartsAt = Now.AddDays(3).UtcDateTime,
                EndsAt = Now.AddDays(3).AddHours(1).UtcDateTime,
                Mode = "Online",
                Status = "Open",
            });
            await db.SaveChangesAsync();
        }

        var withOther = await fx.CreateService().CreateAsync(
            fx.UserId,
            new CreateAppointmentBookingRequest { DietitianId = otherDietitian, AvailabilityId = otherSlot, Mode = "Online", IdempotencyKey = "reused" },
            CancellationToken.None);
        var withMine = await CreateWithKeyAsync(fx, slot, "reused");

        Assert.Equal(MealPlanOutcome.Success, withMine.Outcome);
        Assert.NotEqual(withOther.Value!.AppointmentId, withMine.Value!.AppointmentId);
        Assert.Equal(fx.DietitianId, (await AppointmentRowAsync(fx, withMine.Value.AppointmentId)).DietitianID);
    }

    [Fact]
    public async Task Idempotency_concurrent_identical_requests_insert_one_row_and_both_get_it()
    {
        var fx = await Fixture.CreateAsync();
        var slot = await fx.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");

        var database = new RacingDatabase(fx, insertWinner: null);
        var results = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() => CreateWithKeyAsync(fx, slot, "tap", service: database.CreateService()))));

        Assert.Equal(1, await AppointmentCountAsync(fx));
        var ids = results.Where(item => item.Outcome == MealPlanOutcome.Success).Select(item => item.Value!.AppointmentId).Distinct().ToList();
        Assert.Single(ids);
        // Losers of the insert race are answered with the winner's appointment, not an error.
        Assert.All(results, item => Assert.Equal(MealPlanOutcome.Success, item.Outcome));
    }

    [Fact]
    public async Task Idempotency_a_request_that_loses_the_insert_race_returns_the_winners_appointment()
    {
        var fx = await Fixture.CreateAsync();
        var slot = await fx.SeedAvailabilityAsync(Now.AddDays(1), Now.AddDays(1).AddHours(1), "Online");

        // The duplicate's checks pass; just before it inserts, an identical request commits first.
        var winner = await CreateWithKeyAsync(fx, slot, "race");
        Assert.Equal(MealPlanOutcome.Success, winner.Outcome);
        Guid winnerId = winner.Value!.AppointmentId;
        await using (var db = fx.CreateContext())
        {
            db.Appointments.Remove(await db.Appointments.SingleAsync(item => item.AppointmentID == winnerId));
            await db.SaveChangesAsync();
        }

        var racing = new RacingDatabase(fx, async () =>
        {
            await using var db = fx.CreateContext();
            db.Appointments.Add(new Appointment
            {
                AppointmentID = winnerId,
                UserID = fx.UserId,
                DietitianID = fx.DietitianId,
                StartsAt = Now.AddDays(1).UtcDateTime,
                EndsAt = Now.AddDays(1).AddHours(1).UtcDateTime,
                Mode = "Online",
                Status = "PendingDeposit",
                ConsultationPriceSnapshot = 55m,
                ConsultationCurrency = "USD",
                RequiredDepositAmount = 27.5m,
            });
            await db.SaveChangesAsync();
        });
        var loser = await CreateWithKeyAsync(fx, slot, "race", service: racing.CreateService());

        Assert.True(racing.WinnerInserted);
        Assert.Equal(MealPlanOutcome.Success, loser.Outcome);
        Assert.Equal(winnerId, loser.Value!.AppointmentId);
        Assert.Equal(1, await AppointmentCountAsync(fx));
    }

    /// <summary>
    /// Runs the real service against the fixture. When the service is about to insert the
    /// appointment, an identical request "commits first" with the same id, as in a true race
    /// where both passed every check before either inserted.
    /// </summary>
    private sealed class RacingDatabase(Fixture fx, Func<Task>? insertWinner) : IUserDatabase, ITrustedDatabase
    {
        public bool WinnerInserted { get; private set; }
        public bool IsConfigured => true;

        public AppointmentBookingService CreateService() =>
            new(
                this,
                this,
                new FixedTimeProvider(Now),
                new FakeHostEnvironment("Fr060Isolated"),
                Options.Create(new AppointmentBookingOptions { IsolatedTestDepositsEnabled = true }));

        public Task<UserDatabaseScope> BeginAsync(Guid userId, CancellationToken cancellationToken)
        {
            using var template = fx.CreateContext();
            var options = (DbContextOptions<ApplicationDbContext>)template.GetService<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptions>();
            var builder = new DbContextOptionsBuilder<ApplicationDbContext>(options);
            if (insertWinner is not null)
            {
                builder.AddInterceptors(new WinnerFirst(this));
            }

            return Task.FromResult(UserDatabaseScope.ForTests(new PostgresLikeKeyContext(builder.Options)));
        }

        Task<UserDatabaseScope> ITrustedDatabase.BeginAsync(CancellationToken cancellationToken) =>
            ((ITrustedDatabase)fx).BeginAsync(cancellationToken);

        private sealed class WinnerFirst(RacingDatabase owner) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
        {
            public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
                Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
                Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
            {
                var inserting = eventData.Context!.ChangeTracker.Entries<Appointment>()
                    .Any(entry => entry.State == EntityState.Added);
                if (inserting && !owner.WinnerInserted)
                {
                    owner.WinnerInserted = true;
                    await owner.InsertWinnerAsync();
                }

                return result;
            }
        }

        private Task InsertWinnerAsync() => insertWinner!();
    }

    /// <summary>
    /// PostgreSQL rejects a second insert of the same primary key and Npgsql surfaces it as
    /// DbUpdateException; the in-memory provider throws ArgumentException instead. This context
    /// reports the collision the way production does, so the service's real handling is tested.
    /// </summary>
    private sealed class PostgresLikeKeyContext(DbContextOptions<ApplicationDbContext> options)
        : ApplicationDbContext(options)
    {
        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            try
            {
                return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            }
            catch (ArgumentException exception) when (exception.Message.Contains("same key", StringComparison.Ordinal))
            {
                throw new DbUpdateException("duplicate key value violates unique constraint \"PK_Appointments\"", exception);
            }
        }
    }
}
