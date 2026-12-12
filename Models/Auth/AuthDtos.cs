using System.ComponentModel.DataAnnotations;

namespace SmartNutrition.Models.Auth;

public sealed class SignUpRequest
{
    [Required]
    [StringLength(120, MinimumLength = 2)]
    public string FullName { get; init; } = string.Empty;

    [Required]
    [StringLength(254)]
    [EmailAddress]
    [RegularExpression(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", ErrorMessage = "The Email field is not a valid e-mail address.")]
    public string Email { get; init; } = string.Empty;

    // Supabase Auth hashes passwords with bcrypt, which reads at most 72 bytes.
    [Required]
    [StringLength(72, MinimumLength = 8)]
    [DataType(DataType.Password)]
    public string Password { get; init; } = string.Empty;

    [Required]
    [Compare(nameof(Password), ErrorMessage = "The password and confirmation password do not match.")]
    [DataType(DataType.Password)]
    public string ConfirmPassword { get; init; } = string.Empty;

    /// <summary>
    /// Optional. The Supabase project URL the app was built for (EXPO_PUBLIC_SUPABASE_URL). When sent
    /// and it names a different project than the API's, the request is refused before Supabase is called.
    /// </summary>
    [StringLength(200)]
    public string? SupabaseProjectUrl { get; init; }
}

public sealed class SignInRequest
{
    [Required]
    [StringLength(254)]
    [EmailAddress]
    public string Email { get; init; } = string.Empty;

    [Required]
    [StringLength(72)]
    [DataType(DataType.Password)]
    public string Password { get; init; } = string.Empty;

    /// <summary>
    /// Optional. The Supabase project URL the app was built for (EXPO_PUBLIC_SUPABASE_URL). When sent
    /// and it names a different project than the API's, the request is refused before Supabase is called.
    /// </summary>
    [StringLength(200)]
    public string? SupabaseProjectUrl { get; init; }
}

public sealed class AuthUserResponse
{
    public required Guid Id { get; init; }
    public string? Email { get; init; }
    public string? FullName { get; init; }
}

public sealed class AuthSessionResponse
{
    public required string AccessToken { get; init; }
    public required string TokenType { get; init; }
    public required int ExpiresIn { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public required string RefreshToken { get; init; }
    public required AuthUserResponse User { get; init; }
}

public sealed class SignUpResponse
{
    public required bool RequiresEmailConfirmation { get; init; }
    public required string Message { get; init; }
    public AuthSessionResponse? Session { get; init; }
}

public sealed class RefreshTokenRequest
{
    [Required]
    [StringLength(2048, MinimumLength = 8)]
    public string RefreshToken { get; init; } = string.Empty;
}

public sealed class SignOutRequest
{
    /// <summary>Required for authenticated Supabase logout (Bearer).</summary>
    [Required]
    [StringLength(8192, MinimumLength = 16)]
    public string AccessToken { get; init; } = string.Empty;

    [StringLength(2048, MinimumLength = 8)]
    public string? RefreshToken { get; init; }

    /// <summary>Supabase logout scope: local (default), global, or others.</summary>
    [RegularExpression("^(local|global|others)$", ErrorMessage = "Scope must be local, global, or others.")]
    public string Scope { get; init; } = "local";
}

public sealed class SignOutResponse
{
    public required bool RemoteRevoked { get; init; }
}

public sealed class OAuthExchangeRequest
{
    [Required]
    [StringLength(2048, MinimumLength = 8)]
    public string Code { get; init; } = string.Empty;

    [Required]
    [StringLength(128, MinimumLength = 43)]
    [RegularExpression(@"^[A-Za-z0-9\-._~]+$", ErrorMessage = "The code verifier is invalid.")]
    public string CodeVerifier { get; init; } = string.Empty;

    [Required]
    [StringLength(512, MinimumLength = 8)]
    public string RedirectUri { get; init; } = string.Empty;
}

/// <summary>
/// Starts authenticated manual identity linking via Supabase
/// GET /user/identities/authorize (Bearer + PKCE).
/// </summary>
public sealed class OAuthLinkStartRequest
{
    [Required]
    [RegularExpression("^(google)$", ErrorMessage = "Provider must be google.")]
    public string Provider { get; init; } = string.Empty;

    [Required]
    [StringLength(128, MinimumLength = 43)]
    [RegularExpression(@"^[A-Za-z0-9\-._~]+$", ErrorMessage = "The code challenge is invalid.")]
    public string CodeChallenge { get; init; } = string.Empty;

    [Required]
    [RegularExpression("^(S256|s256)$", ErrorMessage = "Only S256 is supported.")]
    public string CodeChallengeMethod { get; init; } = "S256";

    [Required]
    [StringLength(512, MinimumLength = 8)]
    public string RedirectUri { get; init; } = string.Empty;
}

public sealed class OAuthAuthorizeUrlResponse
{
    public required string AuthorizeUrl { get; init; }
    public required string Provider { get; init; }
    public required string RedirectUri { get; init; }
}

public sealed class OAuthProviderReadinessItem
{
    public required bool SignInAvailable { get; init; }
    public required bool LinkAvailable { get; init; }
    /// <summary>Live provider status from the Auth project; null when it could not be read.</summary>
    public bool? ProviderEnabled { get; init; }
    /// <summary>One of <see cref="OAuthUnavailableReasons"/> when sign-in is unavailable; otherwise null.</summary>
    public string? UnavailableReason { get; init; }
}

public static class OAuthUnavailableReasons
{
    public const string AuthNotConfigured = "auth_not_configured";
    public const string DisabledByConfig = "disabled_by_config";
    public const string ProviderDisabled = "provider_disabled";
    public const string ProviderStatusUnknown = "provider_status_unknown";
}

public sealed class OAuthReadinessResponse
{
    /// <summary>True when Manual Linking (beta) is certified enabled on the Auth project.</summary>
    public required bool ManualLinkingPolicyReady { get; init; }
    public required bool ManualLinkingEnabled { get; init; }
    /// <summary>
    /// Always false: Supabase does not offer a setting to disable same-email automatic linking.
    /// </summary>
    public bool AutomaticSameEmailLinkingCanBeDisabled => false;
    public required string AllowedRedirectUri { get; init; }
    /// <summary>
    /// Public Supabase project URL derived from JWT issuer (https://&lt;ref&gt;.supabase.co).
    /// Clients use this when Expo env is missing EXPO_PUBLIC_SUPABASE_URL so Google buttons
    /// can still appear once the Auth project reports Google enabled.
    /// </summary>
    public string? SupabaseProjectUrl { get; init; }
    public required OAuthProviderReadinessItem Google { get; init; }
}

public sealed class AuthIdentityResponse
{
    public required string Id { get; init; }
    public required string Provider { get; init; }
    public string? Email { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
}

public sealed class AuthIdentitiesResponse
{
    public required Guid UserId { get; init; }
    public string? Email { get; init; }
    public required IReadOnlyList<AuthIdentityResponse> Identities { get; init; }
}
