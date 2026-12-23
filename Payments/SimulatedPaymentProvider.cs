using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;

namespace SmartNutrition.Payments;

/// <summary>
/// FR-069 Phase A simulated provider (BR-062: no money moves). Stands in for a real provider's own
/// system: it keeps its own in-memory payment records, separate from the Payments table.
/// <list type="bullet">
/// <item>Allowed only in the verified Fr060Isolated environment; the constructor refuses anything else.</item>
/// <item>Every instance (one per API start) has a new <see cref="InstanceId"/> and a random signing key
/// that never leaves memory. The instance ID is part of every reference, so a reference from an earlier
/// start reads as <see cref="ProviderPaymentState.RecordLost"/>, never Pending or Paid, and its page,
/// token and callbacks no longer work.</item>
/// <item>A checkout's expiry is the hold deadline it was given; a retry gets the same deadline, so no
/// attempt extends the hold.</item>
/// <item>The page (Phase 4) only offers Pay, Decline and Cancel; nothing here accepts payment details.</item>
/// </list>
/// </summary>
public sealed class SimulatedPaymentProvider : ISimulatedCheckoutProvider
{
    /// <summary>How long after expiry the page still accepts payment when the late window is on.</summary>
    public static readonly TimeSpan LatePaymentWindow = TimeSpan.FromMinutes(5);

    /// <summary>A callback older or newer than this (by its signed timestamp) is refused.</summary>
    public static readonly TimeSpan CallbackTolerance = TimeSpan.FromMinutes(5);

    /// <summary>Unpaid or finished records are forgotten this long after expiry. Paid ones are kept for reversal.</summary>
    public static readonly TimeSpan RecordRetention = TimeSpan.FromHours(24);

    public const int MaxRecords = 10_000;
    public const int MaxCallbackBodyLength = 4_096;
    public const string EventIdHeader = "X-Simulated-Event-Id";
    public const string TimestampHeader = "X-Simulated-Timestamp";
    public const string SignatureHeader = "X-Simulated-Signature";
    private const string SignaturePrefix = "v1=";
    private const string ReferencePrefix = "sim-";

