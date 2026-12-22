using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;
using SmartNutrition.Progress;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-080 Progress Photos (Regular Users). The owner is the token's user; no user id is ever read from the request.
/// GET lists the user's photos with short-lived signed URLs, POST (multipart field <c>photo</c>) saves one, DELETE
/// removes one. Another user's photo answers 404.
/// </summary>
[ApiController]
[Route("api/account/progress-photos")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ProgressPhotosController : ControllerBase
{
    private readonly ProgressPhotoService _photos;
    private readonly ILogger<ProgressPhotosController> _logger;

    public ProgressPhotosController(ProgressPhotoService photos, ILogger<ProgressPhotosController> logger)
    {
        _photos = photos;
        _logger = logger;
    }

    [HttpGet]
    [ProducesResponseType<ProgressPhotoList>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> List(CancellationToken cancellationToken) =>
        RunAsync((userId, token) => _photos.ListAsync(userId, token, cancellationToken), created: false);

    [HttpPost]
    [RequestSizeLimit(FoodPhotoValidation.MaxBytes + (256 * 1024))]
    [ProducesResponseType<ProgressPhotoItem>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Upload(IFormFile? photo, CancellationToken cancellationToken)
    {
        byte[] bytes = [];
        if (photo is not null && photo.Length > 0)
        {
            await using var buffer = new MemoryStream();
            await photo.CopyToAsync(buffer, cancellationToken);
            bytes = buffer.ToArray();
        }

        return await RunAsync(
            (userId, token) => _photos.UploadAsync(userId, token, photo?.ContentType, photo?.FileName, bytes, cancellationToken),
            created: true);
    }

    [HttpDelete("{photoId:guid}")]
    [ProducesResponseType<ProgressPhotoDeleted>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Delete(Guid photoId, CancellationToken cancellationToken) =>
        RunAsync((userId, token) => _photos.DeleteAsync(userId, token, photoId, cancellationToken), created: false);

    private async Task<IActionResult> RunAsync<T>(Func<Guid, string, Task<ProgressPhotoResult<T>>> action, bool created)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId) || !TryReadAccessToken(out var token))
        {
            return Unauthorized();
        }

        try
        {
            var result = await action(userId, token);
            return result.Outcome switch
            {
                ProgressPhotoOutcome.Success => created ? StatusCode(StatusCodes.Status201Created, result.Value) : Ok(result.Value),
                ProgressPhotoOutcome.InvalidPhoto => BadRequest(new ValidationProblemDetails(
                    new Dictionary<string, string[]> { ["photo"] = [result.Message ?? ProgressPhotoService.Messages.UnsupportedType] })
                {
                    Title = "The photo is not valid.",
                }),
                ProgressPhotoOutcome.UnsupportedRole => Problem(statusCode: StatusCodes.Status403Forbidden, title: result.Message),
                ProgressPhotoOutcome.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: result.Message),
                ProgressPhotoOutcome.LimitReached => Problem(statusCode: StatusCodes.Status409Conflict, title: result.Message),
                _ => Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: result.Message),
            };
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Progress photos could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Progress photos are temporarily unavailable.");
        }
    }

    private bool TryReadAccessToken(out string accessToken)
    {
        accessToken = string.Empty;
        var header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        accessToken = header["Bearer ".Length..].Trim();
        return accessToken.Length > 0;
    }
}
