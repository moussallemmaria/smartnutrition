using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SmartNutrition.Payments;

/// <summary>
/// FR-069 request-body limit for payment endpoints. Lowers the server's own limit where the host supports it
/// (Kestrel) and refuses a declared Content-Length above the limit with 413 before model binding.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class PaymentBodyLimitAttribute(long maxBytes) : Attribute, IResourceFilter, IOrderedFilter
{
    public long MaxBytes { get; } = maxBytes;

    public int Order => -2000;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var feature = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
        {
            feature.MaxRequestBodySize = MaxBytes;
        }

        if (context.HttpContext.Request.ContentLength > MaxBytes)
        {
            context.Result = new StatusCodeResult(StatusCodes.Status413PayloadTooLarge);
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}

/// <summary>
/// Headers for every simulated checkout response (decision 7): never cached, never framed, no referrer, and a
/// strict Content-Security-Policy that allows only this API's own script, style and fetch.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class CheckoutSecurityHeadersAttribute : Attribute, IResourceFilter, IOrderedFilter
{
    public const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'none'; "
        + "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    public int Order => -3000;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var headers = context.HttpContext.Response.Headers;
        headers.CacheControl = "no-store";
        headers.Pragma = "no-cache";
        headers.ContentSecurityPolicy = ContentSecurityPolicy;
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers.XContentTypeOptions = "nosniff";
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
