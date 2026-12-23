using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Clinics;

namespace SmartNutrition.Controllers;

/// <summary>FR-075: maps a service result to the HTTP answer (400, 403, 404, 409, 503).</summary>
internal static class PlatformFeeResults
{
    public const int RetryAfterSeconds = 5;

    public static IActionResult ToAction<T>(ControllerBase controller, ClinicManagementResult<T> result)
        where T : class =>
        result.Outcome switch
        {
            ClinicManagementOutcome.Ok => controller.Ok(result.Value),
            ClinicManagementOutcome.Invalid => controller.ValidationProblem(new ValidationProblemDetails(
                result.Errors?.ToDictionary(pair => pair.Key, pair => pair.Value) ?? new Dictionary<string, string[]>())
            {
                Title = result.Message,
                Status = StatusCodes.Status400BadRequest,
            }),
            ClinicManagementOutcome.Forbidden => controller.Problem(statusCode: StatusCodes.Status403Forbidden, title: result.Message),
            ClinicManagementOutcome.NotFound => controller.Problem(statusCode: StatusCodes.Status404NotFound, title: result.Message),
            ClinicManagementOutcome.Conflict => controller.Problem(statusCode: StatusCodes.Status409Conflict, title: result.Message),
            _ => Unavailable(controller, result.Message ?? PlatformFees.PlatformFeeService.Messages.Unavailable),
        };

    public static IActionResult Unavailable(ControllerBase controller, string message)
    {
        controller.Response.Headers.RetryAfter = RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return controller.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: message);
    }
}
