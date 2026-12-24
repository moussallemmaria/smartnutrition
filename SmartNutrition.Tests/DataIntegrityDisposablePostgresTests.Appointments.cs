using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Npgsql;
using SmartNutrition.Models.Professional;
using SmartNutrition.Payments;
using SmartNutrition.Planning;
using SmartNutrition.Professional;
using Xunit;
using Xunit.Abstractions;

namespace SmartNutrition.Tests;

/// <summary>
/// NFR-006, appointments and deposits: two sessions at once on a local copy of the isolated project's structure
/// (synthetic rows only), with the real services, logins and triggers and the in-memory payment simulator.
/// With <c>withLock: false</c> the application's own locks are left out, so only the database rules remain. The
/// loser is then refused, or stopped by PostgreSQL as a deadlock; the application's lock prevents that error.
/// </summary>
public partial class DataIntegrityDisposablePostgresTests(ITestOutputHelper output)
{
    private const string AdvisoryLock = "pg_advisory_xact_lock";
    private const string RowLock = "FOR UPDATE";
    private const string Active = "'PendingDeposit', 'Booked'";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_users_booking_the_same_time_make_one_booking(bool withLock)
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        var deadlocks = 0;
        for (var i = 0; i < Repeats; i++)
        {
            var c = await Clinic.CreateAsync(w);
            var (first, second) = (await c.AddPersonAsync("User"), await c.AddPersonAsync("User"));
            var pair = new Pair(withLock) { MeetAt = withLock ? [AdvisoryLock] : [] };
            var results = await Task.WhenAll(
                OutcomeAsync(c.BookAsync(first, pair), withLock), OutcomeAsync(c.BookAsync(second, pair), withLock));

            Assert.True(pair.Met);
            Assert.Single(results, outcome => outcome == MealPlanOutcome.Success);
            Assert.Single(results, outcome => outcome is null or MealPlanOutcome.Conflict);
            Assert.Equal(1, await c.AppointmentsAsync(Active));
            deadlocks += results.Count(outcome => outcome is null);
        }

