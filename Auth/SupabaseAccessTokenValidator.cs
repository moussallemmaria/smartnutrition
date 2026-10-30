using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

namespace SmartNutrition.Auth;

public enum SupabaseAccessTokenFailure
{
    Missing,
    Expired,
    NotYetValid,
    WrongIssuer,
    WrongAudience,
    InvalidSignature,
    Unsigned,
    UnexpectedAlgorithm,
    ServiceRole,
    SubjectNotUuid,
    Rejected
}

public sealed class SupabaseAccessTokenValidationResult
{
    private SupabaseAccessTokenValidationResult(
        ClaimsPrincipal? principal,
        Guid? userId,
        SupabaseAccessTokenFailure? failure)
    {
        Principal = principal;
        UserId = userId;
        Failure = failure;
    }

    public bool Succeeded => Failure is null;
    public ClaimsPrincipal? Principal { get; }
    public Guid? UserId { get; }
    public SupabaseAccessTokenFailure? Failure { get; }

    public static SupabaseAccessTokenValidationResult Success(ClaimsPrincipal principal, Guid userId) =>
        new(principal, userId, null);

    public static SupabaseAccessTokenValidationResult Fail(SupabaseAccessTokenFailure failure) =>
        new(null, null, failure);
}

public static class SupabaseAccessTokenValidator
{
    public const string UnusedRoleClaimType = "smartnutrition-unused-role";
    public const string AuthenticationType = "SupabaseJwt";
    public const string EmailClaimType = "email";

    public static TokenValidationParameters CreateParameters(
        SupabaseJwtSettings settings,
        SecurityKey? signingKey)
    {
        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = settings.Issuer,
            ValidateAudience = true,
            ValidAudience = settings.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            ClockSkew = settings.ClockSkew,
            NameClaimType = "sub",
            RoleClaimType = UnusedRoleClaimType,
            AlgorithmValidator = (algorithm, _, _, _) =>
                settings.Algorithms.Contains(algorithm, StringComparer.Ordinal)
        };

        if (signingKey is not null)
        {
            parameters.IssuerSigningKey = signingKey;
        }

        return parameters;
    }

    public static SupabaseAccessTokenValidationResult Validate(
        string? token,
        SupabaseJwtSettings settings,
        SecurityKey? signingKey)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.Missing);
        }

        var handler = new JwtSecurityTokenHandler
        {
            MapInboundClaims = false
        };

        JwtSecurityToken jwt;
        try
        {
            jwt = handler.ReadJwtToken(token);
        }
        catch (ArgumentException)
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.Rejected);
        }

        if (string.Equals(jwt.Header.Alg, "none", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(jwt.RawSignature))
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.Unsigned);
        }

        if (!settings.Algorithms.Contains(jwt.Header.Alg, StringComparer.Ordinal))
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.UnexpectedAlgorithm);
        }

        ClaimsPrincipal validated;
        try
        {
            validated = handler.ValidateToken(token, CreateParameters(settings, signingKey), out _);
        }
        catch (SecurityTokenExpiredException)
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.Expired);
        }
        catch (SecurityTokenNotYetValidException)
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.NotYetValid);
        }
        catch (SecurityTokenInvalidIssuerException)
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.WrongIssuer);
        }
        catch (SecurityTokenInvalidAudienceException)
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.WrongAudience);
        }
        catch (SecurityTokenInvalidSignatureException)
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.InvalidSignature);
        }
        catch (SecurityTokenException)
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.Rejected);
        }

        return ApplyIdentityRules(validated);
    }

    // JwtBearer has already checked the signature, issuer, audience, and lifetime.
    // These rules reject service-role tokens and keep only the subject identifier
    // and the verified account email. Role claims from the token are never kept.
    public static SupabaseAccessTokenValidationResult ApplyIdentityRules(ClaimsPrincipal? validated)
    {
        if (validated is null)
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.Rejected);
        }

        if (IsServiceRole(validated))
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.ServiceRole);
        }

        var subject = validated.FindFirst("sub")?.Value;
        if (!Guid.TryParse(subject, out var userId))
        {
            return SupabaseAccessTokenValidationResult.Fail(SupabaseAccessTokenFailure.SubjectNotUuid);
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString("D")),
            new("sub", userId.ToString("D"))
        };
        var email = validated.FindFirst(EmailClaimType)?.Value;
        if (!string.IsNullOrWhiteSpace(email) && email.Length <= 254)
        {
            claims.Add(new Claim(EmailClaimType, email));
        }

        var identity = new ClaimsIdentity(
            claims,
            AuthenticationType,
            ClaimTypes.NameIdentifier,
            UnusedRoleClaimType);
        var principal = new ClaimsPrincipal(identity);
        return SupabaseAccessTokenValidationResult.Success(principal, userId);
    }

    public static bool IsServiceRole(ClaimsPrincipal principal)
    {
        foreach (var claim in principal.Claims)
        {
            var isRoleClaim = string.Equals(claim.Type, "role", StringComparison.Ordinal)
                || string.Equals(claim.Type, ClaimTypes.Role, StringComparison.Ordinal)
                || string.Equals(claim.Type, "service_role", StringComparison.Ordinal);
            if (isRoleClaim && string.Equals(claim.Value, "service_role", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
