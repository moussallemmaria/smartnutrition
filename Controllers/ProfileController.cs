using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Profile;
using SmartNutrition.Planning;
using SmartNutrition.Profiles;

namespace SmartNutrition.Controllers;

// FR-002. The profile key is the validated token subject; the body never chooses
// whose profile is read or written. Data access goes through the user-scoped
// session only, and the endpoints answer 503 until that session is configured.
[ApiController]
[Route("api/profile")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ProfileController : ControllerBase
{
    private readonly ProfileService _profiles;
    private readonly MealPlanService _plans;
    private readonly ILogger<ProfileController> _logger;

    public ProfileController(ProfileService profiles, MealPlanService plans, ILogger<ProfileController> logger)
    {
        _profiles = profiles;
        _plans = plans;
        _logger = logger;
    }

    [HttpGet("options")]
    [ProducesResponseType<ProfileOptionsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> GetOptions(CancellationToken cancellationToken) =>
        RunAsync(userId => _profiles.GetOptionsAsync(userId, cancellationToken));

    [HttpGet]
    [ProducesResponseType<ProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Get(CancellationToken cancellationToken) =>
        RunAsync(userId => _profiles.GetAsync(userId, cancellationToken));

    [HttpPut]
    [ProducesResponseType<ProfileResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Save([FromBody] ProfileRequest request, CancellationToken cancellationToken)
    {
        var email = User.FindFirst(SupabaseAccessTokenValidator.EmailClaimType)?.Value;
        return RunAsync(async userId =>
        {
            var result = await _profiles.SaveAsync(userId, email, request, cancellationToken);
            if (result.Outcome == ProfileOutcome.Success)
            {
                await ApplyPlanRestrictionsAsync(userId, cancellationToken);
            }

            return result;
        });
    }

    // FR-037 / FR-038. The saved profile is the source of truth; a plan update that fails
    // is logged and retried on the next save, and never undoes the profile save.
    private async Task ApplyPlanRestrictionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            var update = await _plans.ApplyProfileRestrictionsAsync(userId, cancellationToken);
            if (update.Changed)
            {
                _logger.LogInformation(
                    "Profile restrictions updated the current plan: {Replaced} options replaced, {Cleared} choices cleared.",
                    update.OptionsReplaced,
                    update.SelectionsCleared);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(
                "The current plan could not be updated for new profile restrictions: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception));
        }
    }

    private async Task<IActionResult> RunAsync<T>(Func<Guid, Task<ProfileResult<T>>> action)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        ProfileResult<T> result;
        try
        {
            result = await action(userId);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Profile request could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Profiles are temporarily unavailable.");
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { MessageText: "dietitian_applicant_cannot_create_user_profile" })
        {
            // FR-076 (BR-096): an account registered for a dietitian application never becomes a Regular User.
            return Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "This account was registered for a dietitian application. Use a separate account for personal nutrition tracking.");
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { MessageText: "dietitian_applicant_cannot_create_user_profile" })
        {
            // FR-076 (BR-096): an account registered for a dietitian application never becomes a Regular User.
            return Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "This account was registered for a dietitian application. Use a separate account for personal nutrition tracking.");
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique)
        {
            var title = unique.ConstraintName?.Contains("Email", StringComparison.OrdinalIgnoreCase) == true
                ? "Another account already uses this email address."
                : "Your profile was saved from another device at the same time. Try again.";
            return Problem(statusCode: StatusCodes.Status409Conflict, title: title);
        }

        switch (result.Outcome)
        {
            case ProfileOutcome.Success:
                return Ok(result.Value);
            case ProfileOutcome.NotFound:
                return Problem(statusCode: StatusCodes.Status404NotFound, title: "No profile has been set up yet.");
            case ProfileOutcome.NotRegularUser:
                return Problem(statusCode: StatusCodes.Status403Forbidden, title: "Profiles are for user accounts.");
            default:
                foreach (var (field, message) in result.Errors)
                {
                    ModelState.AddModelError(field, message);
                }

                return ValidationProblem(ModelState);
        }
    }
}
