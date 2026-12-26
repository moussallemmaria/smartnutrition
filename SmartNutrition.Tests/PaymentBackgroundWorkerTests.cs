using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Data;
using SmartNutrition.Payments;
using SmartNutrition.Professional;
using Xunit;
using Fx = SmartNutrition.Tests.DepositPaymentServiceTests.Fx;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-069 Phase 5: background payment verification and reversal retries, run by the FR-068 hold sweeper after
/// its sweep. In-memory database, simulated provider, adjustable clock: no real waits except the shutdown test.
/// The PostgreSQL locks and triggers are not exercised here (see the rollback-only verification and its limits).
/// </summary>
public sealed class PaymentBackgroundWorkerTests
{
    private static readonly DateTimeOffset Start = DepositPaymentServiceTests.Start;
    private static readonly DateTimeOffset HoldDeadline = Start.AddMinutes(25);

    // ---------- Harness ----------

    /// <summary>Counts the DI scopes the processor creates and disposes.</summary>
    private sealed class Probe
    {
        public int Created;
        public int Disposed;
    }

    private static (PaymentBackgroundProcessor Processor, Probe Probe) Processor(Fx fx, PaymentBackgroundOptions? options = null)
    {
        var probe = new Probe();
        var services = new ServiceCollection();
        services.AddScoped(_ => new CountingScope(probe));
        services.AddScoped(provider =>
        {
            provider.GetRequiredService<CountingScope>();
            return fx.Service();
        });
        var root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var processor = new PaymentBackgroundProcessor(
            root.GetRequiredService<IServiceScopeFactory>(),
            fx.Catalog(),
            fx,
            Microsoft.Extensions.Options.Options.Create(new PaymentOptions { Background = options ?? new PaymentBackgroundOptions() }),
            NullLogger<PaymentBackgroundProcessor>.Instance);
        return (processor, probe);
    }

    private sealed class CountingScope : IAsyncDisposable
    {
        private readonly Probe _probe;

