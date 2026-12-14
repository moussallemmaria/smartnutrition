using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;

namespace SmartNutrition.Payments;

/// <summary>
/// FR-070 payment confirmation email settings. Configure in user secrets or environment variables only
/// (never in a committed file). With no SmtpHost or FromAddress no email is sent and none is claimed as sent.
/// </summary>
public sealed class PaymentConfirmationEmailOptions
{
    public const string SectionName = "PaymentConfirmationEmail";

    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string? FromAddress { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }

    /// <summary>Optional controlled mailbox for isolated verification. Never commit a personal address.</summary>
    public string? TestRecipientOverride { get; set; }

    /// <summary>Only payments verified within this window are emailed, so enabling email never mails old payments.</summary>
    public int LookbackHours { get; set; } = 24;

    public int MaxAttempts { get; set; } = 5;
    public int RetryAfterMinutes { get; set; } = 5;
    public int IntervalSeconds { get; set; } = 60;
    public int BatchSize { get; set; } = 20;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(SmtpHost) && !string.IsNullOrWhiteSpace(FromAddress);
}

/// <summary>The content of one confirmation. Only safe metadata: no card or wallet details exist to include.</summary>
public sealed record PaymentConfirmationMessage(string To, string Subject, string Body);

public interface IPaymentConfirmationMailer
{
    bool IsConfigured { get; }

    /// <summary>True only when the message was handed to the email server. Never throws for a send failure.</summary>
    Task<bool> TrySendAsync(PaymentConfirmationMessage message, CancellationToken cancellationToken);
}

public sealed class UnconfiguredPaymentConfirmationMailer : IPaymentConfirmationMailer
{
    public bool IsConfigured => false;

    public Task<bool> TrySendAsync(PaymentConfirmationMessage message, CancellationToken cancellationToken) =>
        Task.FromResult(false);
}

public sealed class SmtpPaymentConfirmationMailer : IPaymentConfirmationMailer
{
    private readonly PaymentConfirmationEmailOptions _options;
    private readonly ILogger<SmtpPaymentConfirmationMailer> _logger;

