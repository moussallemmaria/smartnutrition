using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace SmartNutrition.Auth;

public static class SupabaseJwtAuthenticationExtensions
{
    public static void AddSupabaseJwtAuthentication(this WebApplicationBuilder builder)
    {
        var settings = SupabaseJwtSettings.FromConfiguration(builder.Configuration);
        var parameters = SupabaseAccessTokenValidator.CreateParameters(settings, signingKey: null);

        if (string.Equals(settings.Method, SupabaseJwtSettings.HmacMethod, StringComparison.Ordinal))
        {
            parameters.IssuerSigningKey = CreateHmacKey(builder.Configuration, settings);
        }
        else
        {
            var jwksUri = RequireJwksUri(builder.Configuration);
            var provider = new SupabaseJwksKeyProvider(jwksUri);
            parameters.IssuerSigningKeyResolver = (_, _, _, _) => provider.ResolveCurrentKeys();
        }

        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(jwt =>
            {
                jwt.MapInboundClaims = false;
                jwt.RequireHttpsMetadata = true;
                jwt.TokenValidationParameters = parameters;
                jwt.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        var result = SupabaseAccessTokenValidator.ApplyIdentityRules(context.Principal);
                        if (!result.Succeeded || result.Principal is null)
                        {
                            context.Fail("The access token was rejected.");
                            return Task.CompletedTask;
                        }

                        context.Principal = result.Principal;
                        return Task.CompletedTask;
                    }
                };
            });
    }

    private static SymmetricSecurityKey CreateHmacKey(
        IConfiguration configuration,
        SupabaseJwtSettings settings)
    {
        var key = configuration[$"{SupabaseJwtSettings.SectionName}:Signing:Key"];
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException(
                $"{SupabaseJwtSettings.SectionName}:Signing:Key is required when Signing:Method is Hmac.");
        }

        var keyBytes = Encoding.UTF8.GetBytes(key);
        var minimumBytes = settings.Algorithms.Max(SupabaseJwtSettings.HmacKeyBytes);
        if (keyBytes.Length < minimumBytes)
        {
            throw new InvalidOperationException(
                $"{SupabaseJwtSettings.SectionName}:Signing:Key is shorter than the configured HMAC algorithm requires.");
        }

        return new SymmetricSecurityKey(keyBytes);
    }

    private static string RequireJwksUri(IConfiguration configuration)
    {
        var jwksUri = configuration[$"{SupabaseJwtSettings.SectionName}:Signing:JwksUri"];
        if (string.IsNullOrWhiteSpace(jwksUri)
            || !Uri.TryCreate(jwksUri, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                $"{SupabaseJwtSettings.SectionName}:Signing:JwksUri must be an absolute https URL when Signing:Method is Jwks.");
        }

        return uri.AbsoluteUri;
    }
}
