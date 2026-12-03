using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Assistant;
using SmartNutrition.Auth;
using SmartNutrition.Data;
using SmartNutrition.Models.Assistant;

namespace SmartNutrition.Controllers;

// FR-023 / FR-058 / FR-059. JWT subject owns every conversation. No client plan flag.
[ApiController]
[Route("api/account/assistant")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AiAssistantController : ControllerBase
{
    private readonly AiAssistantService _assistant;
    private readonly ILogger<AiAssistantController> _logger;

    public AiAssistantController(AiAssistantService assistant, ILogger<AiAssistantController> logger)
    {
        _assistant = assistant;
        _logger = logger;
    }

    [HttpGet("access")]
    [ProducesResponseType<AssistantAccessResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> GetAccess(CancellationToken cancellationToken) =>
        RunAsync(userId => _assistant.GetAccessAsync(userId, cancellationToken));

    [HttpGet("conversations")]
    [ProducesResponseType<IReadOnlyList<AssistantConversationSummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken) =>
        RunAsync(userId => _assistant.ListConversationsAsync(userId, cancellationToken));

    [HttpPost("conversations")]
    [ProducesResponseType<AssistantConversationResponse>(StatusCodes.Status201Created)]
    public Task<IActionResult> Create(CancellationToken cancellationToken) =>
        RunAsync(userId => _assistant.CreateConversationAsync(userId, cancellationToken), created: true);

    [HttpGet("conversations/{conversationId:guid}")]
    [ProducesResponseType<AssistantConversationResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Get(Guid conversationId, CancellationToken cancellationToken) =>
        RunAsync(userId => _assistant.GetConversationAsync(userId, conversationId, cancellationToken));

    [HttpPost("messages")]
    [ProducesResponseType<AssistantAskResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Ask([FromBody] AskAssistantRequest request, CancellationToken cancellationToken) =>
        RunAsync(
            userId => _assistant.AskAsync(userId, request.ConversationId, request.Body, cancellationToken),
            field: "body");

    private async Task<IActionResult> RunAsync<T>(
        Func<Guid, Task<AssistantResult<T>>> action,
        bool created = false,
        string? field = null)
        where T : class
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        AssistantResult<T> result;
        try
        {
            result = await action(userId);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "Assistant request could not use the user database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "The AI nutrition assistant is temporarily unavailable.");
        }

        return result.Outcome switch
        {
            AssistantOutcome.Success when created => StatusCode(StatusCodes.Status201Created, result.Value),
            AssistantOutcome.Success => Ok(result.Value),
            AssistantOutcome.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: result.Message ?? "Not found."),
            AssistantOutcome.NotRegularUser => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "The AI nutrition assistant is for user accounts."),
            AssistantOutcome.SubscriptionRequired => StatusCode(
                StatusCodes.Status402PaymentRequired,
                new ProblemDetails
                {
                    Title = result.Message
                        ?? "You've used the Free plan's AI nutrition assistant allowance. More questions need Premium."
                }),
            AssistantOutcome.ProviderUnavailable => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: result.Message ?? "The AI nutrition assistant is temporarily unavailable."),
            _ => ValidationProblem(field ?? string.Empty, result.Message ?? "The request is not valid.")
        };
    }

    private IActionResult ValidationProblem(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }
}
