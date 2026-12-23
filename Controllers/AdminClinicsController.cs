using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartNutrition.Admin;
using SmartNutrition.Auth;
using SmartNutrition.Data;

namespace SmartNutrition.Controllers;

/// <summary>
/// FR-077 Part 8A platform clinic directory (read-only): every clinic with its current manager, searchable by clinic
/// name, paged. Part 8B: POST creates a clinic (name and optional address only; shown as Unassigned). Part 8C: PUT
/// {clinicId}/manager makes an existing ClinicAdmin its manager. The caller is identified by the validated access token
/// alone and must have the stored role Admin (403 otherwise). No role is ever assigned or changed here.
/// </summary>
[ApiController]
[Route("api/admin/clinics")]
[Produces("application/json")]
[Authorize]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminClinicsController : ControllerBase
{
    private readonly AdminClinicDirectoryService _clinics;
    private readonly AdminClinicCreationService _creation;
    private readonly AdminClinicManagerAssignmentService _assignment;
    private readonly ILogger<AdminClinicsController> _logger;

    public AdminClinicsController(
        AdminClinicDirectoryService clinics,
        AdminClinicCreationService creation,
        AdminClinicManagerAssignmentService assignment,
        ILogger<AdminClinicsController> logger)
    {
        _clinics = clinics;
        _creation = creation;
        _assignment = assignment;
        _logger = logger;
    }

    /// <summary><c>search</c>: part of the clinic name, up to 100 characters. <c>pageSize</c>: 1 to 100 (25). Ordered by name, then ID.</summary>
    [HttpGet]
    [ProducesResponseType<AdminClinicListResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> List(
        [FromQuery] string? search,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!ApplicationRoleResolver.TryGetUserId(User, out var userId))
        {
            return Unauthorized();
        }

        try
        {
            return PlatformFeeResults.ToAction(
                this,
                await _clinics.ListAsync(userId, search, page, pageSize, cancellationToken));
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "The admin clinic list could not use the database: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, AdminClinicDirectoryService.Messages.Unavailable);
        }
    }

    /// <summary>FR-077 Part 8B. Body: <c>name</c> (2 to 160 characters) and optional <c>address</c> (up to 300); nothing else is accepted. 201 with the clinic.</summary>
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<AdminClinicCreated>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create([FromBody] AdminCreateClinicRequest? request, CancellationToken cancellationToken)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        try
        {
            var result = await _creation.CreateAsync(actor, request, cancellationToken);
            return result.Outcome == Clinics.ClinicManagementOutcome.Ok
                ? StatusCode(StatusCodes.Status201Created, result.Value)
                : PlatformFeeResults.ToAction(this, result);
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "A clinic could not be created: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, AdminClinicCreationService.Messages.Unavailable);
        }
    }

    /// <summary>FR-077 Part 8C. Body: <c>managerUserId</c> of an existing, active ClinicAdmin; nothing else is accepted. No role is changed.</summary>
    [HttpPut("{clinicId:guid}/manager")]
    [Consumes("application/json")]
    [ProducesResponseType<AdminClinicSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> AssignManager(Guid clinicId, [FromBody] AdminAssignClinicManagerRequest? request, CancellationToken cancellationToken)
    {
        if (!AdminActor.TryFrom(User, out var actor))
        {
            return Unauthorized();
        }

        try
        {
            return PlatformFeeResults.ToAction(this, await _assignment.AssignAsync(actor, clinicId, request, cancellationToken));
        }
        catch (UserDatabaseUnavailableException exception)
        {
            _logger.LogWarning(
                "A clinic manager could not be assigned: {Reason}",
                DatabaseMigrationRunner.DescribeFailure(exception.InnerException ?? exception));
            return PlatformFeeResults.Unavailable(this, AdminClinicManagerAssignmentService.Messages.Unavailable);
        }
    }
}
