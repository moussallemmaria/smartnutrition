using Microsoft.Extensions.Options;
using SmartNutrition.Data;

namespace SmartNutrition.Payments;

/// <summary>Why a background payment run did nothing.</summary>
public enum PaymentBackgroundSkip
{
    None,
    /// <summary>No payment provider is registered (every method disabled): there is nothing to call.</summary>
    NoProviders,
    /// <summary>The trusted connection is not configured, so payments cannot be read or changed.</summary>
    NoTrustedConnection,
    /// <summary>The previous run of this instance is still in progress.</summary>
    AlreadyRunning,
    /// <summary>Neither verification nor reversal is due yet.</summary>
    NotDue,
}

/// <summary>What one background payment run did. Null counts mean that step did not run or failed.</summary>
public sealed record PaymentBackgroundRun(
    PaymentBackgroundSkip Skipped,
    bool VerificationRan,
    int? Verified,
    bool ReversalRan,
    int? Reversed)
{
    public static PaymentBackgroundRun Skip(PaymentBackgroundSkip reason) => new(reason, false, null, false, null);
}

/// <summary>
/// FR-069 Phase 5. Runs the background payment work: verifying due Pending attempts with their provider
/// (<see cref="DepositPaymentService.VerifyDueAttemptsAsync"/>) and retrying reversals of RefundPending deposits
/// (<see cref="DepositPaymentService.RetryReversalsAsync"/>). It has no timer of its own: the FR-068
/// <c>AppointmentHoldSweeper</c> calls it once per cycle, after its sweep, so expired holds are always released
/// before the payments of the same cycle are verified.
/// <para>
/// Each run uses its own DI scope, disposed at the end. Runs of one instance never overlap (a run that finds the
/// previous one still going is skipped). That lock is only per process: with several API instances, duplicate
/// work is made safe by the database, not by this class. Every change locks the appointment and then the
/// payment, re-reads both and applies only from Pending (or RefundPending for a reversal), so the second
/// instance finds nothing left to do.
/// </para>
/// </summary>
public sealed class PaymentBackgroundProcessor
{
    private readonly IServiceScopeFactory _scopes;
    private readonly PaymentMethodCatalog _catalog;
    private readonly ITrustedDatabase _trusted;
    private readonly PaymentBackgroundOptions _options;
    private readonly ILogger<PaymentBackgroundProcessor> _logger;
    private readonly SemaphoreSlim _running = new(1, 1);
    private DateTimeOffset? _lastVerification;
    private DateTimeOffset? _lastReversal;

    public PaymentBackgroundProcessor(
        IServiceScopeFactory scopes,
        PaymentMethodCatalog catalog,
        ITrustedDatabase trusted,
        IOptions<PaymentOptions> options,
        ILogger<PaymentBackgroundProcessor> logger)
    {
        _scopes = scopes;
        _catalog = catalog;
        _trusted = trusted;
        _options = (options.Value.Background ?? new PaymentBackgroundOptions()).Normalized();
        _logger = logger;
    }

    public PaymentBackgroundOptions Options => _options;

    /// <summary>
    /// Runs whichever steps are due at <paramref name="now"/>: verification first, then reversal retries.
    /// A failing step is logged and retried at its next interval; it never stops the other step or the caller.
    /// </summary>
    public async Task<PaymentBackgroundRun> RunDueAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!_catalog.HasProviders)
        {
            return PaymentBackgroundRun.Skip(PaymentBackgroundSkip.NoProviders);
        }

        if (!_trusted.IsConfigured)
        {
            return PaymentBackgroundRun.Skip(PaymentBackgroundSkip.NoTrustedConnection);
        }

        if (!await _running.WaitAsync(0, cancellationToken))
        {
            return PaymentBackgroundRun.Skip(PaymentBackgroundSkip.AlreadyRunning);
        }

        try
        {
            var verificationDue = IsDue(_lastVerification, _options.VerificationInterval, now);
            var reversalDue = IsDue(_lastReversal, _options.ReversalInterval, now);
            if (!verificationDue && !reversalDue)
            {
                return PaymentBackgroundRun.Skip(PaymentBackgroundSkip.NotDue);
            }

            await using var scope = _scopes.CreateAsyncScope();
            var payments = scope.ServiceProvider.GetRequiredService<DepositPaymentService>();
            // FR-075: clinic platform fee payments get the same background checks, as separate steps.
            var fees = scope.ServiceProvider.GetService<SmartNutrition.PlatformFees.ClinicFeePaymentService>();

            int? verified = null;
            if (verificationDue)
            {
                _lastVerification = now;
                verified = await StepAsync(
                    "verification", () => payments.VerifyDueAttemptsAsync(_options.VerificationBatchSize, cancellationToken), cancellationToken);
                if (fees is not null)
                {
                    var feeVerified = await StepAsync(
                        "fee verification", () => fees.VerifyDueAttemptsAsync(_options.VerificationBatchSize, cancellationToken), cancellationToken);
                    verified = verified is null && feeVerified is null ? null : (verified ?? 0) + (feeVerified ?? 0);
                }
            }

            int? reversed = null;
            if (reversalDue)
            {
                _lastReversal = now;
                reversed = await StepAsync(
                    "reversal retry", () => payments.RetryReversalsAsync(_options.ReversalBatchSize, cancellationToken), cancellationToken);
                if (fees is not null)
                {
                    var feeReversed = await StepAsync(
                        "fee reversal retry", () => fees.RetryReversalsAsync(_options.ReversalBatchSize, cancellationToken), cancellationToken);
                    reversed = reversed is null && feeReversed is null ? null : (reversed ?? 0) + (feeReversed ?? 0);
                }
            }

            return new PaymentBackgroundRun(PaymentBackgroundSkip.None, verificationDue, verified, reversalDue, reversed);
        }
        finally
        {
            _running.Release();
        }
    }

    private static bool IsDue(DateTimeOffset? last, TimeSpan interval, DateTimeOffset now) =>
        last is not DateTimeOffset previous || now - previous >= interval;

    private async Task<int?> StepAsync(string name, Func<Task<int>> step, CancellationToken cancellationToken)
    {
        try
        {
            var count = await step();
            if (count > 0)
            {
                _logger.LogInformation("FR-069 background {Step}: {Count} payment(s) changed.", name, count);
            }

            return count;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Never logs connection details or provider secrets; the step runs again at its next interval.
            _logger.LogWarning(exception, "FR-069 background {Step} failed; it will run again later.", name);
            return null;
        }
    }
}
