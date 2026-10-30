using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using SmartNutrition.Auth;
using Xunit;

namespace SmartNutrition.Tests;

public class SupabaseAccessTokenValidatorTests
{
    // Deliberately fake HMAC material. This is not a Supabase credential.
    private const string TestKey = "test-only-smartnutrition-jwt-signing-material-not-real!!";
    private const string Issuer = "https://project.example/auth/v1";
    private const string Audience = "authenticated";
    private static readonly Guid UserId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");

    private static SupabaseJwtSettings Settings(params string[] algorithms) => new()
    {
        Issuer = Issuer,
        Audience = Audience,
        ClockSkew = TimeSpan.FromSeconds(SupabaseJwtSettings.DefaultClockSkewSeconds),
        Method = SupabaseJwtSettings.HmacMethod,
        Algorithms = algorithms
    };

    private static SymmetricSecurityKey Key(string material = TestKey) =>
        new(Encoding.UTF8.GetBytes(material));

    [Fact]
    public void Missing_token_is_rejected()
    {
        var missing = SupabaseAccessTokenValidator.Validate(null, Settings("HS256"), Key());
        var blank = SupabaseAccessTokenValidator.Validate("  ", Settings("HS256"), Key());

        Assert.Equal(SupabaseAccessTokenFailure.Missing, missing.Failure);
        Assert.Equal(SupabaseAccessTokenFailure.Missing, blank.Failure);
    }

    [Fact]
    public void Expired_token_is_rejected()
    {
        var token = WriteToken(expires: DateTime.UtcNow.AddHours(-2), notBefore: DateTime.UtcNow.AddHours(-3));

        var result = SupabaseAccessTokenValidator.Validate(token, Settings("HS256"), Key());

        Assert.Equal(SupabaseAccessTokenFailure.Expired, result.Failure);
    }

    [Fact]
    public void Not_before_in_the_future_is_rejected()
    {
        var token = WriteToken(expires: DateTime.UtcNow.AddHours(2), notBefore: DateTime.UtcNow.AddHours(1));

        var result = SupabaseAccessTokenValidator.Validate(token, Settings("HS256"), Key());

        Assert.Equal(SupabaseAccessTokenFailure.NotYetValid, result.Failure);
    }

    [Fact]
    public void Wrong_issuer_is_rejected()
    {
        var token = WriteToken(issuer: "https://wrong.example/auth/v1");

        var result = SupabaseAccessTokenValidator.Validate(token, Settings("HS256"), Key());

        Assert.Equal(SupabaseAccessTokenFailure.WrongIssuer, result.Failure);
    }

    [Fact]
    public void Wrong_audience_is_rejected()
    {
        var token = WriteToken(audience: "public");

        var result = SupabaseAccessTokenValidator.Validate(token, Settings("HS256"), Key());

        Assert.Equal(SupabaseAccessTokenFailure.WrongAudience, result.Failure);
    }

    [Fact]
    public void Unsigned_token_is_rejected()
    {
        var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");
        var payload = Base64UrlEncoder.Encode(
            $$"""{"sub":"{{UserId}}","iss":"{{Issuer}}","aud":"{{Audience}}","exp":9999999999}""");
        var token = $"{header}.{payload}.";

        var result = SupabaseAccessTokenValidator.Validate(token, Settings("HS256"), Key());

        Assert.Equal(SupabaseAccessTokenFailure.Unsigned, result.Failure);
    }

    [Fact]
    public void Unexpected_algorithm_is_rejected()
    {
        var token = WriteToken(algorithm: SecurityAlgorithms.HmacSha384);

        var result = SupabaseAccessTokenValidator.Validate(token, Settings("HS256"), Key());

        Assert.Equal(SupabaseAccessTokenFailure.UnexpectedAlgorithm, result.Failure);
    }

    [Fact]
    public void Service_role_token_is_rejected()
    {
        var token = WriteToken(role: "service_role");

        var result = SupabaseAccessTokenValidator.Validate(token, Settings("HS256"), Key());

        Assert.Equal(SupabaseAccessTokenFailure.ServiceRole, result.Failure);
        Assert.Null(result.Principal);
    }

    [Fact]
    public void Valid_token_maps_subject_and_does_not_trust_role_claim()
    {
        var token = WriteToken(role: "Admin");

        var result = SupabaseAccessTokenValidator.Validate(token, Settings("HS256"), Key());

        Assert.True(result.Succeeded);
        Assert.Equal(UserId, result.UserId);
        Assert.Equal(UserId.ToString("D"), result.Principal!.FindFirst(ClaimTypes.NameIdentifier)!.Value);
        Assert.Empty(result.Principal.FindAll(SupabaseAccessTokenValidator.UnusedRoleClaimType));
        Assert.Empty(result.Principal.FindAll("role"));
        Assert.Empty(result.Principal.FindAll(ClaimTypes.Role));
    }

    [Fact]
    public void Verified_email_is_kept_for_account_creation()
    {
        var token = WriteToken(email: "sarah@example.com");

        var result = SupabaseAccessTokenValidator.Validate(token, Settings("HS256"), Key());

        Assert.True(result.Succeeded);
        Assert.Equal(
            "sarah@example.com",
            result.Principal!.FindFirst(SupabaseAccessTokenValidator.EmailClaimType)!.Value);
        Assert.Equal(3, result.Principal.Claims.Count());
    }

    [Fact]
    public void Non_uuid_subject_is_rejected()
    {
        var token = WriteToken(subject: "not-a-uuid");

        var result = SupabaseAccessTokenValidator.Validate(token, Settings("HS256"), Key());

        Assert.Equal(SupabaseAccessTokenFailure.SubjectNotUuid, result.Failure);
    }

    [Fact]
    public void Parameters_require_issuer_audience_lifetime_and_signature()
    {
        var parameters = SupabaseAccessTokenValidator.CreateParameters(Settings("HS256"), Key());

        Assert.True(parameters.ValidateIssuer);
        Assert.True(parameters.ValidateAudience);
        Assert.True(parameters.ValidateLifetime);
        Assert.True(parameters.RequireExpirationTime);
        Assert.True(parameters.RequireSignedTokens);
        Assert.True(parameters.ValidateIssuerSigningKey);
        Assert.Equal(TimeSpan.FromSeconds(60), parameters.ClockSkew);
    }

    private static string WriteToken(
        string? issuer = null,
        string? audience = null,
        string? subject = null,
        string? role = "authenticated",
        string algorithm = SecurityAlgorithms.HmacSha256,
        DateTime? notBefore = null,
        DateTime? expires = null,
        string? email = null)
    {
        var handler = new JwtSecurityTokenHandler();
        var claims = new List<Claim>
        {
            new("sub", subject ?? UserId.ToString("D")),
            new("role", role!)
        };
        if (email is not null)
        {
            claims.Add(new Claim("email", email));
        }

        var token = new JwtSecurityToken(
            issuer: issuer ?? Issuer,
            audience: audience ?? Audience,
            claims: claims,
            notBefore: notBefore ?? DateTime.UtcNow.AddMinutes(-1),
            expires: expires ?? DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(Key(), algorithm));
        return handler.WriteToken(token);
    }
}