    public SmtpPaymentConfirmationMailer(
        IOptions<PaymentConfirmationEmailOptions> options,
        ILogger<SmtpPaymentConfirmationMailer> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public bool IsConfigured => _options.IsConfigured;

    public async Task<bool> TrySendAsync(PaymentConfirmationMessage message, CancellationToken cancellationToken)
    {
        if (!_options.IsConfigured)
        {
            return false;
        }

        var to = string.IsNullOrWhiteSpace(_options.TestRecipientOverride) ? message.To : _options.TestRecipientOverride;
        try
        {
            using var mail = new MailMessage(_options.FromAddress!.Trim(), to.Trim())
            {
                Subject = message.Subject,
                Body = message.Body,
            };
            using var client = new SmtpClient(_options.SmtpHost!.Trim(), _options.SmtpPort)
            {
                EnableSsl = _options.EnableSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
            };
            if (!string.IsNullOrWhiteSpace(_options.Username))
            {
                client.Credentials = new NetworkCredential(_options.Username, _options.Password ?? string.Empty);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await client.SendMailAsync(mail, cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The address is not logged.
            _logger.LogWarning("Payment confirmation email could not be sent: {Error}", exception.GetType().Name);
            return false;
        }
    }
}

/// <summary>
/// FR-070 confirmation emails. Reads the FR-069 Payments table and never writes to it, so an email problem
/// can never undo or change a payment. A payment gets an email only when it is Succeeded and was verified with
/// the provider (VerifiedAt set) within the lookback window. The PaymentConfirmationEmails row, keyed by the
/// payment, is claimed before sending: repeated callbacks, verifications or worker runs cannot send twice.
/// A failed send is retried up to MaxAttempts times; a claim left "Sending" by a crash is retried after the
/// retry delay (the one case where a duplicate is possible, if the crash came after the server accepted it).
/// </summary>
public sealed class PaymentConfirmationEmailProcessor
{
    private readonly ITrustedDatabase _trusted;
    private readonly IPaymentConfirmationMailer _mailer;
    private readonly PaymentConfirmationEmailOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<PaymentConfirmationEmailProcessor> _logger;

    public PaymentConfirmationEmailProcessor(
        ITrustedDatabase trusted,
        IPaymentConfirmationMailer mailer,
        IOptions<PaymentConfirmationEmailOptions> options,
        TimeProvider clock,
        ILogger<PaymentConfirmationEmailProcessor> logger)
    {
        _trusted = trusted;
        _mailer = mailer;
        _options = options.Value;
        _clock = clock;
        _logger = logger;
    }

    public sealed record RunSummary(int Sent, int Failed, int Skipped);

    public async Task<RunSummary> RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!_mailer.IsConfigured || !_trusted.IsConfigured)
        {
            return new RunSummary(0, 0, 0);
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var since = now.AddHours(-Math.Max(1, _options.LookbackHours));
        var retryBefore = now.AddMinutes(-Math.Max(1, _options.RetryAfterMinutes));
        var maxAttempts = Math.Max(1, _options.MaxAttempts);
        List<Guid> candidates;
        await using (var scope = await _trusted.BeginAsync(cancellationToken))
        {
            var db = scope.Db;
            candidates = await db.Payments.AsNoTracking()
                .Where(item => item.Status == DomainRules.PaymentStatuses.Succeeded
                    && item.VerifiedAt != null
                    && item.VerifiedAt >= since
                    && item.UserID != null
                    && !db.PaymentConfirmationEmails.Any(mark => mark.PaymentID == item.PaymentID
                        && (mark.Status == DomainRules.PaymentConfirmationEmailStatuses.Sent
                            || mark.Attempts >= maxAttempts
                            || mark.LastAttemptAt > retryBefore)))
                .OrderBy(item => item.VerifiedAt)
                .Select(item => item.PaymentID)
                .Take(Math.Clamp(_options.BatchSize, 1, 100))
                .ToListAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }

        int sent = 0, failed = 0, skipped = 0;
        foreach (var paymentId in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await ProcessOneAsync(paymentId, now, retryBefore, maxAttempts, cancellationToken);
            switch (result)
            {
                case true: sent++; break;
                case false: failed++; break;
                default: skipped++; break;
            }
        }

        return new RunSummary(sent, failed, skipped);
    }

    /// <summary>True sent, false failed, null skipped (already claimed or no longer eligible).</summary>
    private async Task<bool?> ProcessOneAsync(
        Guid paymentId,
        DateTime now,
        DateTime retryBefore,
        int maxAttempts,
        CancellationToken cancellationToken)
    {
        PaymentConfirmationMessage? message;
        try
        {
            message = await ClaimAsync(paymentId, now, retryBefore, maxAttempts, cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Someone else claimed it first (the payment is the key): never send twice.
            return null;
        }

        if (message is null)
        {
            return null;
        }

        var ok = false;
        try
        {
            ok = await _mailer.TrySendAsync(message, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning("Payment confirmation email for {PaymentId} failed: {Error}", paymentId, exception.GetType().Name);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var mark = await scope.Db.PaymentConfirmationEmails.FirstAsync(item => item.PaymentID == paymentId, cancellationToken);
            mark.Status = ok ? DomainRules.PaymentConfirmationEmailStatuses.Sent : DomainRules.PaymentConfirmationEmailStatuses.Failed;
            mark.SentAt = ok ? _clock.GetUtcNow().UtcDateTime : null;
            await scope.Db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The claim stays "Sending" and is retried later; the payment is never touched.
            _logger.LogWarning("Payment confirmation email state for {PaymentId} was not saved: {Error}", paymentId, exception.GetType().Name);
        }

        _logger.LogInformation(
            ok ? "Payment confirmation email sent for {PaymentId}." : "Payment confirmation email not sent for {PaymentId}; it will be retried.",
            paymentId);
        return ok;
    }

    /// <summary>Claims the payment's email in one transaction and builds the message from its records.</summary>
    private async Task<PaymentConfirmationMessage?> ClaimAsync(
        Guid paymentId,
        DateTime now,
        DateTime retryBefore,
        int maxAttempts,
        CancellationToken cancellationToken)
    {
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var payment = await db.Payments.AsNoTracking().FirstOrDefaultAsync(item => item.PaymentID == paymentId, cancellationToken);
        // Checked again inside the claim: only a payment that is still Succeeded and verified is confirmed.
        if (payment is null
            || payment.Status != DomainRules.PaymentStatuses.Succeeded
            || payment.VerifiedAt is null
            || payment.UserID is null)
        {
            await scope.CommitAsync(cancellationToken);
            return null;
        }

        var mark = await db.PaymentConfirmationEmails.FirstOrDefaultAsync(item => item.PaymentID == paymentId, cancellationToken);
        if (mark is null)
        {
            db.PaymentConfirmationEmails.Add(new PaymentConfirmationEmail
            {
                PaymentID = paymentId,
                Status = DomainRules.PaymentConfirmationEmailStatuses.Sending,
                Attempts = 1,
                CreatedAt = now,
                LastAttemptAt = now,
            });
        }
        else if (mark.Status == DomainRules.PaymentConfirmationEmailStatuses.Sent
                 || mark.Attempts >= maxAttempts
                 || mark.LastAttemptAt > retryBefore)
        {
            await scope.CommitAsync(cancellationToken);
            return null;
        }
        else
        {
            mark.Status = DomainRules.PaymentConfirmationEmailStatuses.Sending;
            mark.Attempts += 1;
            mark.LastAttemptAt = now;
        }

        var payer = await db.Users.AsNoTracking()
            .Where(item => item.UserID == payment.UserID)
            .Select(item => new { item.Email, item.FullName })
            .FirstOrDefaultAsync(cancellationToken);
        Appointment? appointment = null;
        string? dietitianName = null;
        if (payment.AppointmentID is { } appointmentId)
        {
            appointment = await db.Appointments.AsNoTracking().FirstOrDefaultAsync(item => item.AppointmentID == appointmentId, cancellationToken);
            if (appointment is not null)
            {
                dietitianName = await db.Users.AsNoTracking()
                    .Where(item => item.UserID == appointment.DietitianID)
                    .Select(item => item.FullName)
                    .FirstOrDefaultAsync(cancellationToken);
            }
        }

        if (payer is null || string.IsNullOrWhiteSpace(payer.Email))
        {
            if (mark is null)
            {
                // Recorded as a failed attempt so it is not retried forever.
                var added = db.PaymentConfirmationEmails.Local.First(item => item.PaymentID == paymentId);
                added.Status = DomainRules.PaymentConfirmationEmailStatuses.Failed;
                added.Attempts = maxAttempts;
            }
            else
            {
                mark.Status = DomainRules.PaymentConfirmationEmailStatuses.Failed;
                mark.Attempts = maxAttempts;
            }

            await db.SaveChangesAsync(cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return null;
        }

        await db.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return Compose(payer.Email, payer.FullName, payment, appointment, dietitianName);
    }

    /// <summary>The email text. Only stored, safe metadata: no card or wallet details exist to include.</summary>
    public static PaymentConfirmationMessage Compose(
        string to,
        string? payerName,
        Payment payment,
        Appointment? appointment,
        string? dietitianName)
    {
        var culture = CultureInfo.InvariantCulture;
        var isTest = PaymentHistoryService.IsTestProvider(payment.Provider);
        var body = new StringBuilder();
        body.AppendLine(string.IsNullOrWhiteSpace(payerName) ? "Hello," : $"Hello {payerName},");
        body.AppendLine();
        body.AppendLine("Your SmartNutrition payment is confirmed.");
        if (isTest)
        {
            body.AppendLine(PaymentHistoryService.TestNotice);
        }

        body.AppendLine();
        body.AppendLine($"Receipt number: {PaymentHistoryService.ReceiptNumberOf(payment.PaymentID)}");
        body.AppendLine($"Payment: {PaymentHistoryService.PurposeLabelOf(payment.Purpose)}");
        body.AppendLine($"Amount: {payment.Amount.ToString("0.00", culture)} {payment.Currency}");
        body.AppendLine($"Method: {payment.Method}");
        body.AppendLine($"Paid on: {(payment.VerifiedAt ?? payment.CreatedAt).ToString("yyyy-MM-dd HH:mm", culture)} UTC");
        if (appointment is not null)
        {
            body.AppendLine();
            body.AppendLine($"Appointment: {appointment.StartsAt.ToString("yyyy-MM-dd HH:mm", culture)} UTC ({appointment.Mode})");
            if (!string.IsNullOrWhiteSpace(dietitianName))
            {
                body.AppendLine($"Dietitian: {dietitianName}");
            }

            body.AppendLine($"Consultation price: {appointment.ConsultationPriceSnapshot.ToString("0.00", culture)} {appointment.ConsultationCurrency}");
        }

        body.AppendLine();
        body.AppendLine("You can see this confirmation any time in the app under Profile > Payments.");
        var subject = isTest
            ? "SmartNutrition payment confirmation (test payment)"
            : "SmartNutrition payment confirmation";
        return new PaymentConfirmationMessage(to, subject, body.ToString());
    }
}

/// <summary>Runs the confirmation email processor on a timer. Registered only when email is configured.</summary>
public sealed class PaymentConfirmationEmailWorker : BackgroundService
{
    private readonly PaymentConfirmationEmailProcessor _processor;
    private readonly PaymentConfirmationEmailOptions _options;
    private readonly ILogger<PaymentConfirmationEmailWorker> _logger;

    public PaymentConfirmationEmailWorker(
        PaymentConfirmationEmailProcessor processor,
        IOptions<PaymentConfirmationEmailOptions> options,
        ILogger<PaymentConfirmationEmailWorker> logger)
    {
        _processor = processor;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(_options.IntervalSeconds, 15, 3600));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _processor.RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogWarning("Payment confirmation emails could not run: {Error}", exception.GetType().Name);
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