        public CountingScope(Probe probe)
        {
            _probe = probe;
            Interlocked.Increment(ref probe.Created);
        }

        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref _probe.Disposed);
            return ValueTask.CompletedTask;
        }
    }

    private static Task<HoldSweepCycle> CycleAsync(Fx fx, PaymentBackgroundProcessor processor, CancellationToken cancellationToken = default) =>
        AppointmentHoldSweeper.RunCycleAsync(fx, processor, fx.Clock, NullLogger.Instance, cancellationToken);

    private static async Task<string> StatusOf(Fx fx, Guid appointmentId)
    {
        await using var db = fx.Context();
        return (await db.Appointments.AsNoTracking().SingleAsync(item => item.AppointmentID == appointmentId)).Status;
    }

    /// <summary>Another PendingDeposit appointment of the same user, held from the same time as the fixture's.</summary>
    private static async Task<Guid> AddAppointmentAsync(Fx fx, int dayOffset)
    {
        await using var db = fx.Context();
        var template = await db.Appointments.AsNoTracking().FirstAsync(item => item.AppointmentID == fx.AppointmentId);
        var starts = template.StartsAt.AddDays(dayOffset);
        var appointment = new Appointment
        {
            AppointmentID = Guid.NewGuid(),
            UserID = template.UserID,
            DietitianID = template.DietitianID,
            StartsAt = starts,
            EndsAt = starts.AddHours(1),
            Mode = template.Mode,
            Status = template.Status,
            ConsultationPriceSnapshot = template.ConsultationPriceSnapshot,
            ConsultationCurrency = template.ConsultationCurrency,
            RequiredDepositAmount = template.RequiredDepositAmount,
            CreatedAt = template.CreatedAt,
        };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        return appointment.AppointmentID;
    }

    private static async Task<DepositAttemptView> PaidAttemptAsync(Fx fx, Guid appointmentId)
    {
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, appointmentId, "Card", default)).Value!;
        await fx.PayAsync(view, verify: false);
        return view;
    }

    private static Payment RefundPendingRow(Fx fx, string reference, DateTime? recordLostAt = null)
    {
        var row = fx.Row("RefundPending", "LateAfterHold", reference);
        row.RecordLostAt = recordLostAt;
        return row;
    }

    // ---------- 1, 2, 5: due attempts, missed callbacks, exactly once ----------

    [Fact]
    public async Task A_missed_callback_is_recovered_by_the_background_check_and_applied_exactly_once()
    {
        var fx = await Fx.CreateAsync();
        var view = await PaidAttemptAsync(fx, fx.AppointmentId);
        var (processor, _) = Processor(fx);

        // Not yet due: paid, but within the 60-second callback window.
        var early = await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        Assert.Equal((true, 0), (early.VerificationRan, early.Verified));
        Assert.Equal("Pending", (await fx.PaymentAsync(view.PaymentId)).Status);

        fx.Clock.Set(Start.Add(DepositPaymentService.CallbackBackupDelay).AddMinutes(1));
        var checks = fx.Provider.StatusChecks;
        var run = await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        Assert.Equal(1, run.Verified);
        Assert.Equal(checks + 1, fx.Provider.StatusChecks);
        Assert.Equal(("Succeeded", "Booked"), ((await fx.PaymentAsync(view.PaymentId)).Status, await fx.AppointmentStatusAsync()));

        // Next cycle, a second instance and the late callback all find nothing left to do.
        fx.Clock.Set(fx.Clock.GetUtcNow().AddMinutes(1));
        Assert.Equal(0, (await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).Verified);
        var (otherInstance, _) = Processor(fx);
        Assert.Equal(0, (await otherInstance.RunDueAsync(fx.Clock.GetUtcNow(), default)).Verified);
        var payments = await fx.PaymentsAsync();
        Assert.Single(payments, item => item.Status == "Succeeded");
        Assert.Equal("Booked", await fx.AppointmentStatusAsync());
    }

    [Fact]
    public async Task Callbacks_and_returns_still_never_replace_the_providers_own_status()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var (processor, _) = Processor(fx);
        fx.Clock.Set(Start.AddMinutes(2));

        // Unpaid at the provider: the background check asks it and changes nothing.
        var checks = fx.Provider.StatusChecks;
        Assert.Equal(0, (await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).Verified);
        Assert.Equal(checks + 1, fx.Provider.StatusChecks);
        Assert.Equal(("Pending", "PendingDeposit"), ((await fx.PaymentAsync(view.PaymentId)).Status, await fx.AppointmentStatusAsync()));
    }

    // ---------- 3, 4, 11: expiry, no false booking, ordering ----------

    [Fact]
    public async Task An_unpaid_attempt_past_its_hold_is_closed_as_expired_after_the_sweep_released_the_hold()
    {
        var fx = await Fx.CreateAsync();
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        var (processor, _) = Processor(fx);
        fx.Clock.Set(HoldDeadline.AddMinutes(1));

        var cycle = await CycleAsync(fx, processor);
        Assert.Equal(1, cycle.Released);
        Assert.Equal(1, cycle.Payments!.Verified);
        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("Failed", "Expired"), (row.Status, row.StatusReason));
        Assert.Equal("Cancelled", await fx.AppointmentStatusAsync());
    }

    [Fact]
    public async Task The_sweep_finishes_before_the_payments_of_the_same_cycle_are_verified_and_a_late_payment_never_books()
    {
        var fx = await Fx.CreateAsync(lateWindow: true);
        var view = (await fx.Service().StartAttemptAsync(fx.UserId, fx.AppointmentId, "Card", default)).Value!;
        fx.Clock.Set(HoldDeadline.AddMinutes(2));
        await fx.PayAsync(view, verify: false);

        string? appointmentAtVerification = null;
        fx.Provider.BeforeStatusAsync = async _ => appointmentAtVerification = await fx.AppointmentStatusAsync();
        var (processor, _) = Processor(fx);

        var cycle = await CycleAsync(fx, processor);
        Assert.Equal(1, cycle.Released);
        Assert.Equal("Cancelled", appointmentAtVerification);
        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("Reversed", "LateAfterHold"), (row.Status, row.StatusReason));
        Assert.StartsWith("simrev-", row.ReversalReference);
        Assert.Equal("Cancelled", await fx.AppointmentStatusAsync());
        Assert.DoesNotContain(await fx.PaymentsAsync(), item => item.Status == "Succeeded");
    }

    [Fact]
    public async Task A_failing_sweep_does_not_stop_the_payment_work_of_the_cycle()
    {
        var fx = await Fx.CreateAsync();
        var view = await PaidAttemptAsync(fx, fx.AppointmentId);
        var (processor, _) = Processor(fx);
        fx.Clock.Set(Start.AddMinutes(2));

        var cycle = await AppointmentHoldSweeper.RunCycleAsync(new FailingTrusted(), processor, fx.Clock, NullLogger.Instance, default);
        Assert.Null(cycle.Released);
        Assert.Equal(1, cycle.Payments!.Verified);
        Assert.Equal("Succeeded", (await fx.PaymentAsync(view.PaymentId)).Status);
    }

    // ---------- 6: outages ----------

    [Fact]
    public async Task A_provider_outage_leaves_the_attempt_pending_and_a_later_run_settles_it()
    {
        var fx = await Fx.CreateAsync();
        var view = await PaidAttemptAsync(fx, fx.AppointmentId);
        var (processor, _) = Processor(fx);
        fx.Clock.Set(Start.AddMinutes(2));
        fx.Provider.StatusUnavailable = true;

        var outage = await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        Assert.Equal(0, outage.Verified);
        Assert.Equal(("Pending", "PendingDeposit"), ((await fx.PaymentAsync(view.PaymentId)).Status, await fx.AppointmentStatusAsync()));
        await using (var db = fx.Context())
        {
            Assert.Empty(await db.PaymentCallbackEvents.ToListAsync());
        }

        fx.Provider.StatusUnavailable = false;
        fx.Clock.Set(Start.AddMinutes(3));
        Assert.Equal(1, (await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).Verified);
        Assert.Equal(("Succeeded", "Booked"), ((await fx.PaymentAsync(view.PaymentId)).Status, await fx.AppointmentStatusAsync()));
    }

    // ---------- 7, 8, 9: reversals ----------

    [Fact]
    public async Task A_failed_reversal_is_retried_on_the_reversal_interval_and_keeps_its_reason_and_count()
    {
        var fx = await Fx.CreateAsync(lateWindow: true);
        fx.Provider.ReversalOverride = new ProviderReversalResult(ProviderReversalOutcome.Failed, null, null, "declined");
        var view = await fx.LatePaymentAsync();
        Assert.Equal(("RefundPending", 1), ((await fx.PaymentAsync(view.PaymentId)).Status, (await fx.PaymentAsync(view.PaymentId)).ReversalAttempts));
        var (processor, _) = Processor(fx);

        var first = await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        Assert.Equal((true, 0), (first.ReversalRan, first.Reversed));
        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("RefundPending", "LateAfterHold", 2), (row.Status, row.StatusReason, row.ReversalAttempts));
        Assert.Null(row.ReversalReference);

        // One minute later only verification is due; reversals wait for their 5-minute interval.
        fx.Provider.ReversalOverride = null;
        fx.Clock.Set(fx.Clock.GetUtcNow().AddMinutes(1));
        var calls = fx.Provider.ReversalCalls;
        Assert.False((await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).ReversalRan);
        Assert.Equal(calls, fx.Provider.ReversalCalls);

        fx.Clock.Set(fx.Clock.GetUtcNow().AddMinutes(4));
        Assert.Equal(1, (await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).Reversed);
        row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("Reversed", "LateAfterHold", 3), (row.Status, row.StatusReason, row.ReversalAttempts));
        Assert.StartsWith("simrev-", row.ReversalReference);
    }

    [Fact]
    public async Task A_reversal_without_a_confirmed_reference_is_never_recorded_as_reversed()
    {
        var fx = await Fx.CreateAsync(lateWindow: true);
        fx.Provider.ReversalOverride = new ProviderReversalResult(ProviderReversalOutcome.Reversed, null, PaymentLabels.SimulatedReversal, null);
        var view = await fx.LatePaymentAsync();
        var (processor, _) = Processor(fx);

        Assert.Equal(0, (await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).Reversed);
        var row = await fx.PaymentAsync(view.PaymentId);
        Assert.Equal(("RefundPending", "LateAfterHold", 2), (row.Status, row.StatusReason, row.ReversalAttempts));
        Assert.Null(row.ReversalReference);
    }

    [Fact]
    public async Task Payments_with_RecordLostAt_are_never_sent_for_reversal_by_the_background_run()
    {
        var fx = await Fx.CreateAsync();
        var lostAt = Start.UtcDateTime.AddMinutes(-1);
        var lost = RefundPendingRow(fx, "sim-lost", lostAt);
        var normal = RefundPendingRow(fx, "sim-normal");
        await using (var db = fx.Context())
        {
            db.Payments.AddRange(lost, normal);
            await db.SaveChangesAsync();
        }

        fx.Provider.ReversalOverride = new ProviderReversalResult(ProviderReversalOutcome.Reversed, "simrev-normal", PaymentLabels.SimulatedReversal, null);
        var (processor, _) = Processor(fx);
        var run = await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);

        Assert.Equal(1, run.Reversed);
        Assert.Equal(1, fx.Provider.ReversalCalls);
        var lostRow = await fx.PaymentAsync(lost.PaymentID);
        Assert.Equal(("RefundPending", "LateAfterHold", lostAt, 0), (lostRow.Status, lostRow.StatusReason, lostRow.RecordLostAt, lostRow.ReversalAttempts));
        Assert.Null(lostRow.ReversalReference);
        Assert.Equal("Reversed", (await fx.PaymentAsync(normal.PaymentID)).Status);
    }

    // ---------- 10: one sweeper, no second timer ----------

    [Fact]
    public void The_hold_sweeper_is_the_only_timer_and_the_payment_work_is_not_a_hosted_service()
    {
        var hosted = typeof(AppointmentHoldSweeper).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(IHostedService).IsAssignableFrom(type))
            .Select(type => type.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        // FR-070's confirmation email worker (registered only when email is configured) and FR-083's subscription
        // checkout sweeper, which only closes unpaid Premium checkouts, are the only other ones with a timer. NFR-002's
        // warm-up runs once at start and only reads.
        Assert.Equal(["AppointmentHoldSweeper", "DeletionProcessingWorker", "PaymentConfirmationEmailWorker", "StartupWarmUp", "SubscriptionCheckoutSweeper"], hosted);
        var warmUp = File.ReadAllText(Path.Combine(PaymentEndpointsTests.RepoRoot(), "Data", "StartupWarmUp.cs"));
        Assert.DoesNotContain("PeriodicTimer", warmUp);
        Assert.DoesNotContain("Task.Delay", warmUp);
        Assert.DoesNotContain("while (", warmUp);
        Assert.Equal(TimeSpan.FromMinutes(1), SmartNutrition.Billing.SubscriptionCheckoutSweeper.Interval);
        Assert.False(typeof(IHostedService).IsAssignableFrom(typeof(PaymentBackgroundProcessor)));
        Assert.Equal(TimeSpan.FromMinutes(1), AppointmentHoldSweeper.Interval);

        var program = File.ReadAllText(Path.Combine(PaymentEndpointsTests.RepoRoot(), "Program.cs"));
        Assert.Equal(1, Count(program, "AddHostedService<SmartNutrition.Professional.AppointmentHoldSweeper>()"));
        Assert.Equal(1, Count(program, "AddSingleton<SmartNutrition.Payments.PaymentBackgroundProcessor>()"));
        Assert.Equal(1, Count(program, "AddHostedService<SmartNutrition.Payments."));
        Assert.Equal(1, Count(program, "AddHostedService<SmartNutrition.Payments.PaymentConfirmationEmailWorker>()"));
        Assert.Equal(1, Count(program, "AddHostedService<SmartNutrition.Billing.SubscriptionCheckoutSweeper>()"));
        Assert.Equal(1, Count(program, "AddHostedService<StartupWarmUp>()"));
        Assert.Equal(5, Count(program, "AddHostedService<"));
    }

    // ---------- 12: no overlapping runs ----------

    [Fact]
    public async Task A_run_that_finds_the_previous_one_still_going_is_skipped()
    {
        var fx = await Fx.CreateAsync();
        var view = await PaidAttemptAsync(fx, fx.AppointmentId);
        var (processor, _) = Processor(fx);
        fx.Clock.Set(Start.AddMinutes(2));

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fx.Provider.BeforeStatusAsync = async _ =>
        {
            entered.TrySetResult();
            await release.Task;
        };

        var first = processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = await processor.RunDueAsync(fx.Clock.GetUtcNow().AddMinutes(1), default);
        Assert.Equal(PaymentBackgroundSkip.AlreadyRunning, second.Skipped);

        release.SetResult();
        Assert.Equal(1, (await first).Verified);
        Assert.Equal(1, fx.Provider.StatusChecks);
        Assert.Equal("Succeeded", (await fx.PaymentAsync(view.PaymentId)).Status);
    }

    // ---------- 13: batch sizes ----------

    [Fact]
    public async Task Verification_takes_at_most_its_batch_size_per_run()
    {
        var fx = await Fx.CreateAsync();
        var appointments = new List<Guid> { fx.AppointmentId };
        for (var day = 1; day <= 3; day++)
        {
            appointments.Add(await AddAppointmentAsync(fx, day));
        }

        foreach (var appointment in appointments)
        {
            await fx.Service().StartAttemptAsync(fx.UserId, appointment, "Card", default);
        }

        var (processor, _) = Processor(fx, new PaymentBackgroundOptions { VerificationBatchSize = 2 });
        fx.Clock.Set(Start.AddMinutes(2));
        var checks = fx.Provider.StatusChecks;
        await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        Assert.Equal(checks + 2, fx.Provider.StatusChecks);
    }

    [Fact]
    public async Task Reversal_retries_take_at_most_their_batch_size_and_rotate_through_the_backlog()
    {
        var fx = await Fx.CreateAsync();
        var rows = new[] { RefundPendingRow(fx, "sim-a"), RefundPendingRow(fx, "sim-b"), RefundPendingRow(fx, "sim-c") };
        await using (var db = fx.Context())
        {
            db.Payments.AddRange(rows);
            await db.SaveChangesAsync();
        }

        fx.Provider.ReversalOverride = new ProviderReversalResult(ProviderReversalOutcome.Failed, null, null, "declined");
        var (processor, _) = Processor(fx, new PaymentBackgroundOptions { ReversalBatchSize = 2 });

        await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        Assert.Equal(2, fx.Provider.ReversalCalls);
        fx.Clock.Set(fx.Clock.GetUtcNow().AddMinutes(5));
        await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        Assert.Equal(4, fx.Provider.ReversalCalls);

        // The one left out the first time is taken first the second time.
        foreach (var row in rows)
        {
            var current = await fx.PaymentAsync(row.PaymentID);
            Assert.Equal("RefundPending", current.Status);
            Assert.InRange(current.ReversalAttempts, 1, 2);
        }
    }

    [Fact]
    public void Out_of_range_settings_are_clamped_to_safe_values()
    {
        var clamped = new PaymentBackgroundOptions
        {
            VerificationInterval = TimeSpan.FromSeconds(1),
            ReversalInterval = TimeSpan.FromDays(1),
            VerificationBatchSize = 0,
            ReversalBatchSize = 100_000,
        }.Normalized();
        Assert.Equal(
            (TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(60), 1, PaymentBackgroundOptions.MaximumReversalBatchSize),
            (clamped.VerificationInterval, clamped.ReversalInterval, clamped.VerificationBatchSize, clamped.ReversalBatchSize));

        var defaults = new PaymentBackgroundOptions().Normalized();
        Assert.Equal((TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), 25, 10),
            (defaults.VerificationInterval, defaults.ReversalInterval, defaults.VerificationBatchSize, defaults.ReversalBatchSize));
    }

    // ---------- 14: cancellation ----------

    [Fact]
    public async Task Cancellation_during_a_run_stops_it_and_leaves_the_attempt_unchanged()
    {
        var fx = await Fx.CreateAsync();
        var view = await PaidAttemptAsync(fx, fx.AppointmentId);
        var (processor, _) = Processor(fx);
        fx.Clock.Set(Start.AddMinutes(2));
        using var cancel = new CancellationTokenSource();
        fx.Provider.BeforeStatusAsync = _ =>
        {
            cancel.Cancel();
            return Task.CompletedTask;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CycleAsync(fx, processor, cancel.Token));
        Assert.Equal(("Pending", "PendingDeposit"), ((await fx.PaymentAsync(view.PaymentId)).Status, await fx.AppointmentStatusAsync()));

        // The lock is released: the next run proceeds normally.
        fx.Provider.BeforeStatusAsync = null;
        fx.Clock.Set(Start.AddMinutes(3));
        Assert.Equal(1, (await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).Verified);
    }

    [Fact]
    public async Task Stopping_the_host_ends_the_sweeper_promptly()
    {
        var fx = await Fx.CreateAsync();
        var (processor, _) = Processor(fx);
        var sweeper = new AppointmentHoldSweeper(fx, TimeProvider.System, NullLogger<AppointmentHoldSweeper>.Instance, processor);

        await sweeper.StartAsync(CancellationToken.None);
        await sweeper.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(sweeper.ExecuteTask!.IsCompleted);
        Assert.False(sweeper.ExecuteTask.IsFaulted);
    }

    // ---------- 15: one failing record ----------

    [Fact]
    public async Task One_failing_attempt_does_not_stop_the_rest_of_the_batch_and_is_retried_next_run()
    {
        var fx = await Fx.CreateAsync();
        var second = await AddAppointmentAsync(fx, 1);
        var failing = await PaidAttemptAsync(fx, fx.AppointmentId);
        var healthy = await PaidAttemptAsync(fx, second);
        fx.Refusal = context => context.ChangeTracker.Entries<Payment>()
            .Any(entry => entry.Entity.PaymentID == failing.PaymentId && entry.State == EntityState.Modified)
            ? "simulated storage failure"
            : null;
        var (processor, _) = Processor(fx);
        fx.Clock.Set(Start.AddMinutes(2));

        var run = await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        Assert.Equal(1, run.Verified);
        Assert.Equal("Pending", (await fx.PaymentAsync(failing.PaymentId)).Status);
        Assert.Equal("Succeeded", (await fx.PaymentAsync(healthy.PaymentId)).Status);

        fx.Refusal = null;
        fx.Clock.Set(Start.AddMinutes(3));
        Assert.Equal(1, (await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).Verified);
        Assert.Equal("Succeeded", (await fx.PaymentAsync(failing.PaymentId)).Status);
    }

    [Fact]
    public async Task One_failing_reversal_does_not_stop_the_other_reversals()
    {
        var fx = await Fx.CreateAsync();
        var failing = RefundPendingRow(fx, "sim-failing");
        var healthy = RefundPendingRow(fx, "sim-healthy");
        await using (var db = fx.Context())
        {
            db.Payments.AddRange(failing, healthy);
            await db.SaveChangesAsync();
        }

        fx.Provider.ReversalOverride = new ProviderReversalResult(ProviderReversalOutcome.Reversed, "simrev-ok", PaymentLabels.SimulatedReversal, null);
        fx.Refusal = context => context.ChangeTracker.Entries<Payment>()
            .Any(entry => entry.Entity.PaymentID == failing.PaymentID && entry.State == EntityState.Modified)
            ? "simulated storage failure"
            : null;
        var (processor, _) = Processor(fx);

        Assert.Equal(1, (await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).Reversed);
        var failingRow = await fx.PaymentAsync(failing.PaymentID);
        Assert.Equal(("RefundPending", 0), (failingRow.Status, failingRow.ReversalAttempts));
        Assert.Equal("Reversed", (await fx.PaymentAsync(healthy.PaymentID)).Status);
    }

    // ---------- 16: scopes ----------

    [Fact]
    public async Task Each_run_uses_its_own_scope_and_disposes_it()
    {
        var fx = await Fx.CreateAsync();
        var (processor, probe) = Processor(fx);

        await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        await processor.RunDueAsync(fx.Clock.GetUtcNow().AddMinutes(1), default);
        Assert.Equal((2, 2), (probe.Created, probe.Disposed));

        // Nothing due: no scope at all.
        Assert.Equal(PaymentBackgroundSkip.NotDue, (await processor.RunDueAsync(fx.Clock.GetUtcNow().AddMinutes(1).AddSeconds(30), default)).Skipped);
        Assert.Equal((2, 2), (probe.Created, probe.Disposed));
    }

    // ---------- 17: no payment methods ----------

    [Fact]
    public async Task With_every_method_disabled_the_run_is_a_no_op_that_touches_nothing()
    {
        var fx = await Fx.CreateAsync(methods: ("Disabled", "Disabled", "Disabled"));
        await using (var db = fx.Context())
        {
            db.Payments.Add(RefundPendingRow(fx, "sim-left-over"));
            await db.SaveChangesAsync();
        }

        var (processor, probe) = Processor(fx);
        var run = await processor.RunDueAsync(fx.Clock.GetUtcNow(), default);
        Assert.Equal(PaymentBackgroundSkip.NoProviders, run.Skipped);
        Assert.Equal(0, probe.Created);
        Assert.Equal(0, fx.Provider.ReversalCalls);

        var cycle = await CycleAsync(fx, processor);
        Assert.Equal(PaymentBackgroundSkip.NoProviders, cycle.Payments!.Skipped);
    }

    [Fact]
    public async Task Without_a_trusted_connection_the_run_is_skipped()
    {
        var fx = await Fx.CreateAsync();
        fx.TrustedConfigured = false;
        var (processor, probe) = Processor(fx);
        Assert.Equal(PaymentBackgroundSkip.NoTrustedConnection, (await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).Skipped);
        Assert.Equal(0, probe.Created);
    }

    [Fact]
    public async Task The_production_registrations_start_with_no_payment_settings_and_give_the_sweeper_its_processor()
    {
        var fx = await Fx.CreateAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(fx.Clock);
        services.AddSingleton<ITrustedDatabase>(fx);
        services.AddSingleton<IUserDatabase>(fx);
        SmartNutrition.Payments.PaymentServiceCollectionExtensions.AddSmartNutritionPayments(
            services, new ConfigurationBuilder().Build(), new ProductionEnvironment());
        services.AddScoped<DepositPaymentService>();
        services.AddSingleton<PaymentBackgroundProcessor>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        var processor = provider.GetRequiredService<PaymentBackgroundProcessor>();
        Assert.Equal(PaymentBackgroundSkip.NoProviders, (await processor.RunDueAsync(fx.Clock.GetUtcNow(), default)).Skipped);
        Assert.Equal((TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), 25, 10),
            (processor.Options.VerificationInterval, processor.Options.ReversalInterval, processor.Options.VerificationBatchSize, processor.Options.ReversalBatchSize));

        var sweeper = ActivatorUtilities.CreateInstance<AppointmentHoldSweeper>(provider);
        Assert.NotNull(sweeper);
    }

    // ---------- helpers ----------

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private sealed class FailingTrusted : ITrustedDatabase
    {
        public bool IsConfigured => true;

        public Task<UserDatabaseScope> BeginAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Simulated database failure during the sweep.");
    }

    private sealed class ProductionEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "SmartNutrition";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
