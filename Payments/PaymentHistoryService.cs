using Microsoft.EntityFrameworkCore;
using SmartNutrition.Data;
using SmartNutrition.Models.Payments;

namespace SmartNutrition.Payments;

public enum PaymentHistoryOutcome
{
    Ok,
    /// <summary>The caller's role has no payment view (for example a platform Admin), or the account is unknown.</summary>
    Forbidden,
    /// <summary>The payment does not exist or the caller may not see it (the two are never told apart).</summary>
    NotFound,
    /// <summary>The payment exists and is visible but has no receipt (it did not succeed).</summary>
    NoReceipt,
    Unavailable,
}

public sealed record PaymentHistoryResult<T>(PaymentHistoryOutcome Outcome, T? Value, string? Message = null)
    where T : class
{
    public static PaymentHistoryResult<T> Ok(T value) => new(PaymentHistoryOutcome.Ok, value);
    public static PaymentHistoryResult<T> Fail(PaymentHistoryOutcome outcome, string message) => new(outcome, null, message);
}

/// <summary>
/// FR-070 payment records and confirmations, read from the FR-069 Payments table (no copy is kept). Who sees
/// what is decided here, from the caller's stored role, never from the request:
/// <list type="bullet">
/// <item>Regular User: only payments they made (Payments.UserID).</item>
/// <item>Dietitian: deposits for appointments booked with them.</item>
/// <item>Clinic Administrator: deposits for appointments with the dietitians of the clinics they manage, and
/// payments recorded for those clinics.</item>
/// </list>
/// Any other role is refused. A payment outside the caller's view answers exactly like one that does not exist.
/// Reads use the trusted connection with these filters applied in every query. NFR-002: a request reads the stored
/// role, then everything it shows in one statement, because each statement is a network round trip.
/// </summary>
public sealed class PaymentHistoryService
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;
    public const string TestNotice = "Test payment – no money moved.";

    public static class Messages
    {
        public const string NotFound = "This payment was not found.";
        public const string Forbidden = "Payment records are available to users, dietitians and clinic administrators.";
        public const string NoReceipt = "A confirmation is available only for a completed payment.";
        public const string Unavailable = "Payment records are temporarily unavailable. Please try again shortly.";
    }

    /// <summary>Providers whose payments moved no money (FR-069 simulator, FR-063 isolated test settlement).</summary>
    private static readonly HashSet<string> TestProviders = new(StringComparer.Ordinal) { "Simulated", "IsolatedTest" };

    private readonly ITrustedDatabase _trusted;

    public PaymentHistoryService(ITrustedDatabase trusted)
    {
        _trusted = trusted;
    }

    private enum ViewerKind
    {
        Payer,
        Dietitian,
        ClinicAdmin,
    }

    private sealed record Viewer(Guid Id, ViewerKind Kind)
    {
        public string Role => Kind switch
        {
            ViewerKind.Dietitian => DomainRules.Roles.Dietitian,
            ViewerKind.ClinicAdmin => DomainRules.Roles.ClinicAdmin,
            _ => DomainRules.Roles.User,
        };

        public bool IsPayer => Kind == ViewerKind.Payer;
    }

    public async Task<PaymentHistoryResult<PaymentHistoryPageResponse>> ListAsync(
        Guid viewerId,
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return PaymentHistoryResult<PaymentHistoryPageResponse>.Fail(PaymentHistoryOutcome.Unavailable, Messages.Unavailable);
        }

        var skip = Math.Max(0, offset ?? 0);
        var take = Math.Clamp(limit ?? DefaultPageSize, 1, MaxPageSize);
        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var viewer = await ResolveViewerAsync(db, viewerId, cancellationToken);
        if (viewer is null)
        {
            await scope.CommitAsync(cancellationToken);
            return PaymentHistoryResult<PaymentHistoryPageResponse>.Fail(PaymentHistoryOutcome.Forbidden, Messages.Forbidden);
        }

        // Every record is kept: a later failed attempt never hides an earlier one.
        var rows = await WithDetails(db, Visible(db, viewer))
            .OrderByDescending(item => item.Payment.CreatedAt)
            .ThenByDescending(item => item.Payment.PaymentID)
            .Skip(skip)
            .Take(take + 1)
            .ToListAsync(cancellationToken);
        var hasMore = rows.Count > take;
        rows = rows.Take(take).ToList();
        await scope.CommitAsync(cancellationToken);
        var context = ContextOf(rows);

        return PaymentHistoryResult<PaymentHistoryPageResponse>.Ok(new PaymentHistoryPageResponse
        {
            ViewerRole = viewer.Role,
            Items = rows.Select(row => Map(row.Payment, viewer, context)).ToList(),
            Offset = skip,
            Limit = take,
            HasMore = hasMore,
        });
    }

    public async Task<PaymentHistoryResult<PaymentDetailResponse>> GetAsync(
        Guid viewerId,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        var loaded = await LoadOneAsync(viewerId, paymentId, cancellationToken);
        if (loaded.Failure is { } failure)
        {
            return PaymentHistoryResult<PaymentDetailResponse>.Fail(failure.Outcome, failure.Message);
        }

        var (payment, viewer, context) = (loaded.Payment!, loaded.Viewer!, loaded.Context!);
        var item = Map(payment, viewer, context);
        return PaymentHistoryResult<PaymentDetailResponse>.Ok(new PaymentDetailResponse
        {
            ViewerRole = viewer.Role,
            Payment = item,
            Explanation = Explain(payment, viewer),
            UpdatedAt = payment.UpdatedAt,
        });
    }

    public async Task<PaymentHistoryResult<PaymentReceiptResponse>> GetReceiptAsync(
        Guid viewerId,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        var loaded = await LoadOneAsync(viewerId, paymentId, cancellationToken);
        if (loaded.Failure is { } failure)
        {
            return PaymentHistoryResult<PaymentReceiptResponse>.Fail(failure.Outcome, failure.Message);
        }

        var (payment, viewer, context) = (loaded.Payment!, loaded.Viewer!, loaded.Context!);
        if (!HasReceipt(payment))
        {
            return PaymentHistoryResult<PaymentReceiptResponse>.Fail(PaymentHistoryOutcome.NoReceipt, Messages.NoReceipt);
        }

        return PaymentHistoryResult<PaymentReceiptResponse>.Ok(BuildReceipt(payment, viewer.IsPayer, context));
    }

    /// <summary>Only a completed payment has a confirmation: Pending, Failed, RefundPending, Reversed and Refunded do not.</summary>
    public static bool HasReceipt(Payment payment) =>
        string.Equals(payment.Status, DomainRules.PaymentStatuses.Succeeded, StringComparison.Ordinal);

    public static string ReceiptNumberOf(Guid paymentId) =>
        "SN-" + paymentId.ToString("N")[..12].ToUpperInvariant();

    public static bool IsTestProvider(string? provider) => provider is not null && TestProviders.Contains(provider);

    public static string PurposeLabelOf(string purpose) => purpose switch
    {
        DomainRules.PaymentPurposes.AppointmentDeposit => "Appointment deposit (50%)",
        DomainRules.PaymentPurposes.Subscription => "Subscription",
        DomainRules.PaymentPurposes.ClinicPlatformFee => "Clinic Platform Fee",
        _ => purpose,
    };

    /// <summary>Plain-language status and tone from the stored status and reason.</summary>
    public static (string Label, string Tone) StatusOf(string status, string? reason) => status switch
    {
        DomainRules.PaymentStatuses.Succeeded => ("Paid", "success"),
        DomainRules.PaymentStatuses.Pending => ("Pending", "pending"),
        DomainRules.PaymentStatuses.RefundPending => ("Refund pending", "refund"),
        DomainRules.PaymentStatuses.Reversed => ("Reversed", "refund"),
        DomainRules.PaymentStatuses.Refunded => ("Refunded", "refund"),
        DomainRules.PaymentStatuses.Failed => reason switch
        {
            DomainRules.PaymentStatusReasons.Declined => ("Declined", "failed"),
            DomainRules.PaymentStatusReasons.Expired => ("Expired", "failed"),
            DomainRules.PaymentStatusReasons.Abandoned => ("Cancelled", "failed"),
            DomainRules.PaymentStatusReasons.Superseded => ("Replaced by another method", "failed"),
            DomainRules.PaymentStatusReasons.AppointmentCancelled => ("Cancelled with the appointment", "failed"),
            _ => ("Failed", "failed"),
        },
        _ => (status, "pending"),
    };

    internal sealed record Context(
        IReadOnlyDictionary<Guid, Appointment> Appointments,
        IReadOnlyDictionary<Guid, string> Names)
    {
        /// <summary>FR-075: fee records of Clinic Platform Fee payments, by FeeID, with their clinic's name.</summary>
        public IReadOnlyDictionary<Guid, (ClinicPlatformFee Fee, string? ClinicName)> Fees { get; init; } =
            new Dictionary<Guid, (ClinicPlatformFee Fee, string? ClinicName)>();
    }

    internal static PaymentReceiptResponse BuildReceipt(Payment payment, bool forPayer, Context context)
    {
        var appointment = AppointmentOf(payment, context, includeClient: !forPayer);
        var isTest = IsTestProvider(payment.Provider);
        decimal? remaining = null;
        if (appointment is not null
            && string.Equals(payment.Purpose, DomainRules.PaymentPurposes.AppointmentDeposit, StringComparison.Ordinal)
            && string.Equals(appointment.ConsultationCurrency, payment.Currency, StringComparison.Ordinal))
        {
            remaining = Math.Max(0m, appointment.ConsultationPrice - payment.Amount);
        }

        return new PaymentReceiptResponse
        {
            ReceiptNumber = ReceiptNumberOf(payment.PaymentID),
            PaymentId = payment.PaymentID,
            PaidBy = payment.UserID is { } payer && context.Names.TryGetValue(payer, out var name) ? name : null,
            Amount = payment.Amount,
            Currency = payment.Currency,
            Method = payment.Method,
            PurposeLabel = PurposeLabelOf(payment.Purpose),
            Status = payment.Status,
            PaidAt = payment.VerifiedAt ?? payment.CreatedAt,
            Reference = forPayer ? payment.ProviderReference : null,
            IsTest = isTest,
            TestNotice = isTest ? TestNotice : null,
            Appointment = appointment,
            PlatformFee = PlatformFeeOf(payment, context),
            RemainingAmount = remaining,
        };
    }

    /// <summary>FR-075: the billing period and stored status of the fee a Clinic Platform Fee payment was for.</summary>
    private static PaymentPlatformFeeSummary? PlatformFeeOf(Payment payment, Context context)
    {
        if (payment.ClinicPlatformFeeID is not { } feeId || !context.Fees.TryGetValue(feeId, out var entry))
        {
            return null;
        }

        return new PaymentPlatformFeeSummary
        {
            FeeId = entry.Fee.FeeID,
            PeriodStart = entry.Fee.PeriodStart,
            PeriodEnd = entry.Fee.PeriodEnd,
            PeriodLabel = entry.Fee.PeriodStart.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
            DueDate = entry.Fee.DueDate,
            FeeStatus = entry.Fee.Status,
            ClinicName = entry.ClinicName,
        };
    }

    private sealed record LoadedOne(
        Payment? Payment,
        Viewer? Viewer,
        Context? Context,
        (PaymentHistoryOutcome Outcome, string Message)? Failure);

    private async Task<LoadedOne> LoadOneAsync(Guid viewerId, Guid paymentId, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return new LoadedOne(null, null, null, (PaymentHistoryOutcome.Unavailable, Messages.Unavailable));
        }

        await using var scope = await _trusted.BeginAsync(cancellationToken);
        var db = scope.Db;
        var viewer = await ResolveViewerAsync(db, viewerId, cancellationToken);
        if (viewer is null)
        {
            await scope.CommitAsync(cancellationToken);
            return new LoadedOne(null, null, null, (PaymentHistoryOutcome.Forbidden, Messages.Forbidden));
        }

        var row = await WithDetails(db, Visible(db, viewer).Where(item => item.PaymentID == paymentId))
            .FirstOrDefaultAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        if (row is null)
        {
            return new LoadedOne(null, null, null, (PaymentHistoryOutcome.NotFound, Messages.NotFound));
        }

        return new LoadedOne(row.Payment, viewer, ContextOf([row]), null);
    }

    private static async Task<Viewer?> ResolveViewerAsync(ApplicationDbContext db, Guid viewerId, CancellationToken cancellationToken)
    {
        var role = await db.Users.AsNoTracking()
            .Where(item => item.UserID == viewerId)
            .Select(item => item.Role)
            .FirstOrDefaultAsync(cancellationToken);
        return role switch
        {
            DomainRules.Roles.User => new Viewer(viewerId, ViewerKind.Payer),
            DomainRules.Roles.Dietitian => new Viewer(viewerId, ViewerKind.Dietitian),
            DomainRules.Roles.ClinicAdmin => new Viewer(viewerId, ViewerKind.ClinicAdmin),
            _ => null,
        };
    }

    private static IQueryable<Payment> Visible(ApplicationDbContext db, Viewer viewer)
    {
        var payments = db.Payments.AsNoTracking();
        switch (viewer.Kind)
        {
            case ViewerKind.Payer:
                return payments.Where(item => item.UserID == viewer.Id);
            case ViewerKind.Dietitian:
                return payments.Where(item =>
                    item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit
                    && item.AppointmentID != null
                    && db.Appointments.Any(appointment =>
                        appointment.AppointmentID == item.AppointmentID && appointment.DietitianID == viewer.Id));
            default:
                // The clinics this administrator manages, read inside the same statement (none: no payment matches).
                var managed = db.Clinics.Where(clinic => clinic.ManagerUserID == viewer.Id);

                // FR-073: a deposit belongs to the clinic recorded on its appointment at booking time. The
                // dietitian's current clinic is never used (it showed a new clinic a dietitian's earlier
                // deposits). Unresolved and Independent appointments have no clinic, so no clinic sees their
                // deposits. Payments.ClinicID still covers clinic-level records such as fees.
                return payments.Where(item =>
                    (item.ClinicID != null && managed.Any(clinic => clinic.ClinicID == item.ClinicID))
                    || (item.Purpose == DomainRules.PaymentPurposes.AppointmentDeposit
                        && item.AppointmentID != null
                        && db.Appointments.Any(appointment =>
                            appointment.AppointmentID == item.AppointmentID
                            && appointment.ClinicID != null
                            && managed.Any(clinic => clinic.ClinicID == appointment.ClinicID))));
        }
    }

    /// <summary>A visible payment with everything its views show. Of people, only the name is read.</summary>
    private sealed class PaymentRow
    {
        public required Payment Payment { get; init; }
        public Appointment? Appointment { get; init; }
        public string? PayerName { get; init; }
        public string? DietitianName { get; init; }
        public string? ClientName { get; init; }
        public ClinicPlatformFee? Fee { get; init; }
        public string? FeeClinicName { get; init; }
    }

    /// <summary>
    /// Adds the details to payments already limited by <see cref="Visible"/>. Every join is a left join on a primary
    /// key, so it never adds, repeats or drops a payment.
    /// </summary>
    private static IQueryable<PaymentRow> WithDetails(ApplicationDbContext db, IQueryable<Payment> visible) =>
        from payment in visible
        join appointmentRow in db.Appointments.AsNoTracking() on payment.AppointmentID equals (Guid?)appointmentRow.AppointmentID into appointments
        from appointment in appointments.DefaultIfEmpty()
        join payerRow in db.Users on payment.UserID equals (Guid?)payerRow.UserID into payers
        from payer in payers.DefaultIfEmpty()
        join dietitianRow in db.Users on (Guid?)appointment.DietitianID equals (Guid?)dietitianRow.UserID into dietitians
        from dietitian in dietitians.DefaultIfEmpty()
        join clientRow in db.Users on appointment.UserID equals (Guid?)clientRow.UserID into clients
        from client in clients.DefaultIfEmpty()
        join feeRow in db.ClinicPlatformFees.AsNoTracking() on payment.ClinicPlatformFeeID equals (Guid?)feeRow.FeeID into fees
        from fee in fees.DefaultIfEmpty()
        join feeClinicRow in db.Clinics on (Guid?)fee.ClinicID equals (Guid?)feeClinicRow.ClinicID into feeClinics
        from feeClinic in feeClinics.DefaultIfEmpty()
        select new PaymentRow
        {
            Payment = payment,
            Appointment = appointment,
            PayerName = payer.FullName,
            DietitianName = dietitian.FullName,
            ClientName = client.FullName,
            Fee = fee,
            FeeClinicName = feeClinic.ClinicName,
        };

    private static Context ContextOf(IReadOnlyList<PaymentRow> rows)
    {
        var appointments = new Dictionary<Guid, Appointment>();
        var names = new Dictionary<Guid, string>();
        var fees = new Dictionary<Guid, (ClinicPlatformFee Fee, string? ClinicName)>();
        void Name(Guid? id, string? name)
        {
            if (id is { } known && name is not null)
            {
                names[known] = name;
            }
        }

        foreach (var row in rows)
        {
            Name(row.Payment.UserID, row.PayerName);
            if (row.Appointment is { } appointment)
            {
                appointments[appointment.AppointmentID] = appointment;
                Name(appointment.DietitianID, row.DietitianName);
                Name(appointment.UserID, row.ClientName);
            }

            if (row.Fee is { } fee)
            {
                fees[fee.FeeID] = (fee, row.FeeClinicName);
            }
        }

        return new Context(appointments, names) { Fees = fees };
    }

    private static PaymentHistoryItemResponse Map(Payment payment, Viewer viewer, Context context)
    {
        var (label, tone) = StatusOf(payment.Status, payment.StatusReason);
        return new PaymentHistoryItemResponse
        {
            PaymentId = payment.PaymentID,
            Amount = payment.Amount,
            Currency = payment.Currency,
            Method = payment.Method,
            Purpose = payment.Purpose,
            PurposeLabel = PurposeLabelOf(payment.Purpose),
            Status = payment.Status,
            StatusReason = payment.StatusReason,
            StatusLabel = label,
            StatusTone = tone,
            CreatedAt = payment.CreatedAt,
            VerifiedAt = payment.VerifiedAt,
            IsTest = IsTestProvider(payment.Provider),
            ReceiptAvailable = HasReceipt(payment),
            Reference = viewer.IsPayer ? payment.ProviderReference : null,
            Appointment = AppointmentOf(payment, context, includeClient: !viewer.IsPayer),
            PlatformFee = PlatformFeeOf(payment, context),
        };
    }

    private static PaymentAppointmentSummary? AppointmentOf(Payment payment, Context context, bool includeClient)
    {
        if (payment.AppointmentID is not { } id || !context.Appointments.TryGetValue(id, out var appointment))
        {
            return null;
        }

        return new PaymentAppointmentSummary
        {
            AppointmentId = appointment.AppointmentID,
            StartsAt = appointment.StartsAt,
            EndsAt = appointment.EndsAt,
            Mode = appointment.Mode,
            Status = appointment.Status,
            DietitianName = context.Names.TryGetValue(appointment.DietitianID, out var dietitian) ? dietitian : null,
            ClientName = includeClient && appointment.UserID is { } client && context.Names.TryGetValue(client, out var name) ? name : null,
            ConsultationPrice = appointment.ConsultationPriceSnapshot,
            ConsultationCurrency = appointment.ConsultationCurrency,
            RequiredDepositAmount = appointment.RequiredDepositAmount,
        };
    }

    private static string Explain(Payment payment, Viewer viewer)
    {
        if (string.Equals(payment.Purpose, DomainRules.PaymentPurposes.ClinicPlatformFee, StringComparison.Ordinal))
        {
            return ExplainPlatformFee(payment);
        }

        var you = viewer.IsPayer;
        return payment.Status switch
        {
            DomainRules.PaymentStatuses.Succeeded => you
                ? "This payment is complete. Its confirmation is available below."
                : "This deposit is complete.",
            DomainRules.PaymentStatuses.Pending => "This payment has not been confirmed yet. Nothing is confirmed until the payment provider's answer is checked.",
            DomainRules.PaymentStatuses.RefundPending => "This payment could not be used and is being returned.",
            DomainRules.PaymentStatuses.Reversed => "This payment could not be used and was returned.",
            DomainRules.PaymentStatuses.Refunded => "This deposit was returned after the appointment was cancelled.",
            _ => payment.StatusReason switch
            {
                DomainRules.PaymentStatusReasons.Declined => "The payment was declined. No deposit was taken.",
                DomainRules.PaymentStatusReasons.Expired => "The reservation ended before the payment was completed. No deposit was taken.",
                DomainRules.PaymentStatusReasons.Abandoned => "The payment was cancelled. No deposit was taken.",
                DomainRules.PaymentStatusReasons.Superseded => "Another payment method was chosen instead. No deposit was taken by this attempt.",
                DomainRules.PaymentStatusReasons.AppointmentCancelled => "The appointment was cancelled before this payment completed. No deposit was taken.",
                _ => "The payment did not complete. No deposit was taken.",
            },
        };
    }

    /// <summary>FR-075 wording: the fee stays due after any payment that did not complete (BR-084, BR-089).</summary>
    internal static string ExplainPlatformFee(Payment payment) => payment.Status switch
    {
        DomainRules.PaymentStatuses.Succeeded => "This clinic platform fee payment is complete. Its confirmation is available below.",
        DomainRules.PaymentStatuses.Pending => "This payment has not been confirmed yet. Nothing is confirmed until the payment provider's answer is checked. The fee stays due meanwhile.",
        DomainRules.PaymentStatuses.RefundPending => "This payment could not be used for the fee and is being returned.",
        DomainRules.PaymentStatuses.Reversed => "This payment could not be used for the fee and was returned.",
        _ => payment.StatusReason switch
        {
            DomainRules.PaymentStatusReasons.Declined => "The payment was declined. The fee is still due and can be paid again.",
            DomainRules.PaymentStatusReasons.Expired => "The payment window closed before the payment was completed. The fee is still due.",
            DomainRules.PaymentStatusReasons.Abandoned => "The payment was cancelled. The fee is still due.",
            DomainRules.PaymentStatusReasons.Superseded => "Another payment method was chosen instead. Nothing was taken by this attempt.",
            _ => "The payment did not complete. The fee is still due.",
        },
    };
}
