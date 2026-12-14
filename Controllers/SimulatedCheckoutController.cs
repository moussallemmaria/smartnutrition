using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartNutrition.Models.Payments;
using SmartNutrition.Payments;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-069 simulated checkout page (test environment only). The checkout link carries its token in the URL
/// fragment, which browsers never send to a server: GET serves the same static page for every reference and
/// validates nothing. The page's script posts the token in the body of describe and submit, which validate the
/// reference and token. Unknown references, wrong tokens and a disabled simulator all get the same 404.
/// A submission is passed to the payment service, which only accepts the result after asking the simulator
/// itself; the page never shows or implies a successful payment.
/// </summary>
[ApiController]
[Route("api/payments/simulated/checkout/{reference}")]
[AllowAnonymous]
[EnableRateLimiting(PaymentRateLimits.Checkout)]
[CheckoutSecurityHeaders]
public sealed class SimulatedCheckoutController : ControllerBase
{
    public const int MaxTokenLength = 128;
    public const string NotFoundTitle = "This checkout is not available.";

    private readonly PaymentMethodCatalog _catalog;
    private readonly DepositPaymentService _payments;

    public SimulatedCheckoutController(PaymentMethodCatalog catalog, DepositPaymentService payments)
    {
        _catalog = catalog;
        _payments = payments;
    }

    [HttpGet]
    [Produces("text/html")]
    public IActionResult Page(string reference)
    {
        if (Simulator() is null)
        {
            return CheckoutNotFound();
        }

        // Identical bytes for every reference: no lookup, no data.
        return new ViewResult { ViewName = "~/Views/SimulatedCheckout/Index.cshtml" };
    }

    [HttpPost("describe")]
    [Produces("application/json")]
    [PaymentBodyLimit(1024)]
    public IActionResult Describe(string reference, [FromBody] SimulatedCheckoutDescribeRequest request)
    {
        var simulator = Simulator();
        var view = simulator is null || !TokenShapeValid(request.Token)
            ? null
            : simulator.Describe(reference, request.Token!);
        if (view is null)
        {
            return CheckoutNotFound();
        }

        return Ok(new SimulatedCheckoutDescribeResponse
        {
            Method = view.Method,
            Amount = view.Amount,
            Currency = view.Currency,
            ExpiresAt = view.ExpiresAt,
            AcceptsPayment = view.AcceptsPayment,
            Label = view.Label,
        });
    }

    [HttpPost("submit")]
    [Produces("application/json")]
    [PaymentBodyLimit(1024)]
    public async Task<IActionResult> Submit(
        string reference,
        [FromBody] SimulatedCheckoutSubmitRequest request,
        CancellationToken cancellationToken)
    {
        // Exact names only: a number such as "0" must not be read as Pay.
        if (request.Action is null
            || !Enum.GetNames<SimulatedCheckoutAction>().Contains(request.Action, StringComparer.Ordinal)
            || !Enum.TryParse<SimulatedCheckoutAction>(request.Action, ignoreCase: false, out var action))
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Action must be Pay, Decline or Cancel.");
        }

        if (Simulator() is null || !TokenShapeValid(request.Token))
        {
            return CheckoutNotFound();
        }

        var outcome = await _payments.SubmitSimulatedCheckoutAsync(reference, request.Token!, action, cancellationToken);
        return outcome switch
        {
            SimulatedSubmissionOutcome.Submitted => Ok(new SimulatedCheckoutSubmitResponse { Message = DepositPaymentMessages.CheckoutSubmitted }),
            SimulatedSubmissionOutcome.Closed => Ok(new SimulatedCheckoutSubmitResponse { Message = DepositPaymentMessages.CheckoutClosed }),
            _ => CheckoutNotFound(),
        };
    }

    private ISimulatedCheckoutProvider? Simulator() =>
        _catalog.ProviderNamed(PaymentProviderNames.Simulated) as ISimulatedCheckoutProvider;

    private static bool TokenShapeValid(string? token) =>
        !string.IsNullOrEmpty(token) && token.Length <= MaxTokenLength;

    /// <summary>The one answer for an unknown reference, a wrong token and a disabled simulator.</summary>
    private ObjectResult CheckoutNotFound() =>
        new(new ProblemDetails { Status = StatusCodes.Status404NotFound, Title = NotFoundTitle })
        {
            StatusCode = StatusCodes.Status404NotFound,
            ContentTypes = { "application/problem+json" },
        };
}
