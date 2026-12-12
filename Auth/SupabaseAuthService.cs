using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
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
    IdentityElsewhere,
    OnlyAuthMethod,
    ManualLinkingDisabled,
    InvalidRedirectUri,
    ProviderUnavailable,
    Rejected,
    /// <summary>Supabase Auth refused the account itself (for example a banned / disabled user).</summary>
    AccountDisabled,
    /// <summary>Supabase Auth refused the API's own request (key or URL), not the user's credentials.</summary>
    ServerMisconfigured,
    /// <summary>The app names a different Supabase project than the API is configured for.</summary>
    ProjectMismatch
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

public sealed class SignOutOutcome
{
    public required bool RemoteRevoked { get; init; }
    public SupabaseAuthFailure? Failure { get; init; }
}

public interface ISupabaseAuthService
{
    Task<SupabaseAuthResult> SignUpAsync(SignUpRequest request, CancellationToken cancellationToken);
    Task<SupabaseAuthResult> SignInAsync(SignInRequest request, CancellationToken cancellationToken);
    Task<SupabaseAuthResult> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken);
    Task<SupabaseAuthResult> ExchangeOAuthCodeAsync(OAuthExchangeRequest request, CancellationToken cancellationToken);
    Task<SignOutOutcome> SignOutAsync(SignOutRequest request, CancellationToken cancellationToken);
    Task<(OAuthAuthorizeUrlResponse? Response, SupabaseAuthFailure? Failure)> StartLinkIdentityAsync(
        string accessToken,
        OAuthLinkStartRequest request,
        CancellationToken cancellationToken);
    Task<(AuthIdentitiesResponse? Identities, SupabaseAuthFailure? Failure)> GetIdentitiesAsync(
        string accessToken,
        CancellationToken cancellationToken);
    Task<SupabaseAuthFailure?> UnlinkIdentityAsync(
        string accessToken,
        string identityId,
        CancellationToken cancellationToken);
    Task<OAuthReadinessResponse> GetOAuthReadinessAsync(CancellationToken cancellationToken);
}

