namespace SmartNutrition.Auth;

// Runtime configuration for Supabase access-token validation.
// Supply these values through environment variables or user secrets before starting the API.
// Do not put the signing key in appsettings.json or source control.
//
// Authentication:SupabaseJwt:Issuer
//     Supabase Auth issuer for this project. The access token iss claim must match exactly.
// Authentication:SupabaseJwt:Audience
//     Expected access-token audience. Confirm the project's value; it is often "authenticated".
// Authentication:SupabaseJwt:ClockSkewSeconds
//     Optional. Defaults to 60. Lifetime checks, including nbf and exp, use this skew.
// Authentication:SupabaseJwt:Signing:Method
//     Required. "Hmac" or "Jwks". There is no default signing method.
// Authentication:SupabaseJwt:Signing:Algorithms
//     Required JOSE names, for example "HS256" or "RS256". "none" is rejected.
//     Hmac accepts only HS256, HS384, and HS512.
//     Jwks accepts only RS256, RS384, RS512, ES256, ES384, ES512, PS256, PS384, and PS512.
// Authentication:SupabaseJwt:Signing:Key
//     Required when Method is Hmac. Shared secret from the project's JWT settings.
// Authentication:SupabaseJwt:Signing:JwksUri
//     Required when Method is Jwks. Absolute https URL of the project's JWKS document.
//     The document is fetched only when a bearer token is validated, not during startup.
public sealed class SupabaseJwtSettings
{
    public const string SectionName = "Authentication:SupabaseJwt";
    public const string HmacMethod = "Hmac";
    public const string JwksMethod = "Jwks";
    public const int DefaultClockSkewSeconds = 60;

    public required string Issuer { get; init; }
    public required string Audience { get; init; }
    public required TimeSpan ClockSkew { get; init; }
    public required string Method { get; init; }
    public required IReadOnlyCollection<string> Algorithms { get; init; }

    public static SupabaseJwtSettings FromConfiguration(IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);
        var issuer = section["Issuer"];
        var audience = section["Audience"];
        var method = section["Signing:Method"];
        var algorithms = section.GetSection("Signing:Algorithms").Get<string[]>() ?? [];

        if (string.IsNullOrWhiteSpace(issuer))
        {
            throw Missing(nameof(Issuer));
        }

        if (string.IsNullOrWhiteSpace(audience))
        {
            throw Missing(nameof(Audience));
        }

        if (string.IsNullOrWhiteSpace(method))
        {
            throw Missing("Signing:Method");
        }

        if (!string.Equals(method, HmacMethod, StringComparison.Ordinal)
            && !string.Equals(method, JwksMethod, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{SectionName}:Signing:Method must be {HmacMethod} or {JwksMethod}.");
        }

        if (algorithms.Length == 0 || algorithms.Any(string.IsNullOrWhiteSpace))
        {
            throw Missing("Signing:Algorithms");
        }

        if (algorithms.Any(algorithm => string.Equals(algorithm, "none", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"{SectionName}:Signing:Algorithms cannot include none.");
        }

        var clockSkewSeconds = DefaultClockSkewSeconds;
        var clockSkewText = section["ClockSkewSeconds"];
        if (!string.IsNullOrWhiteSpace(clockSkewText))
        {
            if (!int.TryParse(clockSkewText, out clockSkewSeconds) || clockSkewSeconds < 0)
            {
                throw new InvalidOperationException(
                    $"{SectionName}:ClockSkewSeconds must be a non-negative integer.");
            }
        }

        if (string.Equals(method, HmacMethod, StringComparison.Ordinal))
        {
            foreach (var algorithm in algorithms)
            {
                _ = HmacKeyBytes(algorithm);
            }
        }
        else
        {
            foreach (var algorithm in algorithms)
            {
                if (!JwksAlgorithms.Contains(algorithm))
                {
                    throw new InvalidOperationException(
                        $"{SectionName}:Signing:Algorithms contains '{algorithm}', which Jwks mode does not accept.");
                }
            }
        }

        return new SupabaseJwtSettings
        {
            Issuer = issuer,
            Audience = audience,
            ClockSkew = TimeSpan.FromSeconds(clockSkewSeconds),
            Method = method,
            Algorithms = algorithms
        };
    }

    public static int HmacKeyBytes(string algorithm) => algorithm switch
    {
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256 => 32,
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha384 => 48,
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha512 => 64,
        _ => throw new InvalidOperationException(
            $"{SectionName}:Signing:Algorithms contains '{algorithm}', which Hmac mode does not accept.")
    };

    public static readonly IReadOnlySet<string> JwksAlgorithms = new HashSet<string>(StringComparer.Ordinal)
    {
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha256,
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha384,
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha512,
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.EcdsaSha256,
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.EcdsaSha384,
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.EcdsaSha512,
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSsaPssSha256,
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSsaPssSha384,
        Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSsaPssSha512
    };

    private static InvalidOperationException Missing(string name) =>
        new($"{SectionName}:{name} is required before the API can validate access tokens.");
}
