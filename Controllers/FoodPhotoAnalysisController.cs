using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;
using SmartNutrition.Models.FoodAnalysis;

namespace SmartNutrition.Controllers;

// FR-024 / FR-040 / FR-041. JWT subject owns every analysis. No client plan flag.
[ApiController]
[Route("api/account/food-photo-analyses")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class FoodPhotoAnalysisController : ControllerBase
{
    private readonly FoodPhotoAnalysisService _analyses;
    private readonly ILogger<FoodPhotoAnalysisController> _logger;

    public FoodPhotoAnalysisController(
        FoodPhotoAnalysisService analyses,
        ILogger<FoodPhotoAnalysisController> logger)
    {
        _analyses = analyses;
        _logger = logger;
    }

    [HttpGet("access")]
    [ProducesResponseType<FoodPhotoAccessResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetAccess(CancellationToken cancellationToken) =>
        RunAsync(userId => _analyses.GetAccessAsync(userId, cancellationToken));

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<FoodPhotoAnalysisSummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken) =>
        RunAsync(userId => _analyses.ListAsync(userId, cancellationToken));

    [HttpGet("{analysisId:guid}")]
    [ProducesResponseType<FoodPhotoAnalysisResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Get(Guid analysisId, CancellationToken cancellationToken)
    {
        if (!TryReadAccessToken(out var accessToken))
        {
            return Task.FromResult<IActionResult>(Unauthorized());
        }

        return RunAsync(userId => _analyses.GetAsync(userId, analysisId, accessToken, cancellationToken));
    }

    [HttpPost]
    [RequestSizeLimit(FoodPhotoValidation.MaxBytes + (256 * 1024))]
    [ProducesResponseType<FoodPhotoAnalysisResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Analyze(IFormFile? photo, CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        if (!TryReadAccessToken(out var accessToken))
        {
            return Unauthorized();
        }

        if (photo is null || photo.Length == 0)
        {
            return ValidationProblem("photo", "Choose a food photo first.");
        }

        await using var buffer = new MemoryStream();
        await photo.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();

        FoodPhotoResult<FoodPhotoAnalysisResponse> result;
        try
        {
            result = await _analyses.AnalyzeAsync(
                userId,
                accessToken,
                photo.ContentType,
                photo.FileName,
                bytes,
                cancellationToken);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Food photo analysis could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Food photo analysis is temporarily unavailable.");
        }

        return Map(result, created: true, field: "photo");
    }

    // FR-042. Correct food name / portion on a pending analysis before confirm.
    [HttpPut("{analysisId:guid}/items")]
    [ProducesResponseType<FoodPhotoAnalysisResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> CorrectItems(
        Guid analysisId,
        [FromBody] FoodPhotoCorrectionRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryReadAccessToken(out var accessToken))
        {
            return Task.FromResult<IActionResult>(Unauthorized());
        }

        return RunAsync(
            userId => _analyses.CorrectItemsAsync(
                userId,
                analysisId,
                request ?? new FoodPhotoCorrectionRequest(),
                accessToken,
                cancellationToken),
            field: "items");
    }

    // FR-041. Confirm pending analysis into the caller's daily food log.
    [HttpPost("{analysisId:guid}/confirm")]
    [ProducesResponseType<FoodPhotoAnalysisResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Confirm(Guid analysisId, CancellationToken cancellationToken)
    {
        if (!TryReadAccessToken(out var accessToken))
        {
            return Task.FromResult<IActionResult>(Unauthorized());
        }

        return RunAsync(
            userId => _analyses.ConfirmAsync(userId, analysisId, accessToken, cancellationToken),
            field: "analysis");
    }

    private async Task<IActionResult> RunAsync<T>(
        Func<Guid, Task<FoodPhotoResult<T>>> action,
        bool created = false,
        string? field = null)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        FoodPhotoResult<T> result;
        try
        {
            result = await action(userId);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Food photo analysis could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Food photo analysis is temporarily unavailable.");
        }

        return Map(result, created, field);
    }

    private IActionResult Map<T>(FoodPhotoResult<T> result, bool created, string? field)
        where T : class =>
        result.Outcome switch
        {
            FoodPhotoOutcome.Success when created => StatusCode(StatusCodes.Status201Created, result.Value),
            FoodPhotoOutcome.Success => Ok(result.Value),
            FoodPhotoOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            FoodPhotoOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Food photo analysis is for user accounts."),
            FoodPhotoOutcome.SubscriptionRequired => StatusCode(
                StatusCodes.Status402PaymentRequired,
                new ProblemDetails
                {
                    Title = result.Message
                        ?? "You've used the Free plan's food photo analysis allowance. More analyses need Premium."
                }),
            FoodPhotoOutcome.ProviderUnavailable or FoodPhotoOutcome.StorageUnavailable => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: result.Message ?? "Food photo analysis is temporarily unavailable."),
            _ => ValidationProblem(field ?? "photo", result.Message ?? "The request is not valid.")
        };

    private IActionResult ValidationProblem(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }

    private bool TryReadAccessToken(out string accessToken)
    {
        accessToken = string.Empty;
        var header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header)
            || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        accessToken = header["Bearer ".Length..].Trim();
        return accessToken.Length > 0;
    }
}
