using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SmartNutrition.Models.Auth;

namespace SmartNutrition.Auth;

public enum SupabaseAuthFailure
{
    NotConfigured,
    Unavailable,
    RateLimited,
    InvalidCredentials,
    EmailNotConfirmed,
    DuplicateEmail,
    WeakPassword,
    InvalidEmail,
    Rejected
}

public sealed class SupabaseAuthResult
{
    private SupabaseAuthResult(AuthSessionResponse? session, SupabaseAuthFailure? failure)
    {
        Session = session;
        Failure = failure;
    }

    public bool Succeeded => Failure is null;

    // Null after a successful sign-up when Supabase requires email confirmation.
    public AuthSessionResponse? Session { get; }
    public SupabaseAuthFailure? Failure { get; }

    public static SupabaseAuthResult Success(AuthSessionResponse? session) => new(session, null);
    public static SupabaseAuthResult Fail(SupabaseAuthFailure failure) => new(null, failure);
}

public interface ISupabaseAuthService
{
    Task<SupabaseAuthResult> SignUpAsync(SignUpRequest request, CancellationToken cancellationToken);
    Task<SupabaseAuthResult> SignInAsync(SignInRequest request, CancellationToken cancellationToken);
}

// Supabase Auth owns credentials. Passwords are forwarded once over HTTPS and are
// never stored, logged, or written to the SmartNutrition database.
public sealed class SupabaseAuthService : ISupabaseAuthService
{
    private readonly HttpClient _http;
    private readonly SupabaseAuthSettings? _settings;
    private readonly ILogger<SupabaseAuthService> _logger;

    public SupabaseAuthService(
        HttpClient http,
        ILogger<SupabaseAuthService> logger,
        SupabaseAuthSettings? settings = null)
    {
        _http = http;
        _settings = settings;
        _logger = logger;
    }