        output.WriteLine($"loser stopped as a deadlock: {deadlocks} of {Repeats}");
    }

    /// <summary>Shows that the check above detects a double booking: no application lock and no database rule.</summary>
    [Fact]
    public async Task Control_without_lock_and_overlap_rule_the_same_time_is_booked_twice()
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        const string rule = "\"EX_Appointments_Dietitian_NoOverlap\"";
        var definition = await w.ScalarAsync<string>(
            "SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'EX_Appointments_Dietitian_NoOverlap'");
        var c = await Clinic.CreateAsync(w);
        var (first, second) = (await c.AddPersonAsync("User"), await c.AddPersonAsync("User"));
        await w.ExecuteAsync($"ALTER TABLE \"Appointments\" DROP CONSTRAINT {rule}");
        try
        {
            var pair = new Pair(withLock: false);
            await Task.WhenAll(c.BookAsync(first, pair), c.BookAsync(second, pair));
            Assert.Equal(2, await c.AppointmentsAsync(Active));
        }
        finally
        {
            await w.ExecuteAsync($"DELETE FROM \"Appointments\" WHERE \"DietitianID\" = '{c.Dietitian}'");
            await w.ExecuteAsync($"ALTER TABLE \"Appointments\" ADD CONSTRAINT {rule} {definition}");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_same_booking_request_twice_is_one_appointment(bool withLock)
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        for (var i = 0; i < Repeats; i++)
        {
            var c = await Clinic.CreateAsync(w);
            var user = await c.AddPersonAsync("User");
            var pair = new Pair(withLock) { MeetAt = withLock ? [AdvisoryLock] : [] };
            var results = await Task.WhenAll(c.BookAsync(user, pair, "same-key"), c.BookAsync(user, pair, "same-key"));

            Assert.True(pair.Met);
            Assert.All(results, result => Assert.Equal(MealPlanOutcome.Success, result.Outcome));
            Assert.Equal(results[0].Value!.AppointmentId, results[1].Value!.AppointmentId);
            Assert.Equal(1, await w.CountAsync("Appointments", user));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_payment_attempts_at_once_leave_one_open_attempt(bool withLock)
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        for (var i = 0; i < Repeats; i++)
        {
            var c = await Clinic.CreateAsync(w);
            var user = await c.AddPersonAsync("User");
            var appointment = (await c.BookAsync(user)).Value!.AppointmentId;
            var pair = new Pair(withLock) { MeetAt = [RowLock] };
            var results = await Task.WhenAll(new[] { "Card", "OMT" }.Select(method =>
                c.Payments(pair).StartAttemptAsync(user, appointment, method, default)));

            Assert.True(pair.Met);
            Assert.Single(results, result => result.Outcome == MealPlanOutcome.Success);
            Assert.Single(results, result => result.Outcome == MealPlanOutcome.Conflict);
            Assert.Equal(1, await w.CountAsync("Payments", user));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_same_payment_result_twice_is_one_deposit(bool appReturn)
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        for (var i = 0; i < Repeats; i++)
        {
            var c = await Clinic.CreateAsync(w);
            var user = await c.AddPersonAsync("User");
            var (appointment, payment, callback) = await c.PaidAtProviderAsync(user);
            var pair = new Pair(withLock: true) { MeetAt = [RowLock] };
            Task Deliver() => c.Payments(pair).HandleCallbackAsync(PaymentProviderNames.Simulated, callback, default);
            await Task.WhenAll(
                Deliver(),
                appReturn ? c.Payments(pair).VerifyAttemptAsync(user, appointment, payment, default) : Deliver());

            Assert.True(pair.Met);
            Assert.Equal(("Booked", "Succeeded"), await c.StateAsync(appointment));
            Assert.Equal(1, await w.CountAsync("Payments", user));
            Assert.Equal(1L, await w.ScalarAsync<long>($"SELECT count(*) FROM \"PaymentCallbackEvents\" WHERE \"PaymentID\" = '{payment}'"));
        }
    }

    [Fact]
    public async Task Paying_while_the_hold_expires_is_booked_and_paid_or_cancelled_and_returned()
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        // The payment result arrives from 80 ms before to 34 ms after the hold ends, while the release job keeps running.
        var states = new List<(string, string)>();
        foreach (var batch in Enumerable.Range(0, Repeats).Select(i => TimeSpan.FromMilliseconds((i * 6) - 80)).Chunk(5))
        {
            states.AddRange(await Task.WhenAll(batch.Select(async offset =>
            {
                var c = await Clinic.CreateAsync(w);
                var user = await c.AddPersonAsync("User");
                var appointment = (await c.BookAsync(user)).Value!.AppointmentId;
                var end = DateTimeOffset.UtcNow.AddSeconds(3);
                await w.ExecuteAsync("BEGIN; SET LOCAL session_replication_role = replica; "
                    + $"UPDATE \"Appointments\" SET \"CreatedAt\" = '{end:O}'::timestamptz - interval '30 minutes' WHERE \"AppointmentID\" = '{appointment}'; COMMIT");
                var (_, _, callback) = await c.PaidAtProviderAsync(user, appointment);
                Assert.True(DateTimeOffset.UtcNow < end.AddMilliseconds(-150), "Set-up took too long.");

                async Task ReleaseAsync()
                {
                    await DelayUntilAsync(end.AddMilliseconds(-20));
                    while (DateTimeOffset.UtcNow < end.AddMilliseconds(150))
                    {
                        await AppointmentHoldSweeper.SweepOnceAsync(w.Trusted(), DateTime.UtcNow, default);
                    }
                }

                async Task PayAsync()
                {
                    await DelayUntilAsync(end + offset);
                    await c.Payments().HandleCallbackAsync(PaymentProviderNames.Simulated, callback, default);
                }

                await Task.WhenAll(ReleaseAsync(), PayAsync());
                return await c.StateAsync(appointment);
            })));
        }

        Report(states);
        Assert.All(states, state => Assert.Contains(state, new[] { ("Booked", "Succeeded"), ("Cancelled", "Reversed") }));
        Assert.Equal(2, states.Distinct().Count()); // both endings happened
    }

    [Fact]
    public async Task Paying_while_the_user_cancels_is_booked_and_paid_or_cancelled_and_returned()
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        var states = new List<(string, string)>();
        for (var i = 0; i < Repeats; i++)
        {
            // Starts in five hours: once booked, it can no longer be cancelled by the user (24-hour rule).
            var c = await Clinic.CreateAsync(w, startsInHours: 5);
            var user = await c.AddPersonAsync("User");
            var (appointment, _, callback) = await c.PaidAtProviderAsync(user);
            // Alternately before the payment takes its row lock, and while it holds it.
            var pair = new Pair(withLock: true)
            {
                MeetAt = i % 2 == 0 ? [RowLock, "UPDATE public.\"Appointments\""] : ["UPDATE public.\"Appointments\""],
                RowLockDelay = TimeSpan.FromMilliseconds(i),
            };
            await Task.WhenAll(
                c.Payments(pair).HandleCallbackAsync(PaymentProviderNames.Simulated, callback, default),
                c.Bookings(pair).CancelAsync(user, appointment, default));

            Assert.True(pair.Met);
            states.Add(await c.StateAsync(appointment));
        }

        Report(states);
        Assert.All(states, state => Assert.Contains(state, new[] { ("Booked", "Succeeded"), ("Cancelled", "Reversed") }));
        Assert.Equal(2, states.Distinct().Count()); // both endings happened
    }

    [Fact]
    public async Task Rescheduling_twice_makes_one_replacement_that_keeps_the_deposit()
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        for (var i = 0; i < Repeats; i++)
        {
            var c = await Clinic.CreateAsync(w);
            var user = await c.AddPersonAsync("User");
            var original = await c.BookedAsync(user);
            var pair = new Pair(withLock: true) { MeetAt = [AdvisoryLock] };
            var results = await Task.WhenAll(new[] { 1, 2 }.Select(slot => c.MoveAsync(user, original, slot, pair)));

            Assert.True(pair.Met);
            var moved = Assert.Single(results, result => result.Outcome == MealPlanOutcome.Success);
            Assert.Single(results, result => result.Outcome == MealPlanOutcome.Conflict);
            Assert.Equal(2, await w.CountAsync("Appointments", user));
            Assert.Equal("Rescheduled", (await c.StateAsync(original)).Appointment);
            Assert.Equal(("Booked", "Succeeded"), await c.StateAsync(moved.Value!.AppointmentId));
            Assert.Equal(1, await w.CountAsync("Payments", user));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Moving_to_a_time_another_user_is_booking_gives_it_to_one_of_them(bool withLock)
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        var moves = 0;
        for (var i = 0; i < Repeats; i++)
        {
            var c = await Clinic.CreateAsync(w);
            var (mover, other) = (await c.AddPersonAsync("User"), await c.AddPersonAsync("User"));
            var original = await c.BookedAsync(mover);
            var pair = new Pair(withLock) { MeetAt = withLock ? [AdvisoryLock] : [] };
            var move = c.MoveAsync(mover, original, 1, pair);
            var outcomes = await Task.WhenAll(
                OutcomeAsync(move, withLock), OutcomeAsync(c.BookAsync(other, pair, slot: 1), withLock));

            Assert.True(pair.Met);
            var moved = outcomes[0] == MealPlanOutcome.Success;
            Assert.True(outcomes[moved ? 1 : 0] is null or MealPlanOutcome.Conflict);
            Assert.True(moved || outcomes[1] == MealPlanOutcome.Success);
            var holder = moved ? (await move).Value!.AppointmentId : original;
            Assert.Equal(("Booked", "Succeeded"), await c.StateAsync(holder));
            Assert.Equal(moved ? 1 : 2, await c.AppointmentsAsync(Active));
            Assert.Equal(1, await w.CountAsync("Payments", mover));
            moves += moved ? 1 : 0;
        }

        output.WriteLine($"moved {moves}, booked by the other user {Repeats - moves}");
    }

    [Fact]
    public async Task A_failed_booking_or_payment_changes_nothing_and_can_be_repeated()
    {
        if (World.TryCreate() is not { } w) return;
        await using var _ = w;
        var c = await Clinic.CreateAsync(w);
        var user = await c.AddPersonAsync("User");
        var fail = new Pair(withLock: true) { FailAfterSave = true };

        await Assert.ThrowsAsync<InvalidOperationException>(() => c.BookAsync(user, fail));
        Assert.Equal(0, await w.CountAsync("Appointments", user));

        var (appointment, payment, callback) = await c.PaidAtProviderAsync(user);
        Task<DepositCallbackOutcome> Deliver(Pair? pair) =>
            c.Payments(pair).HandleCallbackAsync(PaymentProviderNames.Simulated, callback, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Deliver(fail));
        Assert.Equal(("PendingDeposit", "Pending"), await c.StateAsync(appointment));
        Assert.Equal(0L, await w.ScalarAsync<long>($"SELECT count(*) FROM \"PaymentCallbackEvents\" WHERE \"PaymentID\" = '{payment}'"));

        Assert.Equal(DepositCallbackOutcome.Applied, await Deliver(null));
        Assert.Equal(("Booked", "Succeeded"), await c.StateAsync(appointment));
    }

    /// <summary>Null when PostgreSQL stopped this session as a deadlock, accepted only without the application's lock.</summary>
    private static async Task<MealPlanOutcome?> OutcomeAsync(Task<MealPlanResult<AppointmentBookingResponse>> request, bool withLock)
    {
        try
        {
            return (await request).Outcome;
        }
        catch (InvalidOperationException exception) when (
            !withLock && exception.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected })
        {
            return null;
        }
    }

    private void Report(IEnumerable<(string, string)> states) =>
        output.WriteLine(string.Join("; ", states.GroupBy(state => state).Select(group => $"{group.Key}: {group.Count()}")));

    private static async Task DelayUntilAsync(DateTimeOffset moment)
    {
        var wait = moment - DateTimeOffset.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
    }

    /// <summary>One synthetic verified dietitian with three open times, and a payment simulator of its own.</summary>
    private sealed class Clinic
    {
        private readonly World _world;
        private readonly DepositPaymentServiceTests.Fx _simulator;
        private readonly Guid[] _slots = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

        private Clinic(World world, DepositPaymentServiceTests.Fx simulator) => (_world, _simulator) = (world, simulator);

        public Guid Dietitian { get; private set; }

        public static async Task<Clinic> CreateAsync(World world, int startsInHours = 72)
        {
            var simulator = await DepositPaymentServiceTests.Fx.CreateAsync();
            simulator.Clock.Set(DateTimeOffset.UtcNow);
            var clinic = new Clinic(world, simulator);
            clinic.Dietitian = await clinic.AddPersonAsync("Dietitian");
            var values = string.Join(", ", clinic._slots.Select((slot, index) =>
                $"('{slot}', '{clinic.Dietitian}', now() + interval '{startsInHours + (2 * index)} hours', now() + interval '{startsInHours + (2 * index) + 1} hours', 'Online', 'Open')"));
            await clinic.TrustedAsync(
                "INSERT INTO public.\"Dietitians\" (\"DietitianID\", \"VerificationStatus\", \"ConsultationPrice\", \"ConsultationCurrency\", \"OffersOnline\", \"OffersInPerson\") "
                + $"VALUES ('{clinic.Dietitian}', 'Verified', 55, 'USD', true, false)");
            await world.ExecuteAsync(
                "INSERT INTO \"DietitianAvailability\" (\"AvailabilityID\", \"DietitianID\", \"StartsAt\", \"EndsAt\", \"Mode\", \"Status\") VALUES " + values);
            return clinic;
        }

        public async Task<Guid> AddPersonAsync(string role)
        {
            var id = Guid.NewGuid();
            await _world.ExecuteAsync($"INSERT INTO auth.users (id, email) VALUES ('{id}', '{id:N}@example.test')");
            await TrustedAsync(
                "INSERT INTO public.\"Users\" (\"UserID\", \"FullName\", \"Email\", \"Role\", \"CreatedAt\") "
                + $"VALUES ('{id}', 'NFR006 Synthetic', '{id:N}@example.test', '{role}', now())");
            return id;
        }

        public DepositPaymentService Payments(Pair? pair = null) =>
            new(_world.Database(pair), _world.Trusted(pair), _simulator.Catalog(), TimeProvider.System);

        public AppointmentBookingService Bookings(Pair? pair = null) =>
            new(_world.Database(pair), _world.Trusted(pair), TimeProvider.System,
                new HostingEnvironment { EnvironmentName = Environments.Production }, null, Payments(pair));

        public Task<MealPlanResult<AppointmentBookingResponse>> BookAsync(Guid user, Pair? pair = null, string? key = null, int slot = 0) =>
            Bookings(pair).CreateAsync(user, new CreateAppointmentBookingRequest
            {
                DietitianId = Dietitian, AvailabilityId = _slots[slot], Mode = "Online", IdempotencyKey = key,
            }, default);

        public Task<MealPlanResult<AppointmentBookingResponse>> MoveAsync(Guid user, Guid appointment, int slot, Pair? pair) =>
            Bookings(pair).RescheduleAsync(user, appointment, new RescheduleAppointmentRequest { AvailabilityId = _slots[slot] }, default);

        /// <summary>An unconfirmed appointment whose deposit is paid at the simulator; its result is not delivered yet.</summary>
        public async Task<(Guid Appointment, Guid Payment, ProviderCallbackEnvelope Callback)> PaidAtProviderAsync(Guid user, Guid? booked = null)
        {
            var appointment = booked ?? (await BookAsync(user)).Value!.AppointmentId;
            _simulator.Clock.Set(DateTimeOffset.UtcNow);
            var attempt = (await Payments().StartAttemptAsync(user, appointment, "Card", default)).Value!;
            var reference = await _world.ScalarAsync<string>($"SELECT \"ProviderReference\" FROM \"Payments\" WHERE \"PaymentID\" = '{attempt.PaymentId}'");
            var token = attempt.CheckoutPath![(attempt.CheckoutPath!.IndexOf("#token=", StringComparison.Ordinal) + 7)..];
            var submission = _simulator.Simulator.Submit(reference, token, SimulatedCheckoutAction.Pay);
            Assert.True(submission.Accepted, submission.RefusalCode);
            return (appointment, attempt.PaymentId, submission.Callback!);
        }

        public async Task<Guid> BookedAsync(Guid user)
        {
            var (appointment, _, callback) = await PaidAtProviderAsync(user);
            Assert.Equal(DepositCallbackOutcome.Applied, await Payments().HandleCallbackAsync(PaymentProviderNames.Simulated, callback, default));
            return appointment;
        }

        public Task<long> AppointmentsAsync(string statuses) =>
            _world.ScalarAsync<long>($"SELECT count(*) FROM \"Appointments\" WHERE \"DietitianID\" = '{Dietitian}' AND \"Status\" IN ({statuses})");

        public async Task<(string Appointment, string Payment)> StateAsync(Guid appointment) => (
            await _world.ScalarAsync<string>($"SELECT \"Status\" FROM \"Appointments\" WHERE \"AppointmentID\" = '{appointment}'"),
            await _world.ScalarAsync<string>($"SELECT coalesce(string_agg(\"Status\", '+'), 'none') FROM \"Payments\" WHERE \"AppointmentID\" = '{appointment}'"));

        private async Task TrustedAsync(string sql)
        {
            await using var scope = await _world.Trusted().BeginAsync(default);
            await scope.Db.Database.ExecuteSqlRawAsync(sql);
            await scope.CommitAsync(default);
        }
    }
}
