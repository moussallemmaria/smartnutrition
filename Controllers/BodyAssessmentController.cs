using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Assessments;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Account;

namespace SmartNutrition.Controllers;

// FR-006. User id and Storage JWT come from the authenticated request only.
[ApiController]
[Route("api/account/body-assessments")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class BodyAssessmentController : ControllerBase
{
    private readonly BodyAssessmentService _assessments;
    private readonly ILogger<BodyAssessmentController> _logger;

    public BodyAssessmentController(BodyAssessmentService assessments, ILogger<BodyAssessmentController> logger)
    {
        _assessments = assessments;
        _logger = logger;
    }

    [HttpPost]
    [ProducesResponseType<BodyAssessmentResponse>(StatusCodes.Status201Created)]
    public Task<IActionResult> Create(CancellationToken cancellationToken) =>
        RunAsync(userId => _assessments.CreateAsync(userId, cancellationToken), created: true);

    [HttpGet("latest")]
    [ProducesResponseType<BodyAssessmentResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Latest(CancellationToken cancellationToken) =>
        RunWithTokenAsync((userId, token) => _assessments.GetLatestAsync(userId, token, cancellationToken));

    // FR-008. Completed assessment summaries for Comparison. No photographs or Storage URLs.
    [HttpGet]
    [ProducesResponseType<BodyAssessmentComparisonListResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> ListComparable(CancellationToken cancellationToken) =>
        RunAsync(userId => _assessments.ListComparableAsync(userId, cancellationToken));

    [HttpGet("comparison")]
    [ProducesResponseType<BodyAssessmentComparisonResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Compare(
        [FromQuery] Guid earlierId,
        [FromQuery] Guid newerId,
        CancellationToken cancellationToken) =>
        RunAsync(userId => _assessments.CompareAsync(userId, earlierId, newerId, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<BodyAssessmentResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        RunWithTokenAsync((userId, token) => _assessments.GetAsync(userId, token, id, cancellationToken));

    [HttpPost("{id:guid}/photos")]
    [ProducesResponseType<BodyAssessmentPhotoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<BodyAssessmentPhotoResponse>(StatusCodes.Status202Accepted)]
    [RequestSizeLimit(BodyPhotoValidation.MaxBytes + 1024)]
    public async Task<IActionResult> UploadPhoto(Guid id, CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        if (!TryReadAccessToken(out var accessToken))
        {
            return Unauthorized();
        }

        var view = Request.Form["view"].ToString();
        var file = Request.Form.Files.GetFile("file");
        if (file is null || file.Length == 0)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Choose an image file to upload.");
        }

        await using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();

        try
        {
            var result = await _assessments.UploadPhotoAsync(
                userId,
                accessToken,
                id,
                view,
                file.ContentType,
                file.FileName,
                bytes,
                cancellationToken);
            return Map(result);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            return Unavailable(exception);
        }
    }

    [HttpDelete("{id:guid}/photos/{view}")]
    [ProducesResponseType<BodyAssessmentPhotoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<BodyAssessmentPhotoResponse>(StatusCodes.Status202Accepted)]
    public Task<IActionResult> RemovePhoto(Guid id, string view, CancellationToken cancellationToken) =>
        RunWithTokenAsync((userId, token) => _assessments.RemovePhotoAsync(userId, token, id, view, cancellationToken));

    [HttpPost("{id:guid}/photo-cleanups/{cleanupId:guid}/retry")]
    [ProducesResponseType<BodyAssessmentPhotoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<BodyAssessmentPhotoResponse>(StatusCodes.Status202Accepted)]
    public Task<IActionResult> RetryPhotoCleanup(Guid id, Guid cleanupId, CancellationToken cancellationToken) =>
        RunWithTokenAsync((userId, token) =>
            _assessments.RetryPhotoCleanupAsync(userId, token, id, cleanupId, cancellationToken));

    // FR-006. Tells the app whether analysis sends photos to an external AI provider.
    [HttpGet("provider")]
    [ProducesResponseType<BodyAssessmentProviderResponse>(StatusCodes.Status200OK)]
    public IActionResult Provider() =>
        ApplicationRoleResolver.TryGetUserId(User, out _) ? Ok(_assessments.DescribeProvider()) : Unauthorized();

    // FR-006. A real provider needs { "externalAiConsent": true, "consentVersion": "<current>" } in this request;
    // without both, the photos are not read or sent (409). The simulated fallback ignores the body.
    [HttpPost("{id:guid}/analyze")]
    [ProducesResponseType<BodyAssessmentAnalyzeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> Analyze(
        Guid id,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] BodyAssessmentAnalyzeRequest? request,
        CancellationToken cancellationToken) =>
        RunWithTokenAsync((userId, token) =>
            _assessments.AnalyzeAsync(
                userId,
                id,
                cancellationToken,
                accessToken: token,
                externalAiConsent: request?.ExternalAiConsent == true,
                consentVersion: request?.ConsentVersion));

    // FR-007 / BR-024. Save or delete body assessment photographs after the assessment.
    [HttpPut("{id:guid}/photo-retention")]
    [ProducesResponseType<BodyAssessmentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<BodyAssessmentResponse>(StatusCodes.Status202Accepted)]
    public Task<IActionResult> SetPhotoRetention(
        Guid id,
        [FromBody] BodyAssessmentPhotoRetentionRequest request,
        CancellationToken cancellationToken) =>
        RunWithTokenAsync((userId, token) =>
            _assessments.SetPhotoRetentionAsync(userId, token, id, request.RetainPhotos, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(
        Func<Guid, Task<BodyAssessmentResult<T>>> action,
        bool created = false)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await action(userId);
            return Map(result, created);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            return Unavailable(exception);
        }
    }

    private async Task<IActionResult> RunWithTokenAsync<T>(
        Func<Guid, string, Task<BodyAssessmentResult<T>>> action,
        bool created = false)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        if (!TryReadAccessToken(out var accessToken))
        {
            return Unauthorized();
        }

        try
        {
            var result = await action(userId, accessToken);
            return Map(result, created);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            return Unavailable(exception);
        }
    }

    private IActionResult Map<T>(BodyAssessmentResult<T> result, bool created = false) =>
        result.Outcome switch
        {
            BodyAssessmentOutcome.Success when created => StatusCode(StatusCodes.Status201Created, result.Value),
            BodyAssessmentOutcome.Success => Ok(result.Value),
            BodyAssessmentOutcome.StorageCleanupPending => Accepted(result.Value),
            BodyAssessmentOutcome.AccountMissing => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Save your profile before starting an AI assessment."),
            BodyAssessmentOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "That body assessment was not found."),
            BodyAssessmentOutcome.InvalidPhoto => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: InvalidPhotoTitle(result.InvalidReason)),
            BodyAssessmentOutcome.NoPhotosForAnalyze => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Upload at least one Front, Side, or Back photo before running the demonstration."),
            BodyAssessmentOutcome.RetentionDecisionNotReady => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Run the body assessment demonstration before choosing to save or delete photographs."),
            BodyAssessmentOutcome.ComparisonNotReady => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Comparison needs two completed body assessments with saved results."),
            BodyAssessmentOutcome.ComparisonInvalidPair => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Choose two different assessments to compare."),
            BodyAssessmentOutcome.ExternalAiConsentRequired => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.Message ?? "Consent is required before photos are sent to the AI provider."),
            BodyAssessmentOutcome.AnalysisNotUsable => Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: result.Message ?? "The photos could not be assessed. No estimate was saved."),
            BodyAssessmentOutcome.AnalysisUnavailable => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: result.Message ?? "The AI body assessment is unavailable right now. No estimate was saved."),
            BodyAssessmentOutcome.PhotosChangedDuringAnalysis => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: result.Message ?? "Your photos changed while the assessment was running. Run it again."),
            BodyAssessmentOutcome.StorageUnavailable => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Photo storage is unavailable. Try again when Supabase Storage is reachable."),
            BodyAssessmentOutcome.DatabaseFailed => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The photo could not be updated. Your previous photo was left unchanged when possible."),
            _ => Problem(statusCode: StatusCodes.Status400BadRequest, title: "The body assessment request could not be completed.")
        };

    private static string InvalidPhotoTitle(BodyPhotoInvalidReason? reason) => reason switch
    {
        BodyPhotoInvalidReason.InvalidView => "Choose Front, Side, or Back for the photo view.",
        BodyPhotoInvalidReason.EmptyFile => "The image file is empty.",
        BodyPhotoInvalidReason.TooLarge => "The image must be 5 MB or smaller.",
        BodyPhotoInvalidReason.UnsupportedType => "Use a JPEG, PNG, or WebP image.",
        BodyPhotoInvalidReason.ContentMismatch => "The file content does not match a JPEG, PNG, or WebP image.",
        _ => "The image could not be accepted."
    };

    private IActionResult Unavailable(UserDatabaseUnavailableException exception)
    {
        _logger.LogWarning(
            "Body assessment could not use the user database: {Reason}",
            DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
        return Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Body assessment is temporarily unavailable.");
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
