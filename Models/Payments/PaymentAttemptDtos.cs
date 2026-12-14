using System.Text.Json.Serialization;
using SmartNutrition.Payments;

namespace SmartNutrition.Models.Payments;

// FR-069 Phase 4 contracts. Requests reject unknown JSON members, so a client cannot send an amount, a currency,
// a user ID or any card or wallet credential: the request fails with 400 instead of the field being ignored.
// Responses never carry a provider reference, signing key, signature or (outside checkoutPath) the checkout token.

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class StartPaymentAttemptRequest
{
    /// <summary>Card, Whish or OMT. The amount and currency always come from the appointment.</summary>
    public string? Method { get; init; }
}

public sealed class PaymentMethodsResponse
{
    public bool Available { get; init; }
    public string? Message { get; init; }
    public IReadOnlyList<PaymentMethodItem> Methods { get; init; } = Array.Empty<PaymentMethodItem>();
}

public sealed class PaymentMethodItem
{
    public string Method { get; init; } = string.Empty;
    public bool IsTest { get; init; }
    public string? TestLabel { get; init; }
}

public sealed class PaymentAttemptResponse
{
    public Guid PaymentId { get; init; }
    public Guid AppointmentId { get; init; }
    public string Method { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? StatusReason { get; init; }

    /// <summary>For display only. Always the server's frozen deposit, never a client value.</summary>
    public decimal Amount { get; init; }
    public string Currency { get; init; } = string.Empty;
    public DateTime? AttemptExpiresAt { get; init; }

    /// <summary>
    /// Only when an attempt is started or resumed: the scoped bearer link to the payment page
    /// (<c>/api/payments/simulated/checkout/{reference}#token=…</c>). The app opens it and does not store it.
    /// </summary>
    public string? CheckoutPath { get; init; }
    public bool IsTest { get; init; }
    public string? TestLabel { get; init; }
    public string AppointmentStatus { get; init; } = string.Empty;
    public bool RecordLost { get; init; }
    public string? ReversalLabel { get; init; }
    public string? Notice { get; init; }

    /// <summary>
    /// Other deposit payments of the same appointment that are Refund pending (BR-060). Lets the app keep a
    /// settled deposit as the one shown (approval clarification 5) while still saying a return is in progress.
    /// </summary>
    public int OtherPaymentsBeingReturned { get; init; }

    public static PaymentAttemptResponse From(DepositAttemptView view, bool includeCheckoutPath) => new()
    {
        PaymentId = view.PaymentId,
        AppointmentId = view.AppointmentId,
        Method = view.Method,
        Status = view.Status,
        StatusReason = view.StatusReason,
        Amount = view.Amount,
        Currency = view.Currency,
        AttemptExpiresAt = view.AttemptExpiresAt,
        CheckoutPath = includeCheckoutPath ? view.CheckoutPath : null,
        IsTest = view.IsTest,
        TestLabel = view.TestLabel,
        AppointmentStatus = view.AppointmentStatus,
        RecordLost = view.RecordLost,
        ReversalLabel = view.ReversalLabel,
        Notice = view.Notice,
        OtherPaymentsBeingReturned = view.OtherPaymentsBeingReturned,
    };
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class SimulatedCheckoutDescribeRequest
{
    public string? Token { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class SimulatedCheckoutSubmitRequest
{
    public string? Token { get; init; }

    /// <summary>Pay, Decline or Cancel.</summary>
    public string? Action { get; init; }
}

/// <summary>What the checkout page shows. No reference, token or provider internals.</summary>
public sealed class SimulatedCheckoutDescribeResponse
{
    public string Method { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string Currency { get; init; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; init; }
    public bool AcceptsPayment { get; init; }
    public string Label { get; init; } = string.Empty;
}

/// <summary>After a choice on the checkout page. Deliberately never says whether a payment succeeded.</summary>
public sealed class SimulatedCheckoutSubmitResponse
{
    public string Message { get; init; } = string.Empty;
}