    public async Task<SupabaseAuthResult> SignUpAsync(SignUpRequest request, CancellationToken cancellationToken)
    {
        var body = new
        {
            email = request.Email.Trim(),
            password = request.Password,
            data = new { full_name = request.FullName.Trim() }
        };

        return await SendAsync("signup", body, isSignUp: true, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SupabaseAuthResult> SignInAsync(SignInRequest request, CancellationToken cancellationToken)
    {
        var body = new
        {
            email = request.Email.Trim(),
            password = request.Password
        };

        return await SendAsync("token?grant_type=password", body, isSignUp: false, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<SupabaseAuthResult> SendAsync(
        string relativePath,
        object body,
        bool isSignUp,
        CancellationToken cancellationToken)
    {
        if (_settings is null)
        {
            _logger.LogError("{Key} is not configured.", SupabaseAuthSettings.PublishableKeyName);
            return SupabaseAuthResult.Fail(SupabaseAuthFailure.NotConfigured);
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(_settings.AuthBaseUri, relativePath))
        {
            Content = JsonContent.Create(body)
        };
        message.Headers.Add("apikey", _settings.PublishableKey);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning("Supabase Auth request failed: {Error}.", exception.HttpRequestError);
            return SupabaseAuthResult.Fail(SupabaseAuthFailure.Unavailable);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Supabase Auth request timed out.");
            return SupabaseAuthResult.Fail(SupabaseAuthFailure.Unavailable);
        }

        using (response)
        {
            using var document = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            var root = document?.RootElement;

            if (response.IsSuccessStatusCode && root is { ValueKind: JsonValueKind.Object } success)
            {
                return ReadSuccess(success, isSignUp);
            }

            var errorCode = root is { ValueKind: JsonValueKind.Object } error ? ReadErrorCode(error) : null;
            _logger.LogWarning(
                "Supabase Auth {Operation} returned {StatusCode} ({ErrorCode}).",
                isSignUp ? "sign-up" : "sign-in",
                (int)response.StatusCode,
                errorCode ?? "none");

            return SupabaseAuthResult.Fail(isSignUp
                ? MapSignUpFailure(response.StatusCode, errorCode)
                : MapSignInFailure(response.StatusCode, errorCode));
        }
    }

    private SupabaseAuthResult ReadSuccess(JsonElement root, bool isSignUp)
    {
        if (root.TryGetProperty("access_token", out _))
        {
            var session = ReadSession(root);
            if (session is null)
            {
                _logger.LogWarning("Supabase Auth returned an unreadable session.");
                return SupabaseAuthResult.Fail(SupabaseAuthFailure.Unavailable);
            }

            return SupabaseAuthResult.Success(session);
        }

        // Sign-up without a session means email confirmation is pending. Supabase
        // returns the same shape for an existing email, so the two are not told apart.
        return isSignUp
            ? SupabaseAuthResult.Success(null)
            : SupabaseAuthResult.Fail(SupabaseAuthFailure.Unavailable);
    }

    public static AuthSessionResponse? ReadSession(JsonElement root)
    {
        var accessToken = ReadString(root, "access_token");
        var refreshToken = ReadString(root, "refresh_token");
        var tokenType = ReadString(root, "token_type") ?? "bearer";
        if (string.IsNullOrEmpty(accessToken)
            || string.IsNullOrEmpty(refreshToken)
            || !root.TryGetProperty("expires_in", out var expiresInElement)
            || !expiresInElement.TryGetInt32(out var expiresIn)
            || !root.TryGetProperty("user", out var user)
            || user.ValueKind != JsonValueKind.Object
            || !Guid.TryParse(ReadString(user, "id"), out var userId))
        {
            return null;
        }

        DateTimeOffset? expiresAt = null;
        if (root.TryGetProperty("expires_at", out var expiresAtElement)
            && expiresAtElement.TryGetInt64(out var expiresAtSeconds))
        {
            expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiresAtSeconds);
        }

        string? fullName = null;
        if (user.TryGetProperty("user_metadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object)
        {
            fullName = ReadString(metadata, "full_name");
        }

        return new AuthSessionResponse
        {
            AccessToken = accessToken,
            TokenType = tokenType,
            ExpiresIn = expiresIn,
            ExpiresAt = expiresAt,
            RefreshToken = refreshToken,
            User = new AuthUserResponse
            {
                Id = userId,
                Email = ReadString(user, "email"),
                FullName = fullName
            }
        };
    }

    public static SupabaseAuthFailure MapSignUpFailure(HttpStatusCode status, string? errorCode)
    {
        if (status == HttpStatusCode.TooManyRequests || IsRateLimitCode(errorCode))
        {
            return SupabaseAuthFailure.RateLimited;
        }

        if ((int)status >= 500)
        {
            return SupabaseAuthFailure.Unavailable;
        }

        return errorCode switch
        {
            "user_already_exists" or "email_exists" => SupabaseAuthFailure.DuplicateEmail,
            "weak_password" => SupabaseAuthFailure.WeakPassword,
            "email_address_invalid" => SupabaseAuthFailure.InvalidEmail,
            _ => SupabaseAuthFailure.Rejected
        };
    }

    public static SupabaseAuthFailure MapSignInFailure(HttpStatusCode status, string? errorCode)
    {
        if (status == HttpStatusCode.TooManyRequests || IsRateLimitCode(errorCode))
        {
            return SupabaseAuthFailure.RateLimited;
        }

        if ((int)status >= 500)
        {
            return SupabaseAuthFailure.Unavailable;
        }

        return errorCode == "email_not_confirmed"
            ? SupabaseAuthFailure.EmailNotConfirmed
            : SupabaseAuthFailure.InvalidCredentials;
    }

    private static bool IsRateLimitCode(string? errorCode) =>
        errorCode is "over_request_rate_limit" or "over_email_send_rate_limit" or "over_sms_send_rate_limit";

    private static string? ReadErrorCode(JsonElement root)
    {
        var code = ReadString(root, "error_code");
        if (!string.IsNullOrEmpty(code))
        {
            return code;
        }

        // Older Auth versions send only an OAuth-style error or a message.
        if (string.Equals(ReadString(root, "msg"), "User already registered", StringComparison.Ordinal))
        {
            return "user_already_exists";
        }

        return ReadString(root, "error");
    }

    private static async Task<JsonDocument?> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
