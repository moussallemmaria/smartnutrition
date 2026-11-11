using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartNutrition.Auth;
using SmartNutrition.Models.Auth;

namespace SmartNutrition.Controllers;

// Sign-up and sign-in go through Supabase Auth. No password or profile is
// written to the SmartNutrition database here.
[ApiController]
[Route("api/auth")]
[Produces("application/json")]
[EnableRateLimiting(SupabaseAuthServiceExtensions.RateLimitPolicy)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AuthController : ControllerBase
{
    private readonly ISupabaseAuthService _auth;

    public AuthController(ISupabaseAuthService auth)
    {
        _auth = auth;
    }

    [HttpPost("signup")]
    [ProducesResponseType<SignUpResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<SignUpResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> SignUp([FromBody] SignUpRequest request, CancellationToken cancellationToken)
    {
        var result = await _auth.SignUpAsync(request, cancellationToken);

        if (result.Succeeded)
        {
            if (result.Session is null)
            {
                return StatusCode(StatusCodes.Status202Accepted, new SignUpResponse
                {
                    RequiresEmailConfirmation = true,
                    Message = "Check your email to confirm your account, then sign in."
                });
            }

            return StatusCode(StatusCodes.Status201Created, new SignUpResponse
            {
                RequiresEmailConfirmation = false,
                Message = "Account created.",
                Session = result.Session
            });
        }

        return result.Failure switch
        {
            SupabaseAuthFailure.DuplicateEmail => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "An account with this email already exists."),
            SupabaseAuthFailure.WeakPassword => FieldProblem(
                nameof(SignUpRequest.Password),
                "The password does not meet the security requirements."),
            SupabaseAuthFailure.InvalidEmail => FieldProblem(
                nameof(SignUpRequest.Email),
                "This email address cannot be used to sign up. Use a real email address you can receive mail at."),
            _ => CommonFailure(result.Failure, "Sign up could not be completed.")
        };
    }

    [HttpPost("signin")]
    [ProducesResponseType<AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> SignIn([FromBody] SignInRequest request, CancellationToken cancellationToken)
    {
        var result = await _auth.SignInAsync(request, cancellationToken);

        if (result.Succeeded && result.Session is not null)
        {
            return Ok(result.Session);
        }

        return result.Failure switch
        {
            SupabaseAuthFailure.InvalidCredentials => Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Invalid email or password."),
            SupabaseAuthFailure.EmailNotConfirmed => Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Confirm your email address before signing in."),
            _ => CommonFailure(result.Failure, "Sign in could not be completed.")
        };
    }

    private IActionResult FieldProblem(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }

    private IActionResult CommonFailure(SupabaseAuthFailure? failure, string rejectedTitle) => failure switch
    {
        SupabaseAuthFailure.RateLimited => Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too many attempts. Try again later."),
        SupabaseAuthFailure.NotConfigured or SupabaseAuthFailure.Unavailable or null => Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Sign-in could not reach Supabase Auth. Check that the project is running and that Authentication:SupabaseJwt:Issuer is correct."),
        _ => Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: rejectedTitle)
    };
}
