using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartNutrition.Auth;
using SmartNutrition.Models.Auth;

namespace SmartNutrition.Controllers;

// Sign-up, sign-in, OAuth code exchange, and identity inspection go through Supabase Auth.
// No password or profile is written to the SmartNutrition database here.
// Manual identity linking uses authenticated GET /user/identities/authorize — never silent merges.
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

    [HttpPost("refresh")]
    [ProducesResponseType<AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        var result = await _auth.RefreshAsync(request, cancellationToken);
        if (result.Succeeded && result.Session is not null)
        {
            return Ok(result.Session);
        }

        return result.Failure switch
        {
            SupabaseAuthFailure.InvalidCredentials => Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Session expired. Sign in again."),
            _ => CommonFailure(result.Failure, "The session could not be renewed.")
        };
    }

    [HttpPost("signout")]
    [ProducesResponseType<SignOutResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> SignOut([FromBody] SignOutRequest request, CancellationToken cancellationToken)
    {
        var outcome = await _auth.SignOutAsync(request, cancellationToken);
        // Always report remote revocation honestly. Clients clear local storage separately.
        return Ok(new SignOutResponse { RemoteRevoked = outcome.RemoteRevoked });
    }

    [HttpGet("oauth/readiness")]
    [AllowAnonymous]
    [ProducesResponseType<OAuthReadinessResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> OAuthReadiness(CancellationToken cancellationToken) =>
        Ok(await _auth.GetOAuthReadinessAsync(cancellationToken));

    [HttpPost("oauth/exchange")]
    [ProducesResponseType<AuthSessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ExchangeOAuth(
        [FromBody] OAuthExchangeRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _auth.ExchangeOAuthCodeAsync(request, cancellationToken);
        return MapOAuthSessionResult(result, "Provider sign-in could not be completed.");
    }

    [Authorize]
    [HttpPost("oauth/link/start")]
    [ProducesResponseType<OAuthAuthorizeUrlResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> StartLinkIdentity(
        [FromBody] OAuthLinkStartRequest request,
        CancellationToken cancellationToken)
    {
        var accessToken = ReadBearerToken();
        if (accessToken is null)
        {
            return Unauthorized();
        }

        var (response, failure) = await _auth.StartLinkIdentityAsync(accessToken, request, cancellationToken);
        if (response is not null)
        {
            return Ok(response);
        }

        return failure switch
        {
            SupabaseAuthFailure.IdentityElsewhere => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "That Google account is already linked to a different SmartNutrition user."),
            SupabaseAuthFailure.ManualLinkingDisabled => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Manual identity linking is not enabled for this Auth project yet."),
            SupabaseAuthFailure.ProviderUnavailable => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "That sign-in provider is not available in this environment."),
            SupabaseAuthFailure.InvalidRedirectUri => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "The OAuth redirect URI is not allowed."),
            SupabaseAuthFailure.InvalidCredentials => Unauthorized(),
            _ => CommonFailure(failure, "Identity linking could not be started.")
        };
    }

    [Authorize]
    [HttpGet("identities")]
    [ProducesResponseType<AuthIdentitiesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetIdentities(CancellationToken cancellationToken)
    {
        var accessToken = ReadBearerToken();
        if (accessToken is null)
        {
            return Unauthorized();
        }

        var (identities, failure) = await _auth.GetIdentitiesAsync(accessToken, cancellationToken);
        if (identities is not null)
        {
            return Ok(identities);
        }

        return failure switch
        {
            SupabaseAuthFailure.InvalidCredentials => Unauthorized(),
            _ => CommonFailure(failure, "Linked sign-in methods could not be loaded.")
        };
    }

    [Authorize]
    [HttpDelete("identities/{identityId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UnlinkIdentity(string identityId, CancellationToken cancellationToken)
    {
        var accessToken = ReadBearerToken();
        if (accessToken is null)
        {
            return Unauthorized();
        }

        var failure = await _auth.UnlinkIdentityAsync(accessToken, identityId, cancellationToken);
        if (failure is null)
        {
            return NoContent();
        }

        return failure switch
        {
            SupabaseAuthFailure.OnlyAuthMethod => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Keep at least one sign-in method on your account."),
            SupabaseAuthFailure.IdentityElsewhere => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "That sign-in method could not be changed."),
            SupabaseAuthFailure.InvalidCredentials => Unauthorized(),
            _ => CommonFailure(failure, "That sign-in method could not be unlinked.")
        };
    }

    private IActionResult MapOAuthSessionResult(SupabaseAuthResult result, string rejectedTitle)
    {
        if (result.Succeeded && result.Session is not null)
        {
            return Ok(result.Session);
        }

        return result.Failure switch
        {
            SupabaseAuthFailure.IdentityElsewhere or SupabaseAuthFailure.DuplicateEmail => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "That Google account is already linked to a different SmartNutrition user."),
            SupabaseAuthFailure.InvalidRedirectUri => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "The OAuth redirect URI is not allowed."),
            SupabaseAuthFailure.ProviderUnavailable => Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "That sign-in provider is not available in this environment."),
            SupabaseAuthFailure.InvalidCredentials => Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: rejectedTitle),
            _ => CommonFailure(result.Failure, rejectedTitle)
        };
    }

    private string? ReadBearerToken()
    {
        var header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header)
            || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = header["Bearer ".Length..].Trim();
        return string.IsNullOrEmpty(token) ? null : token;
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