// Supabase Auth owns credentials. Passwords are forwarded once over HTTPS and are
// never stored, logged, or written to the SmartNutrition database.
public sealed class SupabaseAuthService : ISupabaseAuthService
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> UnlinkGates = new();

    private static readonly TimeSpan ProviderStatusTimeout = TimeSpan.FromSeconds(8);

    private readonly HttpClient _http;
    private readonly SupabaseAuthSettings? _settings;
    private readonly ILogger<SupabaseAuthService> _logger;
    private readonly SupabaseProviderStatusCache _providerStatus;

    public SupabaseAuthService(
        HttpClient http,
        ILogger<SupabaseAuthService> logger,
        SupabaseAuthSettings? settings = null,
        SupabaseProviderStatusCache? providerStatus = null)
    {
        _http = http;
        _settings = settings;
        _logger = logger;
        _providerStatus = providerStatus ?? new SupabaseProviderStatusCache();
    }

    // Google is offered only when the Auth project itself reports the provider enabled,
    // so a local flag can no longer drift from the Supabase Dashboard.
    public async Task<OAuthReadinessResponse> GetOAuthReadinessAsync(CancellationToken cancellationToken)
    {
        var allowed = _settings?.AllowedOAuthRedirectUris.FirstOrDefault()
            ?? SupabaseAuthSettings.DefaultAllowedRedirectUri;
        var policyReady = _settings?.PolicyReadyForManualLinking == true;

        bool? providerEnabled = null;
        string? reason;
        if (_settings is null)
        {
            reason = OAuthUnavailableReasons.AuthNotConfigured;
        }
        else if (_settings.GoogleEnabled == false)
        {
            reason = OAuthUnavailableReasons.DisabledByConfig;
        }
        else
        {
            providerEnabled = await GetGoogleProviderEnabledAsync(_settings, cancellationToken).ConfigureAwait(false);
            reason = providerEnabled switch
            {
                true => null,
                false => OAuthUnavailableReasons.ProviderDisabled,
                null => OAuthUnavailableReasons.ProviderStatusUnknown
            };
        }

        var googleOn = reason is null;
        return new OAuthReadinessResponse
        {
            ManualLinkingPolicyReady = policyReady,
            ManualLinkingEnabled = _settings?.ManualLinkingEnabled == true,
            AllowedRedirectUri = allowed,
            SupabaseProjectUrl = TrySupabaseProjectUrl(_settings?.AuthBaseUri),
            Google = new OAuthProviderReadinessItem
            {
                SignInAvailable = googleOn,
                LinkAvailable = googleOn && policyReady,
                ProviderEnabled = providerEnabled,
                UnavailableReason = reason
            }
        };
    }

    private async Task<bool?> GetGoogleProviderEnabledAsync(
        SupabaseAuthSettings settings,
        CancellationToken cancellationToken)
    {
        if (_providerStatus.TryGet(settings.AuthBaseUri, out var cached))
        {
            return cached;
        }

        var status = await ReadGoogleProviderStatusAsync(settings, cancellationToken).ConfigureAwait(false);
        if (_providerStatus.Store(settings.AuthBaseUri, status))
        {
            if (status is null)
            {
                _logger.LogWarning("Supabase Auth provider settings could not be read; Google sign-in is hidden until they can.");
            }
            else
            {
                _logger.LogInformation("Supabase Auth reports the Google provider {State}.", status == true ? "enabled" : "disabled");
            }
        }

        return status;
    }

    private async Task<bool?> ReadGoogleProviderStatusAsync(
        SupabaseAuthSettings settings,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProviderStatusTimeout);
        using var message = new HttpRequestMessage(HttpMethod.Get, new Uri(settings.AuthBaseUri, "settings"));
        message.Headers.Add("apikey", settings.PublishableKey);

        try
        {
            using var response = await _http.SendAsync(message, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var document = await ReadJsonAsync(response, timeout.Token).ConfigureAwait(false);
            if (document is null
                || document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("external", out var external)
                || external.ValueKind != JsonValueKind.Object
                || !external.TryGetProperty("google", out var google))
            {
                return null;
            }

            return google.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            };
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    internal static string? TrySupabaseProjectUrl(Uri? authBaseUri)
    {
        if (authBaseUri is null)
        {
            return null;
        }

        var text = authBaseUri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        const string authSuffix = "/auth/v1";
        if (text.EndsWith(authSuffix, StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^authSuffix.Length].TrimEnd('/');
        }

        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    public async Task<SupabaseAuthResult> SignUpAsync(SignUpRequest request, CancellationToken cancellationToken)
    {
        if (_settings is not null && !IsSameProject(request.SupabaseProjectUrl, "sign-up"))
        {
            return SupabaseAuthResult.Fail(SupabaseAuthFailure.ProjectMismatch);
        }

        var body = new
        {
            email = NormalizeAuthEmail(request.Email),
            password = request.Password,
            data = new { full_name = request.FullName.Trim() }
        };

        return await SendAsync("signup", body, isSignUp: true, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SupabaseAuthResult> SignInAsync(SignInRequest request, CancellationToken cancellationToken)
    {
        if (_settings is not null && !IsSameProject(request.SupabaseProjectUrl, "sign-in"))
        {
            return SupabaseAuthResult.Fail(SupabaseAuthFailure.ProjectMismatch);
        }

        var body = new
        {
            email = NormalizeAuthEmail(request.Email),
            password = request.Password
        };

        return await SendAsync(
                "token?grant_type=password",
                body,
                isSignUp: false,
                cancellationToken,
                MapPasswordSignInFailure)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Supabase Auth stores emails in a case-insensitive form; normalize before every password grant.
    /// </summary>
    public static string NormalizeAuthEmail(string email) =>
        (email ?? string.Empty).Trim().ToLowerInvariant();

    public async Task<SupabaseAuthResult> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        var body = new { refresh_token = request.RefreshToken.Trim() };
        return await SendAsync("token?grant_type=refresh_token", body, isSignUp: false, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<SupabaseAuthResult> ExchangeOAuthCodeAsync(
        OAuthExchangeRequest request,
        CancellationToken cancellationToken)
    {
        if (_settings is null)
        {
            return SupabaseAuthResult.Fail(SupabaseAuthFailure.NotConfigured);
        }

        if (!_settings.IsAllowedRedirectUri(request.RedirectUri))
        {
            return SupabaseAuthResult.Fail(SupabaseAuthFailure.InvalidRedirectUri);
        }

        // Supabase GoTrue PKCE exchange (authorization code + code_verifier).
        // Redirect URI is validated against the allowlist before the call (bound at authorize time).
        var body = new
        {
            auth_code = request.Code.Trim(),
            code_verifier = request.CodeVerifier.Trim()
        };

        return await SendAsync("token?grant_type=pkce", body, isSignUp: false, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<(OAuthAuthorizeUrlResponse? Response, SupabaseAuthFailure? Failure)> StartLinkIdentityAsync(
        string accessToken,
        OAuthLinkStartRequest request,
        CancellationToken cancellationToken)
    {
        if (_settings is null)
        {
            return (null, SupabaseAuthFailure.NotConfigured);
        }

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return (null, SupabaseAuthFailure.InvalidCredentials);
        }

        var provider = request.Provider.Trim().ToLowerInvariant();
        if (!_settings.IsProviderEnabled(provider))
        {
            return (null, SupabaseAuthFailure.ProviderUnavailable);
        }

        if (!_settings.PolicyReadyForManualLinking)
        {
            return (null, SupabaseAuthFailure.ManualLinkingDisabled);
        }

        if (!_settings.IsAllowedRedirectUri(request.RedirectUri))
        {
            return (null, SupabaseAuthFailure.InvalidRedirectUri);
        }

        var query = new Dictionary<string, string>
        {
            ["provider"] = provider,
            ["scopes"] = "email",
            ["redirect_to"] = request.RedirectUri.Trim(),
            ["code_challenge"] = request.CodeChallenge.Trim(),
            ["code_challenge_method"] = "s256",
            ["skip_http_redirect"] = "true"
        };
        var relative = "user/identities/authorize?" + string.Join(
            "&",
            query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));

        using var message = new HttpRequestMessage(HttpMethod.Get, new Uri(_settings.AuthBaseUri, relative));
        message.Headers.Add("apikey", _settings.PublishableKey);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return (null, SupabaseAuthFailure.Unavailable);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, SupabaseAuthFailure.Unavailable);
        }

        using (response)
        {
            using var document = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return (null, SupabaseAuthFailure.InvalidCredentials);
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return (null, SupabaseAuthFailure.RateLimited);
            }

            var errorCode = document?.RootElement is { ValueKind: JsonValueKind.Object } err
                ? ReadErrorCode(err)
                : null;

            if (!response.IsSuccessStatusCode || document is null)
            {
                return (null, MapLinkStartFailure(response.StatusCode, errorCode));
            }

            var root = document.RootElement;
            var url = ReadString(root, "url");
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out _))
            {
                return (null, SupabaseAuthFailure.Unavailable);
            }

            return (new OAuthAuthorizeUrlResponse
            {
                AuthorizeUrl = url,
                Provider = provider,
                RedirectUri = request.RedirectUri.Trim()
            }, null);
        }
    }

    public async Task<SignOutOutcome> SignOutAsync(SignOutRequest request, CancellationToken cancellationToken)
    {
        if (_settings is null)
        {
            return new SignOutOutcome
            {
                RemoteRevoked = false,
                Failure = SupabaseAuthFailure.NotConfigured
            };
        }

        var scope = string.IsNullOrWhiteSpace(request.Scope) ? "local" : request.Scope.Trim().ToLowerInvariant();
        if (scope is not ("local" or "global" or "others"))
        {
            scope = "local";
        }

        var path = "logout?scope=" + Uri.EscapeDataString(scope);
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(_settings.AuthBaseUri, path));
        message.Headers.Add("apikey", _settings.PublishableKey);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.AccessToken.Trim());
        if (!string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            message.Content = JsonContent.Create(new { refresh_token = request.RefreshToken.Trim() });
        }

        try
        {
            using var response = await _http.SendAsync(message, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NoContent)
            {
                return new SignOutOutcome { RemoteRevoked = true, Failure = null };
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return new SignOutOutcome
                {
                    RemoteRevoked = false,
                    Failure = SupabaseAuthFailure.RateLimited
                };
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return new SignOutOutcome
                {
                    RemoteRevoked = false,
                    Failure = SupabaseAuthFailure.InvalidCredentials
                };
            }

            _logger.LogWarning("Supabase Auth logout returned {StatusCode}.", (int)response.StatusCode);
            return new SignOutOutcome
            {
                RemoteRevoked = false,
                Failure = SupabaseAuthFailure.Unavailable
            };
        }
        catch (HttpRequestException)
        {
            return new SignOutOutcome
            {
                RemoteRevoked = false,
                Failure = SupabaseAuthFailure.Unavailable
            };
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new SignOutOutcome
            {
                RemoteRevoked = false,
                Failure = SupabaseAuthFailure.Unavailable
            };
        }
    }

    public async Task<(AuthIdentitiesResponse? Identities, SupabaseAuthFailure? Failure)> GetIdentitiesAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        if (_settings is null)
        {
            return (null, SupabaseAuthFailure.NotConfigured);
        }

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return (null, SupabaseAuthFailure.InvalidCredentials);
        }

        using var message = new HttpRequestMessage(HttpMethod.Get, new Uri(_settings.AuthBaseUri, "user"));
        message.Headers.Add("apikey", _settings.PublishableKey);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return (null, SupabaseAuthFailure.Unavailable);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, SupabaseAuthFailure.Unavailable);
        }

        using (response)
        {
            using var document = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || document is null)
            {
                return (null, response.StatusCode == HttpStatusCode.Unauthorized
                    ? SupabaseAuthFailure.InvalidCredentials
                    : SupabaseAuthFailure.Unavailable);
            }

            var root = document.RootElement;
            if (!Guid.TryParse(ReadString(root, "id"), out var userId))
            {
                return (null, SupabaseAuthFailure.Unavailable);
            }

            var identities = new List<AuthIdentityResponse>();
            if (root.TryGetProperty("identities", out var identitiesElement)
                && identitiesElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in identitiesElement.EnumerateArray())
                {
                    var id = ReadString(item, "identity_id") ?? ReadString(item, "id");
                    var provider = ReadString(item, "provider");
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(provider))
                    {
                        continue;
                    }

                    string? email = null;
                    if (item.TryGetProperty("identity_data", out var data)
                        && data.ValueKind == JsonValueKind.Object)
                    {
                        email = ReadString(data, "email");
                    }

                    DateTimeOffset? createdAt = null;
                    if (item.TryGetProperty("created_at", out var created)
                        && created.ValueKind == JsonValueKind.String
                        && DateTimeOffset.TryParse(created.GetString(), out var parsed))
                    {
                        createdAt = parsed;
                    }

                    identities.Add(new AuthIdentityResponse
                    {
                        Id = id,
                        Provider = provider,
                        Email = email,
                        CreatedAt = createdAt
                    });
                }
            }

            return (new AuthIdentitiesResponse
            {
                UserId = userId,
                Email = ReadString(root, "email"),
                Identities = identities
            }, null);
        }
    }

    public async Task<SupabaseAuthFailure?> UnlinkIdentityAsync(
        string accessToken,
        string identityId,
        CancellationToken cancellationToken)
    {
        var (identities, failure) = await GetIdentitiesAsync(accessToken, cancellationToken).ConfigureAwait(false);
        if (failure is not null)
        {
            return failure;
        }

        if (identities is null)
        {
            return SupabaseAuthFailure.Unavailable;
        }

        var gate = UnlinkGates.GetOrAdd(identities.UserId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Re-read under the per-user gate so concurrent unlinks cannot remove the last two methods.
            var (fresh, freshFailure) = await GetIdentitiesAsync(accessToken, cancellationToken).ConfigureAwait(false);
            if (freshFailure is not null)
            {
                return freshFailure;
            }

            if (fresh is null)
            {
                return SupabaseAuthFailure.Unavailable;
            }

            var targetId = identityId.Trim();
            if (!fresh.Identities.Any(i =>
                    string.Equals(i.Id, targetId, StringComparison.Ordinal)))
            {
                return SupabaseAuthFailure.Rejected;
            }

            var usable = fresh.Identities
                .Select(i => i.Provider.ToLowerInvariant())
                .Where(p => p is "email" or "google" or "apple")
                .Distinct()
                .Count();

            if (usable <= 1)
            {
                return SupabaseAuthFailure.OnlyAuthMethod;
            }

            if (_settings is null)
            {
                return SupabaseAuthFailure.NotConfigured;
            }

            var path = "user/identities/" + Uri.EscapeDataString(targetId);
            using var message = new HttpRequestMessage(HttpMethod.Delete, new Uri(_settings.AuthBaseUri, path));
            message.Headers.Add("apikey", _settings.PublishableKey);
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Trim());

            try
            {
                using var response = await _http.SendAsync(message, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NoContent)
                {
                    return null;
                }

                using var document = await ReadJsonAsync(response, cancellationToken).ConfigureAwait(false);
                var errorCode = document?.RootElement is { ValueKind: JsonValueKind.Object } error
                    ? ReadErrorCode(error)
                    : null;

                if (IsIdentityConflictCode(errorCode))
                {
                    return SupabaseAuthFailure.IdentityElsewhere;
                }

                return response.StatusCode == HttpStatusCode.Unauthorized
                    ? SupabaseAuthFailure.InvalidCredentials
                    : SupabaseAuthFailure.Rejected;
            }
            catch (HttpRequestException)
            {
                return SupabaseAuthFailure.Unavailable;
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return SupabaseAuthFailure.Unavailable;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<SupabaseAuthResult> SendAsync(
        string relativePath,
        object body,
        bool isSignUp,
        CancellationToken cancellationToken,
        Func<HttpStatusCode, string?, SupabaseAuthFailure>? mapFailure = null)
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

            var failure = mapFailure is not null
                ? mapFailure(response.StatusCode, errorCode)
                : isSignUp
                    ? MapSignUpFailure(response.StatusCode, errorCode)
                    : MapOAuthOrSignInFailure(response.StatusCode, errorCode);
            if (failure == SupabaseAuthFailure.ServerMisconfigured)
            {
                _logger.LogError(
                    "Supabase Auth at {AuthHost} refused the API's own request ({StatusCode}). "
                    + "Check {Key} and Authentication:SupabaseJwt:Issuer for this environment.",
                    _settings.AuthBaseUri.Host,
                    (int)response.StatusCode,
                    SupabaseAuthSettings.PublishableKeyName);
            }

            return SupabaseAuthResult.Fail(failure);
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
            fullName = ReadString(metadata, "full_name")
                ?? ReadString(metadata, "name");
            if (string.IsNullOrWhiteSpace(fullName))
            {
                var given = ReadString(metadata, "given_name");
                var family = ReadString(metadata, "family_name");
                fullName = string.Join(' ', new[] { given, family }.Where(part => !string.IsNullOrWhiteSpace(part)));
                if (string.IsNullOrWhiteSpace(fullName))
                {
                    fullName = null;
                }
            }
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

    public static SupabaseAuthFailure MapSignInFailure(HttpStatusCode status, string? errorCode) =>
        MapOAuthOrSignInFailure(status, errorCode);

    public static SupabaseAuthFailure MapOAuthOrSignInFailure(HttpStatusCode status, string? errorCode)
    {
        if (status == HttpStatusCode.TooManyRequests || IsRateLimitCode(errorCode))
        {
            return SupabaseAuthFailure.RateLimited;
        }

        if ((int)status >= 500)
        {
            return SupabaseAuthFailure.Unavailable;
        }

        if (IsIdentityConflictCode(errorCode))
        {
            return SupabaseAuthFailure.IdentityElsewhere;
        }

        return errorCode == "email_not_confirmed"
            ? SupabaseAuthFailure.EmailNotConfirmed
            : SupabaseAuthFailure.InvalidCredentials;
    }

    /// <summary>
    /// Password grant only. "Invalid email or password" is reserved for Supabase's credential
    /// codes; a refusal of the API's own key/URL, a disabled account, and unknown refusals are
    /// reported as what they are. Supabase deliberately answers a wrong password, an unknown email,
    /// and an account that has no password (for example Google-only) with the same code, so those
    /// stay one outcome and accounts cannot be enumerated.
    /// </summary>
    public static SupabaseAuthFailure MapPasswordSignInFailure(HttpStatusCode status, string? errorCode)
    {
        if (status == HttpStatusCode.TooManyRequests || IsRateLimitCode(errorCode))
        {
            return SupabaseAuthFailure.RateLimited;
        }

        if ((int)status >= 500)
        {
            return SupabaseAuthFailure.Unavailable;
        }

        switch (errorCode)
        {
            case "invalid_credentials" or "invalid_grant" or "user_not_found":
                return SupabaseAuthFailure.InvalidCredentials;
            case "email_not_confirmed":
                return SupabaseAuthFailure.EmailNotConfirmed;
            case "user_banned":
                return SupabaseAuthFailure.AccountDisabled;
            case "no_authorization" or "bad_jwt" or "not_admin" or "invalid_api_key":
                return SupabaseAuthFailure.ServerMisconfigured;
        }

        // A password grant never answers wrong credentials with 401/403/404: those mean the gateway
        // rejected the API's key, or the configured Auth URL is wrong.
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            return SupabaseAuthFailure.ServerMisconfigured;
        }

        return SupabaseAuthFailure.Rejected;
    }

    /// <summary>
    /// True when the app did not name a project, or named the same Supabase project (host) as the API.
    /// </summary>
    public static bool IsSameSupabaseProject(Uri authBaseUri, string? expectedProjectUrl)
    {
        if (string.IsNullOrWhiteSpace(expectedProjectUrl))
        {
            return true;
        }

        return Uri.TryCreate(expectedProjectUrl.Trim(), UriKind.Absolute, out var expected)
               && string.Equals(expected.Host, authBaseUri.Host, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsSameProject(string? expectedProjectUrl, string operation)
    {
        if (IsSameSupabaseProject(_settings!.AuthBaseUri, expectedProjectUrl))
        {
            return true;
        }

        // Project hosts are public identifiers, not secrets.
        _logger.LogError(
            "Refused {Operation}: the app expects Supabase project {ExpectedHost} but this API uses {AuthHost}. "
            + "Start the app and the API with the same environment.",
            operation,
            Uri.TryCreate(expectedProjectUrl!.Trim(), UriKind.Absolute, out var expected) ? expected.Host : "(unparseable)",
            _settings.AuthBaseUri.Host);
        return false;
    }

    public static SupabaseAuthFailure MapLinkStartFailure(HttpStatusCode status, string? errorCode)
    {
        if (status == HttpStatusCode.TooManyRequests || IsRateLimitCode(errorCode))
        {
            return SupabaseAuthFailure.RateLimited;
        }

        if (IsIdentityConflictCode(errorCode))
        {
            return SupabaseAuthFailure.IdentityElsewhere;
        }

        if (errorCode is not null
            && (errorCode.Contains("manual_linking", StringComparison.OrdinalIgnoreCase)
                || errorCode.Contains("manual linking", StringComparison.OrdinalIgnoreCase)))
        {
            return SupabaseAuthFailure.ManualLinkingDisabled;
        }

        if ((int)status >= 500)
        {
            return SupabaseAuthFailure.Unavailable;
        }

        return status == HttpStatusCode.Unauthorized
            ? SupabaseAuthFailure.InvalidCredentials
            : SupabaseAuthFailure.Rejected;
    }

    private static bool IsIdentityConflictCode(string? errorCode)
    {
        if (string.IsNullOrWhiteSpace(errorCode))
        {
            return false;
        }

        return errorCode.Contains("identity_already_exists", StringComparison.OrdinalIgnoreCase)
            || errorCode.Contains("identity_already_linked", StringComparison.OrdinalIgnoreCase)
            || errorCode.Contains("user_already_exists", StringComparison.OrdinalIgnoreCase)
            || errorCode.Contains("email_exists", StringComparison.OrdinalIgnoreCase)
            || errorCode.Contains("already been linked", StringComparison.OrdinalIgnoreCase)
            || errorCode.Contains("already linked", StringComparison.OrdinalIgnoreCase);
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

        var message = ReadString(root, "msg") ?? ReadString(root, "message") ?? ReadString(root, "error_description");
        if (!string.IsNullOrEmpty(message) && IsIdentityConflictCode(message))
        {
            return message;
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