    private static readonly JsonSerializerOptions CallbackJson = new(JsonSerializerDefaults.Web);

    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);
    private readonly ConcurrentDictionary<string, CheckoutRecord> _records = new(StringComparer.Ordinal);
    private readonly IOptionsMonitor<PaymentOptions> _options;
    private readonly TimeProvider _time;
    private readonly string _referenceStem;

    /// <exception cref="InvalidOperationException">Not the verified isolated environment.</exception>
    public SimulatedPaymentProvider(
        IOptionsMonitor<PaymentOptions> options,
        TimeProvider time,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        PaymentMethodPlan.EnsureSimulatorAllowed(configuration, environment);
        _options = options;
        _time = time;
        InstanceId = Guid.NewGuid();
        _referenceStem = ReferencePrefix + InstanceId.ToString("N") + "-";
    }

    /// <summary>New on every API start. Not secret; the signing key is.</summary>
    public Guid InstanceId { get; }

    public string Name => PaymentProviderNames.Simulated;

    public bool IsTest => true;

    public IReadOnlyList<string> SupportedMethods => DomainRules.PaymentMethods.All;

    public Task<ProviderCheckout> CreateCheckoutAsync(ProviderCheckoutRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!SupportedMethods.Contains(request.Method, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Unsupported payment method '{request.Method}'.", nameof(request));
        }

        if (request.Amount <= 0 || decimal.Round(request.Amount, 2) != request.Amount)
        {
            throw new ArgumentException("The amount must be positive with at most two decimals.", nameof(request));
        }

        if (request.Currency is not { Length: 3 } || !request.Currency.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException("The currency must be a three-letter upper-case code.", nameof(request));
        }

        var now = _time.GetUtcNow();
        if (request.ExpiresAt <= now)
        {
            throw new ArgumentException("The checkout would already be expired.", nameof(request));
        }

        Prune(now);
        if (_records.Count >= MaxRecords)
        {
            throw new PaymentProviderUnavailableException("The simulated provider is at capacity.");
        }

        var token = RandomNumberGenerator.GetBytes(32);
        var reference = _referenceStem + RandomHex(16);
        var path = "/api/payments/simulated/checkout/" + Uri.EscapeDataString(reference)
            + "#token=" + Base64Url(token);
        var record = new CheckoutRecord(
            Reference: reference,
            PaymentId: request.PaymentId,
            Amount: request.Amount,
            Currency: request.Currency,
            Method: request.Method,
            ExpiresAt: request.ExpiresAt,
            TokenHash: SHA256.HashData(token),
            CheckoutPath: path,
            CreatedAt: now);
        _records[record.Reference] = record;
        return Task.FromResult(new ProviderCheckout(record.Reference, path, record.ExpiresAt));
    }

    public Task<ProviderPaymentStatus> GetStatusAsync(string providerReference, CancellationToken cancellationToken)
    {
        if (!TryFind(providerReference, out var record))
        {
            return Task.FromResult(new ProviderPaymentStatus(ProviderPaymentState.RecordLost, null, null, null, null));
        }

        lock (record)
        {
            ExpireIfDue(record, _time.GetUtcNow());
            var charged = record.State is ProviderPaymentState.Paid or ProviderPaymentState.Reversed;
            return Task.FromResult(new ProviderPaymentStatus(
                record.State,
                charged ? record.Amount : null,
                charged ? record.Currency : null,
                record.TransactionId,
                record.PaidAt));
        }
    }

    public Task<string?> GetCheckoutPathAsync(string providerReference, CancellationToken cancellationToken)
    {
        if (!TryFind(providerReference, out var record))
        {
            return Task.FromResult<string?>(null);
        }

        lock (record)
        {
            ExpireIfDue(record, _time.GetUtcNow());
            return Task.FromResult(record.State == ProviderPaymentState.Pending ? record.CheckoutPath : null);
        }
    }

    public Task<bool> CancelCheckoutAsync(string providerReference, CancellationToken cancellationToken)
    {
        if (!TryFind(providerReference, out var record))
        {
            return Task.FromResult(false);
        }

        lock (record)
        {
            ExpireIfDue(record, _time.GetUtcNow());
            if (record.State != ProviderPaymentState.Pending)
            {
                return Task.FromResult(false);
            }

            record.State = ProviderPaymentState.Cancelled;
            return Task.FromResult(true);
        }
    }

    public Task<ProviderReversalResult> ReverseAsync(ProviderReversalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryFind(request.ProviderReference, out var record))
        {
            return Task.FromResult(new ProviderReversalResult(ProviderReversalOutcome.RecordLost, null, null, "record_lost"));
        }

        lock (record)
        {
            if (record.State == ProviderPaymentState.Reversed)
            {
                return Task.FromResult(Reversed(record));
            }

            if (record.State != ProviderPaymentState.Paid)
            {
                return Task.FromResult(new ProviderReversalResult(ProviderReversalOutcome.Failed, null, null, "not_paid"));
            }

            if (request.Amount != record.Amount
                || !string.Equals(request.Currency, record.Currency, StringComparison.Ordinal))
            {
                return Task.FromResult(new ProviderReversalResult(ProviderReversalOutcome.Failed, null, null, "amount_mismatch"));
            }

            record.ReversalAttempts++;
            if (_options.CurrentValue.Simulated.ForceReversalFailure)
            {
                return Task.FromResult(new ProviderReversalResult(ProviderReversalOutcome.Failed, null, null, "forced_failure"));
            }

            record.State = ProviderPaymentState.Reversed;
            record.ReversalReference = "simrev-" + InstanceId.ToString("N") + "-" + RandomHex(16);
            record.ReversedAt = _time.GetUtcNow();
            return Task.FromResult(Reversed(record));
        }
    }

    /// <summary>
    /// The simulated page's button press (Phase 4 serves the page). Needs the attempt's token. On success
    /// returns the signed callback the provider would send. The callback is only a hint (BR-057).
    /// </summary>
    public SimulatedCheckoutSubmission Submit(string providerReference, string token, SimulatedCheckoutAction action)
    {
        if (!TryFind(providerReference, out var record) || !TokenMatches(record, token))
        {
            // Same answer for an unknown, old-start or wrong-token reference: nothing to learn from it.
            return SimulatedCheckoutSubmission.Refused("checkout_not_found");
        }

        lock (record)
        {
            var now = _time.GetUtcNow();
            ExpireIfDue(record, now);
            if (record.State != ProviderPaymentState.Pending)
            {
                return SimulatedCheckoutSubmission.Refused("checkout_closed");
            }

            if (action == SimulatedCheckoutAction.Pay && now >= record.ExpiresAt && !LateWindowOpen(record, now))
            {
                return SimulatedCheckoutSubmission.Refused("checkout_expired");
            }

            switch (action)
            {
                case SimulatedCheckoutAction.Pay:
                    record.State = ProviderPaymentState.Paid;
                    record.PaidAt = now;
                    record.TransactionId = "simtxn-" + RandomHex(16);
                    break;
                case SimulatedCheckoutAction.Decline:
                    record.State = ProviderPaymentState.Declined;
                    break;
                case SimulatedCheckoutAction.Cancel:
                    record.State = ProviderPaymentState.Cancelled;
                    break;
                default:
                    return SimulatedCheckoutSubmission.Refused("unknown_action");
            }

            return new SimulatedCheckoutSubmission(true, record.State, SignCallback(record.Reference, record.State, now), null);
        }
    }

    /// <summary>What the page shows (Phase 4), without the token. Null for an unknown or old-start reference.</summary>
    public SimulatedCheckoutView? Describe(string providerReference, string token)
    {
        if (!TryFind(providerReference, out var record) || !TokenMatches(record, token))
        {
            return null;
        }

        lock (record)
        {
            var now = _time.GetUtcNow();
            ExpireIfDue(record, now);
            return new SimulatedCheckoutView(
                record.Reference, record.Amount, record.Currency, record.Method, record.ExpiresAt, record.State,
                AcceptsPayment: record.State == ProviderPaymentState.Pending && (now < record.ExpiresAt || LateWindowOpen(record, now)),
                Label: PaymentLabels.TestPayment);
        }
    }

    public ProviderCallbackReadResult ReadCallback(ProviderCallbackEnvelope envelope)
    {
        if (envelope?.Body is null || envelope.Headers is null || envelope.Body.Length > MaxCallbackBodyLength)
        {
            return ProviderCallbackReadResult.Rejected(ProviderCallbackReadStatus.Malformed);
        }

        var eventId = Header(envelope.Headers, EventIdHeader);
        var timestampText = Header(envelope.Headers, TimestampHeader);
        var signature = Header(envelope.Headers, SignatureHeader);
        if (string.IsNullOrEmpty(eventId) || eventId.Length > 160
            || !long.TryParse(timestampText, NumberStyles.None, CultureInfo.InvariantCulture, out var unixSeconds)
            || signature is null || !signature.StartsWith(SignaturePrefix, StringComparison.Ordinal))
        {
            return ProviderCallbackReadResult.Rejected(ProviderCallbackReadStatus.Malformed);
        }

        byte[] presented;
        try
        {
            presented = Convert.FromHexString(signature[SignaturePrefix.Length..]);
        }
        catch (FormatException)
        {
            return ProviderCallbackReadResult.Rejected(ProviderCallbackReadStatus.Malformed);
        }

        var expected = Sign(eventId, timestampText!, envelope.Body);
        if (!CryptographicOperations.FixedTimeEquals(presented, expected))
        {
            return ProviderCallbackReadResult.Rejected(ProviderCallbackReadStatus.InvalidSignature);
        }

        DateTimeOffset sentAt;
        try
        {
            sentAt = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return ProviderCallbackReadResult.Rejected(ProviderCallbackReadStatus.Malformed);
        }

        if ((_time.GetUtcNow() - sentAt).Duration() > CallbackTolerance)
        {
            return ProviderCallbackReadResult.Rejected(ProviderCallbackReadStatus.Stale);
        }

        CallbackBody? body;
        try
        {
            body = JsonSerializer.Deserialize<CallbackBody>(envelope.Body, CallbackJson);
        }
        catch (JsonException)
        {
            return ProviderCallbackReadResult.Rejected(ProviderCallbackReadStatus.Malformed);
        }

        if (body is null || !string.Equals(body.EventId, eventId, StringComparison.Ordinal)
            || string.IsNullOrEmpty(body.ProviderReference) || string.IsNullOrEmpty(body.State))
        {
            return ProviderCallbackReadResult.Rejected(ProviderCallbackReadStatus.Malformed);
        }

        return new ProviderCallbackReadResult(
            ProviderCallbackReadStatus.Valid,
            new ProviderCallbackHint(eventId, body.ProviderReference, body.State, sentAt));
    }

    private ProviderCallbackEnvelope SignCallback(string reference, ProviderPaymentState state, DateTimeOffset now)
    {
        var eventId = "simevt-" + RandomHex(16);
        var timestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var body = JsonSerializer.Serialize(new CallbackBody(eventId, reference, state.ToString()), CallbackJson);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [EventIdHeader] = eventId,
            [TimestampHeader] = timestamp,
            [SignatureHeader] = SignaturePrefix + Convert.ToHexStringLower(Sign(eventId, timestamp, body)),
        };
        return new ProviderCallbackEnvelope(headers, body);
    }

    private byte[] Sign(string eventId, string timestamp, string body) =>
        HMACSHA256.HashData(_signingKey, Encoding.UTF8.GetBytes(eventId + "." + timestamp + "." + body));

    private bool TryFind(string? reference, out CheckoutRecord record)
    {
        record = null!;
        // A reference from another instance (an earlier API start) is never looked up: RecordLost.
        return reference is not null
            && reference.StartsWith(_referenceStem, StringComparison.Ordinal)
            && _records.TryGetValue(reference, out record!);
    }

    private static bool TokenMatches(CheckoutRecord record, string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100)
        {
            return false;
        }

        byte[] raw;
        try
        {
            raw = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/').PadRight((token.Length + 3) / 4 * 4, '='));
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(raw), record.TokenHash);
    }

    private bool LateWindowOpen(CheckoutRecord record, DateTimeOffset now) =>
        _options.CurrentValue.Simulated.LatePaymentWindowEnabled && now < record.ExpiresAt + LatePaymentWindow;

    private void ExpireIfDue(CheckoutRecord record, DateTimeOffset now)
    {
        if (record.State == ProviderPaymentState.Pending && now >= record.ExpiresAt && !LateWindowOpen(record, now))
        {
            record.State = ProviderPaymentState.Expired;
        }
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var (reference, record) in _records)
        {
            lock (record)
            {
                // Paid records stay: a late or duplicate payment may still need its reversal.
                if (record.State != ProviderPaymentState.Paid && now - record.ExpiresAt > RecordRetention)
                {
                    _records.TryRemove(reference, out _);
                }
            }
        }
    }

    private static ProviderReversalResult Reversed(CheckoutRecord record) =>
        new(ProviderReversalOutcome.Reversed, record.ReversalReference, PaymentLabels.SimulatedReversal, null);

    private static string? Header(IReadOnlyDictionary<string, string> headers, string name) =>
        headers.FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static string RandomHex(int bytes) => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record CallbackBody(string EventId, string ProviderReference, string State);

    private sealed record CheckoutRecord(
        string Reference,
        Guid PaymentId,
        decimal Amount,
        string Currency,
        string Method,
        DateTimeOffset ExpiresAt,
        byte[] TokenHash,
        string CheckoutPath,
        DateTimeOffset CreatedAt)
    {
        public ProviderPaymentState State { get; set; } = ProviderPaymentState.Pending;
        public DateTimeOffset? PaidAt { get; set; }
        public string? TransactionId { get; set; }
        public string? ReversalReference { get; set; }
        public DateTimeOffset? ReversedAt { get; set; }
        public int ReversalAttempts { get; set; }
    }
}

