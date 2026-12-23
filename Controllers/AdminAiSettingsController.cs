using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Clinics;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 Part 10 System Administrator AI settings. GET returns the AI Assistant and Food Photo Analysis settings
/// (on/off, model, timeout, the allowed models and whether provider credentials are configured, never the credentials
/// themselves). PUT {feature} (assistant or food-photo) replaces one feature's settings. The caller is identified by the
/// validated access token alone and must be an active System Administrator (403 otherwise).
/// </summary>
[ApiController]
[Route("api/admin/ai-settings")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminAiSettingsController : ControllerBase
{
    private readonly AdminAiSettingsService _settings;
    private readonly ILogger<AdminAiSettingsController> _logger;

    public AdminAiSettingsController(AdminAiSettingsService settings, ILogger<AdminAiSettingsController> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<AdminAiSettingsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        return await Run(() => _settings.GetAsync(userId, cancellationToken), AdminAiSettingsService.Messages.ReadUnavailable, "read");
    }

    /// <summary><c>feature</c>: assistant or food-photo. A null model or timeout returns to the configured value.</summary>
    [HttpPut("{feature}")]
    [Consumes("application/json")]
    [ProducesResponseType<AdminAiFeatureSettings>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Update(string feature, [FromBody] AdminAiFeatureSettingsRequest? request, CancellationToken cancellationToken)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        return await Run(() => _settings.UpdateAsync(actor, feature, request, cancellationToken), AdminAiSettingsService.Messages.Unavailable, "update");
    }

    private async Task<IActionResult> Run<T>(Func<Task<ClinicManagementResult<T>>> action, string unavailable, string operation)
        where T : class
    {
        try
        {
            return PlatformFeeResults.ToAction(this, await action());
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "The admin AI settings could not {Operation}: {Reason}",
                operation,
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, unavailable);
        }
    }
}
