using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 Part 9D: if a retirement trigger refuses a new reference (for example a catalog record retired a moment
/// before the request saved), the request's transaction is never committed, so nothing was saved; the caller gets 409
/// with a clear message instead of an unhandled 500. Other exceptions are left to the existing handling.
/// </summary>
public sealed class CatalogRetirementRefusalFilter : IExceptionFilter
{
    private readonly ILogger<CatalogRetirementRefusalFilter> _logger;

    public CatalogRetirementRefusalFilter(ILogger<CatalogRetirementRefusalFilter> logger) => _logger = logger;

    public void OnException(ExceptionContext context)
    {
        if (context.ExceptionHandled || !CatalogAvailability.IsRetirementRefusal(context.Exception))
        {
            return;
        }

        _logger.LogInformation("A request referenced a retired catalog record and was refused; nothing was saved.");
        context.Result = new ObjectResult(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = CatalogAvailability.UnavailableMessage,
        })
        {
            StatusCode = StatusCodes.Status409Conflict,
        };
        context.ExceptionHandled = true;
    }
}
