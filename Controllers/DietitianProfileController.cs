using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.Models.Dietitians;
using SmartNutrition.Payments;
using SmartNutrition.Professional;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-076: the signed-in dietitian's own professional profile: independent or clinic member, verification status,
/// and the fields a Verified dietitian may edit (specialization, languages, visit modes). Other roles get 403.
/// </summary>
[ApiController]
[Route("api/account/dietitian-profile")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class DietitianProfileController : ControllerBase
{
    private readonly DietitianProfileService _profiles;
    private readonly ILogger<DietitianProfileController> _logger;

    public DietitianProfileController(DietitianProfileService profiles, ILogger<DietitianProfileController> logger)
    {
        _profiles = profiles;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<DietitianOwnProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(CancellationToken cancellationToken) =>
        RunAsync(userId => _profiles.GetAsync(userId, cancellationToken));

    [HttpPut]
    [EnableRateLimiting(PaymentRateLimits.User)]
    [PaymentBodyLimit(2048)]
    [ProducesResponseType<DietitianOwnProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Update([FromBody] UpdateDietitianProfileRequest? request, CancellationToken cancellationToken) =>
        RunAsync(userId => _profiles.UpdateAsync(userId, request, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(Func<Guid, Task<ClinicManagementResult<T>>> action)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        try
        {
            return PlatformFeeResults.ToAction(this, await action(userId));
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Dietitian profile could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, DietitianProfileService.Messages.Unavailable);
        }
    }
}