/// <summary>The three buttons of the simulated page. There are no card or wallet fields.</summary>
/// <summary>
/// The test checkout page's two operations. Only the simulated provider offers them; a real provider hosts its
/// own page. Both need the attempt's checkout token and give the same answer for an unknown reference and a
/// wrong token.
/// </summary>
public interface ISimulatedCheckoutProvider : IPaymentProvider
{
    SimulatedCheckoutView? Describe(string providerReference, string token);

    SimulatedCheckoutSubmission Submit(string providerReference, string token, SimulatedCheckoutAction action);
}

public enum SimulatedCheckoutAction
{
    Pay,
    Decline,
    Cancel,
}

/// <param name="Callback">The signed callback the provider sends; still only a hint (BR-057).</param>
public sealed record SimulatedCheckoutSubmission(
    bool Accepted,
    ProviderPaymentState? State,
    ProviderCallbackEnvelope? Callback,
    string? RefusalCode)
{
    public static SimulatedCheckoutSubmission Refused(string code) => new(false, null, null, code);
}

public sealed record SimulatedCheckoutView(
    string ProviderReference,
    decimal Amount,
    string Currency,
    string Method,
    DateTimeOffset ExpiresAt,
    ProviderPaymentState State,
    bool AcceptsPayment,
    string Label);
