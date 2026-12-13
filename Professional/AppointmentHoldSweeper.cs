using SmartNutrition.Data;

namespace SmartNutrition.Professional;

/// <summary>
/// FR-068 / BR-052. Every minute, cancels every user's expired PendingDeposit hold so the slot is
/// released even if nobody opens the app. One conditional UPDATE on the trusted login: a hold that a
/// concurrent payment has already confirmed (Booked) no longer matches and is left alone. Only the
/// status changes; price, currency, deposit and payment rows are never touched.
/// </summary>
public sealed class AppointmentHoldSweeper : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly ITrustedDatabase _trusted;
    private readonly TimeProvider _clock;
    private readonly ILogger<AppointmentHoldSweeper> _logger;

    public AppointmentHoldSweeper(
        ITrustedDatabase trusted,
        TimeProvider clock,
        ILogger<AppointmentHoldSweeper> logger)
    {
        _trusted = trusted;
        _clock = clock;
        _logger = logger;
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
                var released = await SweepOnceAsync(_trusted, _clock.GetUtcNow().UtcDateTime, stoppingToken);
                if (released > 0)
                {
                    _logger.LogInformation("Released {Count} expired appointment deposit hold(s).", released);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Never logs connection details. A missing CreatedAt column means
                // Scripts/ApplyAppointmentHoldTimestamp.sql was not applied to this database.
                _logger.LogWarning(exception, "Appointment hold sweep failed.");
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
