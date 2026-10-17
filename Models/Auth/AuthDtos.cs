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
