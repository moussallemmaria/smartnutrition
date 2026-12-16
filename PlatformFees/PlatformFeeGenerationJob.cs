using SmartNutrition.Data;

namespace SmartNutrition.PlatformFees;

/// <summary>
/// FR-075 monthly fee creation, run by the FR-068 hold sweeper after its sweep and the FR-069 payment work. It has no
/// timer of its own: the sweeper calls it every cycle and it works at most once per <see cref="Interval"/>. Fees are
/// also created when they are read, so this only keeps records current while nobody opens the app.
/// </summary>
public sealed class PlatformFeeGenerationJob
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    private readonly PlatformFeeService _fees;
    private readonly SemaphoreSlim _running = new(1, 1);
    private DateTimeOffset? _last;

    public PlatformFeeGenerationJob(ITrustedDatabase trusted, TimeProvider clock)
        : this(new PlatformFeeService(trusted, clock))
    {
    }

    internal PlatformFeeGenerationJob(PlatformFeeService fees)
    {
        _fees = fees;
    }

    /// <summary>Creates missing fees when due. Returns how many were created; null when not due or unavailable.</summary>
    public async Task<int?> RunDueAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_last is DateTimeOffset last && now - last < Interval)
        {
            return null;
        }

        if (!await _running.WaitAsync(0, cancellationToken))
        {
            return null;
        }

        try
        {
            _last = now;
            return await _fees.GenerateDueFeesAsync(cancellationToken);
        }
        finally
        {
            _running.Release();
        }
    }
}
