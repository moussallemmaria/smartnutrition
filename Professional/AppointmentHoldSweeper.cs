using SmartNutrition.Data;
using SmartNutrition.Payments;

namespace SmartNutrition.Professional;

/// <summary>What one sweeper cycle did. Null when that part did not run or failed.</summary>
public sealed record HoldSweepCycle(int? Released, PaymentBackgroundRun? Payments)
{
    /// <summary>FR-075: monthly platform fees created in this cycle; null when that step did not run or failed.</summary>
    public int? FeesCreated { get; init; }
}

/// <summary>
/// FR-068 / BR-052. Every minute, cancels every user's expired PendingDeposit hold so the slot is
/// released even if nobody opens the app. One conditional UPDATE on the trusted login: a hold that a
/// concurrent payment has already confirmed (Booked) no longer matches and is left alone. Only the
/// status changes; price, currency, deposit and payment rows are never touched.
/// <para>
/// FR-069 Phase 5: after the sweep, the same cycle runs the background payment work
/// (<see cref="PaymentBackgroundProcessor"/>), so expired holds are always released before that cycle's payments
/// are verified. The sweep itself, its interval and the hold rules are unchanged, and a payment failure never
/// stops the sweep. There is one sweeper; the payment work has no timer of its own.
/// </para>
/// </summary>
public sealed class AppointmentHoldSweeper : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;
    private readonly ILogger<AppointmentHoldSweeper> _logger;
    private readonly PaymentBackgroundProcessor? _payments;
    private readonly SmartNutrition.PlatformFees.PlatformFeeGenerationJob? _fees;

    public AppointmentHoldSweeper(
        ITrustedDatabase trusted,
        TimeProvider clock,
        ILogger<AppointmentHoldSweeper> logger,
        PaymentBackgroundProcessor? payments = null,
        SmartNutrition.PlatformFees.PlatformFeeGenerationJob? fees = null)
    {
        _trusted = trusted;
        _clock = clock;
        _logger = logger;
        _payments = payments;
        _fees = fees;
    }

    /// <summary>
    /// One cycle with the FR-075 monthly fee step last. The fee step's failure is logged and never affects the
    /// sweep or the payment work.
    /// </summary>
    public static async Task<HoldSweepCycle> RunCycleAsync(
        ITrustedDatabase trusted,
        PaymentBackgroundProcessor? payments,
        SmartNutrition.PlatformFees.PlatformFeeGenerationJob? fees,
        TimeProvider clock,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var cycle = await RunCycleAsync(trusted, payments, clock, logger, cancellationToken);
        if (fees is null)
        {
            return cycle;
        }

        try
        {
            var created = await fees.RunDueAsync(clock.GetUtcNow(), cancellationToken);
            if (created > 0)
            {
                logger.LogInformation("Created {Count} monthly platform fee record(s).", created);
            }

            return cycle with { FeesCreated = created };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Monthly platform fee creation failed.");
            return cycle;
        }
    }

    /// <summary>
    /// One cycle: the hold sweep, then (when registered) the background payment work, strictly in that order.
    /// Each part's failure is logged and does not stop the other. Cancellation is passed on.
    /// </summary>
    public static async Task<HoldSweepCycle> RunCycleAsync(
        ITrustedDatabase trusted,
        PaymentBackgroundProcessor? payments,
        TimeProvider clock,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        int? released = null;
        try
        {
            released = await SweepOnceAsync(trusted, clock.GetUtcNow().UtcDateTime, cancellationToken);
            if (released > 0)
            {
                logger.LogInformation("Released {Count} expired appointment deposit hold(s).", released);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Never logs connection details. A missing CreatedAt column means
            // Scripts/ApplyAppointmentHoldTimestamp.sql was not applied to this database.
            logger.LogWarning(exception, "Appointment hold sweep failed.");
        }

        PaymentBackgroundRun? run = null;
        if (payments is not null)
        {
            try
            {
                // Read the clock again: the payment work starts after the sweep has finished.
                run = await payments.RunDueAsync(clock.GetUtcNow(), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Background payment work failed.");
            }
        }

        return new HoldSweepCycle(released, run);
    }

    /// <summary>Runs one sweep. Returns the number of holds released, or null when the trusted login is not configured.</summary>
    public static async Task<int?> SweepOnceAsync(
        ITrustedDatabase trusted,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        if (!trusted.IsConfigured)
        {
            return null;
        }

        await using var scope = await trusted.BeginAsync(cancellationToken);
        var released = await AppointmentHold.ReleaseExpiredAsync(scope.Db, nowUtc, cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return released;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_trusted.IsConfigured)
        {
            _logger.LogWarning(
                "Appointment hold sweeper is off: the trusted connection is not configured. "
                + "Expired deposit holds are released only when their owner books again.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunCycleAsync(_trusted, _payments, _fees, _clock, _logger, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await Task.Delay(Interval, _clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
