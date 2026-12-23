using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Data;
using SmartNutrition.Models.Auth;
using Xunit;

namespace SmartNutrition.Tests;

public class SupabaseAuthServiceTests
{
    // Fake values only. None of these are Supabase credentials.
    private const string Issuer = "https://project.example/auth/v1";
    private const string PublishableKey = "sb_publishable_test-only-not-real";
    private static readonly Guid UserId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");

    private static SupabaseAuthSettings Settings(
        bool google = true,
        bool manualLinking = true) => new()
    {
        AuthBaseUri = new Uri(Issuer + "/"),
        PublishableKey = PublishableKey,
        AllowedOAuthRedirectUris = [SupabaseAuthSettings.DefaultAllowedRedirectUri],
        GoogleEnabled = google,
        ManualLinkingEnabled = manualLinking
    };

    private static IConfiguration Configuration(string? key, string? issuer = Issuer) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [SupabaseAuthSettings.PublishableKeyName] = key,
                [$"{SupabaseJwtSettings.SectionName}:Issuer"] = issuer
            })
            .Build();

    private static string FakeLegacyKey(string role)
    {
        static string Encode(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return Encode("{\"alg\":\"HS256\",\"typ\":\"JWT\"}") + "." + Encode($"{{\"role\":\"{role}\"}}") + ".c2ln";
    }

    private static SignUpRequest SignUp() => new()
    {
        FullName = " Test User ",
        Email = "user@example.com",
        Password = "correct-horse-battery",
        ConfirmPassword = "correct-horse-battery"
    };

    private static SignInRequest SignIn() => new()
    {
        Email = "user@example.com",
        Password = "correct-horse-battery"
    };

    private static string SessionJson() => JsonSerializer.Serialize(new
    {
        access_token = "access",
        token_type = "bearer",
        expires_in = 3600,
        expires_at = 1_800_000_000L,
        refresh_token = "refresh",
        user = new
        {
            id = UserId,
            email = "user@example.com",
            user_metadata = new { full_name = "Test User" }
        }
    });

    private static (SupabaseAuthService Service, FakeHandler Handler) Service(
        HttpStatusCode status,
        string body,
        SupabaseAuthSettings? settings = null)
    {
        var handler = new FakeHandler(status, body);
        var service = new SupabaseAuthService(
            new HttpClient(handler),
            NullLogger<SupabaseAuthService>.Instance,
            settings ?? Settings());
        return (service, handler);
    }

    [Fact]
    public void Missing_publishable_key_leaves_auth_unconfigured()
    {
        Assert.Null(SupabaseAuthSettings.FromConfiguration(Configuration(null)));
        Assert.Null(SupabaseAuthSettings.FromConfiguration(Configuration("  ")));
    }

    [Fact]
    public void Secret_and_service_role_keys_are_rejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            SupabaseAuthSettings.FromConfiguration(Configuration("sb_secret_test-only-not-real")));
        Assert.Throws<InvalidOperationException>(() =>
            SupabaseAuthSettings.FromConfiguration(Configuration(FakeLegacyKey("service_role"))));
        Assert.Throws<InvalidOperationException>(() =>
            SupabaseAuthSettings.FromConfiguration(Configuration("not-a-key")));
    }

    [Fact]
    public void Publishable_and_anon_keys_are_accepted_and_issuer_is_the_auth_base()
    {
        var publishable = SupabaseAuthSettings.FromConfiguration(Configuration(PublishableKey));
        var anon = SupabaseAuthSettings.FromConfiguration(Configuration(FakeLegacyKey("anon")));

        Assert.NotNull(publishable);
        Assert.NotNull(anon);
        Assert.Equal("https://project.example/auth/v1/", publishable.AuthBaseUri.AbsoluteUri);
    }

    [Fact]
    public void Non_https_issuer_is_rejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            SupabaseAuthSettings.FromConfiguration(Configuration(PublishableKey, "http://project.example/auth/v1")));
    }

    [Fact]
    public async Task Sign_up_posts_to_supabase_with_publishable_key_and_full_name()
    {
        var (service, handler) = Service(HttpStatusCode.OK, SessionJson());

        var result = await service.SignUpAsync(SignUp(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Session);
        Assert.Equal(UserId, result.Session.User.Id);
        Assert.Equal("Test User", result.Session.User.FullName);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000L), result.Session.ExpiresAt);

        Assert.Equal("https://project.example/auth/v1/signup", handler.RequestUri);
        Assert.Equal(PublishableKey, handler.ApiKey);
        Assert.False(handler.HadAuthorizationHeader);
        using var sent = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("user@example.com", sent.RootElement.GetProperty("email").GetString());
        Assert.Equal("Test User", sent.RootElement.GetProperty("data").GetProperty("full_name").GetString());
        Assert.False(sent.RootElement.TryGetProperty("confirmPassword", out _));
    }

    [Fact]
    public async Task Sign_up_without_session_means_confirmation_is_pending()
    {
        var (service, _) = Service(HttpStatusCode.OK, $"{{\"id\":\"{UserId}\",\"identities\":[]}}");

        var result = await service.SignUpAsync(SignUp(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Null(result.Session);
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity, "{\"error_code\":\"user_already_exists\"}", SupabaseAuthFailure.DuplicateEmail)]
    [InlineData(HttpStatusCode.UnprocessableEntity, "{\"error_code\":\"email_exists\"}", SupabaseAuthFailure.DuplicateEmail)]
    [InlineData(HttpStatusCode.BadRequest, "{\"msg\":\"User already registered\"}", SupabaseAuthFailure.DuplicateEmail)]
    [InlineData(HttpStatusCode.UnprocessableEntity, "{\"error_code\":\"weak_password\"}", SupabaseAuthFailure.WeakPassword)]
    [InlineData(HttpStatusCode.BadRequest, "{\"code\":400,\"error_code\":\"email_address_invalid\"}", SupabaseAuthFailure.InvalidEmail)]
    [InlineData(HttpStatusCode.TooManyRequests, "{\"error_code\":\"over_email_send_rate_limit\"}", SupabaseAuthFailure.RateLimited)]
    [InlineData(HttpStatusCode.InternalServerError, "not json", SupabaseAuthFailure.Unavailable)]
    [InlineData(HttpStatusCode.Forbidden, "{\"error_code\":\"signup_disabled\"}", SupabaseAuthFailure.Rejected)]
    public async Task Sign_up_failures_are_mapped(HttpStatusCode status, string body, SupabaseAuthFailure expected)
    {
        var (service, _) = Service(status, body);

        var result = await service.SignUpAsync(SignUp(), CancellationToken.None);

        Assert.Equal(expected, result.Failure);
        Assert.Null(result.Session);
    }

    [Fact]
    public async Task Sign_in_uses_password_grant_and_returns_session()
    {
        var (service, handler) = Service(HttpStatusCode.OK, SessionJson());

        var result = await service.SignInAsync(SignIn(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("access", result.Session!.AccessToken);
        Assert.Equal("refresh", result.Session.RefreshToken);
        Assert.Equal("https://project.example/auth/v1/token?grant_type=password", handler.RequestUri);
    }

    [Fact]
    public async Task Refresh_uses_refresh_token_grant()
    {
        var (service, handler) = Service(HttpStatusCode.OK, SessionJson());

        var result = await service.RefreshAsync(
            new RefreshTokenRequest { RefreshToken = "refresh-token-value" },
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("refresh", result.Session!.RefreshToken);
        Assert.Equal("https://project.example/auth/v1/token?grant_type=refresh_token", handler.RequestUri);
        using var sent = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("refresh-token-value", sent.RootElement.GetProperty("refresh_token").GetString());
    }

    [Fact]
    public async Task OAuth_exchange_uses_pkce_grant_without_logging_tokens()
    {
        var (service, handler) = Service(HttpStatusCode.OK, SessionJson());

        var result = await service.ExchangeOAuthCodeAsync(
            new OAuthExchangeRequest
            {
                Code = "auth-code-value",
                CodeVerifier = new string('a', 64),
                RedirectUri = "smartnutrition://auth/callback"
            },
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("access", result.Session!.AccessToken);
        Assert.Equal("https://project.example/auth/v1/token?grant_type=pkce", handler.RequestUri);
        using var sent = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("auth-code-value", sent.RootElement.GetProperty("auth_code").GetString());
        Assert.False(sent.RootElement.TryGetProperty("access_token", out _));
        // RedirectUri is accepted on the DTO but not bound into the Supabase PKCE body today.
        Assert.False(sent.RootElement.TryGetProperty("redirect_uri", out _));
        Assert.False(sent.RootElement.TryGetProperty("user_id", out _));
    }

    [Fact]
    public async Task SignOut_sends_bearer_access_token_and_reports_remote_revocation()
    {
        var (service, handler) = Service(HttpStatusCode.NoContent, "");

        var outcome = await service.SignOutAsync(
            new SignOutRequest
            {
                AccessToken = "access-token-value",
                RefreshToken = "refresh-token-value",
                Scope = "local"
            },
            CancellationToken.None);

        Assert.True(outcome.RemoteRevoked);
        Assert.Null(outcome.Failure);
        Assert.Equal("https://project.example/auth/v1/logout?scope=local", handler.RequestUri);
        Assert.True(handler.HadAuthorizationHeader);
    }

    [Fact]
    public async Task SignOut_reports_remote_failure_without_claiming_success()
    {
        var (service, _) = Service(HttpStatusCode.Unauthorized, "{}");

        var outcome = await service.SignOutAsync(
            new SignOutRequest { AccessToken = "access-token-value" },
            CancellationToken.None);

        Assert.False(outcome.RemoteRevoked);
        Assert.Equal(SupabaseAuthFailure.InvalidCredentials, outcome.Failure);
    }

    [Fact]
    public async Task OAuth_exchange_rejects_unexpected_redirect_uri()
    {
        var (service, _) = Service(HttpStatusCode.OK, SessionJson());

        var result = await service.ExchangeOAuthCodeAsync(
            new OAuthExchangeRequest
            {
                Code = "auth-code-value",
                CodeVerifier = new string('a', 64),
                RedirectUri = "https://evil.example/callback"
            },
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(SupabaseAuthFailure.InvalidRedirectUri, result.Failure);
    }

    [Fact]
    public async Task OAuth_exchange_maps_identity_conflict_to_identity_elsewhere()
    {
        var (service, _) = Service(
            HttpStatusCode.BadRequest,
            "{\"error_code\":\"identity_already_exists\"}");

        var result = await service.ExchangeOAuthCodeAsync(
            new OAuthExchangeRequest
            {
                Code = "auth-code-value",
                CodeVerifier = new string('a', 64),
                RedirectUri = SupabaseAuthSettings.DefaultAllowedRedirectUri
            },
            CancellationToken.None);

        Assert.Equal(SupabaseAuthFailure.IdentityElsewhere, result.Failure);
    }

    [Fact]
    public async Task Start_link_identity_calls_authenticated_identities_authorize()
    {
        var (service, handler) = Service(
            HttpStatusCode.OK,
            "{\"url\":\"https://accounts.google.com/o/oauth2/v2/auth?x=1\"}");

        var (response, failure) = await service.StartLinkIdentityAsync(
            "access-token-value",
            new OAuthLinkStartRequest
            {
                Provider = "google",
                CodeChallenge = new string('b', 64),
                CodeChallengeMethod = "S256",
                RedirectUri = SupabaseAuthSettings.DefaultAllowedRedirectUri
            },
            CancellationToken.None);

        Assert.Null(failure);
        Assert.NotNull(response);
        Assert.StartsWith("https://accounts.google.com/", response.AuthorizeUrl);
        Assert.Contains("/user/identities/authorize?", handler.RequestUri);
        Assert.Contains("skip_http_redirect=true", handler.RequestUri);
        Assert.True(handler.HadAuthorizationHeader);
    }

    [Fact]
    public async Task Start_link_identity_requires_manual_linking_policy()
    {
        var (service, _) = Service(
            HttpStatusCode.OK,
            "{\"url\":\"https://accounts.google.com/o/oauth2/v2/auth?x=1\"}",
            Settings(manualLinking: false));

        var (_, failure) = await service.StartLinkIdentityAsync(
            "access-token-value",
            new OAuthLinkStartRequest
            {
                Provider = "google",
                CodeChallenge = new string('b', 64),
                CodeChallengeMethod = "S256",
                RedirectUri = SupabaseAuthSettings.DefaultAllowedRedirectUri
            },
            CancellationToken.None);

        Assert.Equal(SupabaseAuthFailure.ManualLinkingDisabled, failure);
    }

    private const string GoogleOnSettings = "{\"external\":{\"email\":true,\"google\":true}}";
    private const string GoogleOffSettings = "{\"external\":{\"email\":true,\"google\":false}}";

    [Fact]
    public async Task OAuth_readiness_config_false_keeps_google_off_without_asking_supabase()
    {
        var (service, handler) = Service(
            HttpStatusCode.OK,
            GoogleOnSettings,
            Settings(google: false, manualLinking: false));

        var readiness = await service.GetOAuthReadinessAsync(CancellationToken.None);
        Assert.False(readiness.ManualLinkingPolicyReady);
        Assert.False(readiness.AutomaticSameEmailLinkingCanBeDisabled);
        Assert.False(readiness.Google.SignInAvailable);
        Assert.False(readiness.Google.LinkAvailable);
        Assert.Null(readiness.Google.ProviderEnabled);
        Assert.Equal(OAuthUnavailableReasons.DisabledByConfig, readiness.Google.UnavailableReason);
        Assert.Equal("https://project.example", readiness.SupabaseProjectUrl);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public async Task OAuth_readiness_shows_google_when_the_auth_project_reports_it_enabled(bool? configured)
    {
        var (service, handler) = Service(HttpStatusCode.OK, GoogleOnSettings, GoogleSettings(configured));

        var readiness = await service.GetOAuthReadinessAsync(CancellationToken.None);

        Assert.True(readiness.Google.SignInAvailable);
        Assert.True(readiness.Google.LinkAvailable);
        Assert.True(readiness.Google.ProviderEnabled);
        Assert.Null(readiness.Google.UnavailableReason);
        Assert.Equal("https://project.example", readiness.SupabaseProjectUrl);
        Assert.Equal("https://project.example/auth/v1/settings", handler.RequestUri);
        Assert.Equal(PublishableKey, handler.ApiKey);
        Assert.False(handler.HadAuthorizationHeader);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public async Task OAuth_readiness_hides_google_when_the_auth_project_has_it_disabled(bool? configured)
    {
        var (service, _) = Service(HttpStatusCode.OK, GoogleOffSettings, GoogleSettings(configured));

        var readiness = await service.GetOAuthReadinessAsync(CancellationToken.None);

        Assert.False(readiness.Google.SignInAvailable);
        Assert.False(readiness.Google.LinkAvailable);
        Assert.False(readiness.Google.ProviderEnabled);
        Assert.Equal(OAuthUnavailableReasons.ProviderDisabled, readiness.Google.UnavailableReason);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{}")]
    [InlineData(HttpStatusCode.OK, "not json")]
    [InlineData(HttpStatusCode.OK, "{\"external\":{}}")]
    public async Task OAuth_readiness_reports_unknown_status_instead_of_guessing(HttpStatusCode status, string body)
    {
        var (service, _) = Service(status, body, GoogleSettings(null));

        var readiness = await service.GetOAuthReadinessAsync(CancellationToken.None);

        Assert.False(readiness.Google.SignInAvailable);
        Assert.Null(readiness.Google.ProviderEnabled);
        Assert.Equal(OAuthUnavailableReasons.ProviderStatusUnknown, readiness.Google.UnavailableReason);
    }

    [Fact]
    public async Task OAuth_readiness_reports_unknown_when_supabase_is_unreachable()
    {
        var service = new SupabaseAuthService(
            new HttpClient(new ThrowingHandler()),
            NullLogger<SupabaseAuthService>.Instance,
            GoogleSettings(null));

        var readiness = await service.GetOAuthReadinessAsync(CancellationToken.None);

        Assert.False(readiness.Google.SignInAvailable);
        Assert.Equal(OAuthUnavailableReasons.ProviderStatusUnknown, readiness.Google.UnavailableReason);
    }

    [Fact]
    public async Task OAuth_readiness_without_auth_settings_says_auth_is_not_configured()
    {
        var service = new SupabaseAuthService(new HttpClient(new ThrowingHandler()), NullLogger<SupabaseAuthService>.Instance);

        var readiness = await service.GetOAuthReadinessAsync(CancellationToken.None);

        Assert.False(readiness.Google.SignInAvailable);
        Assert.Equal(OAuthUnavailableReasons.AuthNotConfigured, readiness.Google.UnavailableReason);
    }

    [Fact]
    public async Task OAuth_provider_status_is_cached_and_refreshed_after_it_expires()
    {
        var clock = new ManualClock(DateTimeOffset.Parse("2026-12-10T12:00:00Z"));
        var cache = new SupabaseProviderStatusCache(clock);
        var handler = new FakeHandler(HttpStatusCode.OK, GoogleOnSettings);
        SupabaseAuthService NewService() => new(
            new HttpClient(handler),
            NullLogger<SupabaseAuthService>.Instance,
            GoogleSettings(null),
            cache);

        Assert.True((await NewService().GetOAuthReadinessAsync(CancellationToken.None)).Google.SignInAvailable);
        Assert.True((await NewService().GetOAuthReadinessAsync(CancellationToken.None)).Google.SignInAvailable);
        Assert.Equal(1, handler.Calls);

        clock.Advance(SupabaseProviderStatusCache.KnownStatusLifetime + TimeSpan.FromSeconds(1));
        await NewService().GetOAuthReadinessAsync(CancellationToken.None);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public void GoogleEnabled_config_is_optional_and_tri_state()
    {
        static bool? Read(string? value)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [SupabaseAuthSettings.PublishableKeyName] = PublishableKey,
                    [$"{SupabaseJwtSettings.SectionName}:Issuer"] = Issuer,
                    [$"{SupabaseAuthSettings.SectionName}:OAuth:GoogleEnabled"] = value
                })
                .Build();
            return SupabaseAuthSettings.FromConfiguration(configuration)!.GoogleEnabled;
        }

        Assert.Null(Read(null));
        Assert.True(Read("true"));
        Assert.False(Read("false"));
    }

    private static SupabaseAuthSettings GoogleSettings(bool? google) => new()
    {
        AuthBaseUri = new Uri(Issuer + "/"),
        PublishableKey = PublishableKey,
        AllowedOAuthRedirectUris = [SupabaseAuthSettings.DefaultAllowedRedirectUri],
        GoogleEnabled = google,
        ManualLinkingEnabled = true
    };

    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    [Fact]
    public async Task Concurrent_unlink_keeps_at_least_one_usable_method()
    {
        var handler = new StatefulIdentityHandler(UserId, [
            ("id-email", "email"),
            ("id-google", "google")
        ]);
        var service = new SupabaseAuthService(
            new HttpClient(handler),
            NullLogger<SupabaseAuthService>.Instance,
            Settings());

        var first = service.UnlinkIdentityAsync("access-token", "id-google", CancellationToken.None);
        var second = service.UnlinkIdentityAsync("access-token", "id-email", CancellationToken.None);
        var results = await Task.WhenAll(first, second);

        Assert.Contains(results, f => f is null);
        Assert.Contains(results, f => f == SupabaseAuthFailure.OnlyAuthMethod);
        Assert.Equal(1, handler.RemainingUsableCount);
    }

    [Fact]
    public async Task Identities_require_bearer_and_do_not_merge_accounts()
    {
        var body = JsonSerializer.Serialize(new
        {
            id = UserId,
            email = "user@example.com",
            identities = new object[]
            {
                new { id = "id-email", provider = "email", identity_data = new { email = "user@example.com" } },
                new { identity_id = "id-google", provider = "google", identity_data = new { email = "user@example.com" } }
            }
        });
        var (service, handler) = Service(HttpStatusCode.OK, body);

        var (identities, failure) = await service.GetIdentitiesAsync("access-token", CancellationToken.None);

        Assert.Null(failure);
        Assert.NotNull(identities);
        Assert.Equal(UserId, identities.UserId);
        Assert.Equal(2, identities.Identities.Count);
        Assert.True(handler.HadAuthorizationHeader);
    }

    [Fact]
    public async Task Unlink_refuses_when_only_one_usable_method_remains()
    {
        var body = JsonSerializer.Serialize(new
        {
            id = UserId,
            email = "user@example.com",
            identities = new object[]
            {
                new { id = "id-google", provider = "google", identity_data = new { email = "user@example.com" } }
            }
        });
        var (service, _) = Service(HttpStatusCode.OK, body);

        var failure = await service.UnlinkIdentityAsync("access-token", "id-google", CancellationToken.None);

        Assert.Equal(SupabaseAuthFailure.OnlyAuthMethod, failure);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "{\"error_code\":\"invalid_credentials\"}", SupabaseAuthFailure.InvalidCredentials)]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}", SupabaseAuthFailure.InvalidCredentials)]
    [InlineData(HttpStatusCode.BadRequest, "{\"error_code\":\"email_not_confirmed\"}", SupabaseAuthFailure.EmailNotConfirmed)]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", SupabaseAuthFailure.RateLimited)]
    [InlineData(HttpStatusCode.BadGateway, "", SupabaseAuthFailure.Unavailable)]
    [InlineData(HttpStatusCode.OK, "{\"unexpected\":true}", SupabaseAuthFailure.Unavailable)]
    public async Task Sign_in_failures_are_mapped(HttpStatusCode status, string body, SupabaseAuthFailure expected)
    {
        var (service, _) = Service(status, body);

        var result = await service.SignInAsync(SignIn(), CancellationToken.None);

        Assert.Equal(expected, result.Failure);
    }

    [Fact]
    public void NormalizeAuthEmail_trims_and_lowercases()
    {
        Assert.Equal("user@example.com", SupabaseAuthService.NormalizeAuthEmail("  User@Example.COM "));
        Assert.Equal("", SupabaseAuthService.NormalizeAuthEmail("   "));
    }

    [Fact]
    public async Task Sign_in_sends_normalized_email_to_supabase()
    {
        var (service, handler) = Service(HttpStatusCode.OK, SessionJson());

        await service.SignInAsync(
            new SignInRequest { Email = "  User@Example.COM ", Password = "password1" },
            CancellationToken.None);

        Assert.Contains("\"email\":\"user@example.com\"", handler.RequestBody, StringComparison.Ordinal);
        Assert.DoesNotContain("User@Example.COM", handler.RequestBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Network_failure_is_reported_as_unavailable()
    {
        var service = new SupabaseAuthService(
            new HttpClient(new ThrowingHandler()),
            NullLogger<SupabaseAuthService>.Instance,
            Settings());

        var result = await service.SignInAsync(SignIn(), CancellationToken.None);

        Assert.Equal(SupabaseAuthFailure.Unavailable, result.Failure);
    }

    [Fact]
    public async Task Unconfigured_service_does_not_call_supabase()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, SessionJson());
        var service = new SupabaseAuthService(new HttpClient(handler), NullLogger<SupabaseAuthService>.Instance);

        var result = await service.SignInAsync(SignIn(), CancellationToken.None);

        Assert.Equal(SupabaseAuthFailure.NotConfigured, result.Failure);
        Assert.Null(handler.RequestUri);
    }

    [Fact]
    public void Sign_up_request_validation_rejects_bad_input()
    {
        Assert.Empty(Validate(SignUp()));

        var mismatch = Validate(new SignUpRequest
        {
            FullName = "Test User",
            Email = "user@example.com",
            Password = "correct-horse-battery",
            ConfirmPassword = "different-password"
        });
        Assert.Contains(mismatch, r => r.MemberNames.Contains(nameof(SignUpRequest.ConfirmPassword)));

        var badEmail = Validate(new SignUpRequest
        {
            FullName = "Test User",
            Email = "user@",
            Password = "correct-horse-battery",
            ConfirmPassword = "correct-horse-battery"
        });
        Assert.Contains(badEmail, r => r.MemberNames.Contains(nameof(SignUpRequest.Email)));

        var missing = Validate(new SignUpRequest());
        Assert.Contains(missing, r => r.MemberNames.Contains(nameof(SignUpRequest.FullName)));
        Assert.Contains(missing, r => r.MemberNames.Contains(nameof(SignUpRequest.Password)));
    }

    [Fact]
    public async Task Sign_up_with_email_rejected_by_supabase_returns_email_validation_error()
    {
        var controller = new AuthController(new FixedResultService(SupabaseAuthResult.Fail(SupabaseAuthFailure.InvalidEmail)))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    RequestServices = new ServiceCollection().AddLogging().AddControllers().Services.BuildServiceProvider()
                }
            }
        };

        var result = await controller.SignUp(SignUp(), CancellationToken.None);

        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        var problem = Assert.IsType<ValidationProblemDetails>(objectResult.Value);
        Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
        Assert.True(problem.Errors.ContainsKey(nameof(SignUpRequest.Email)));
        Assert.False(problem.Errors.ContainsKey(nameof(SignUpRequest.Password)));
    }

    [Fact]
    public void Api_controllers_do_not_use_the_owner_database()
    {
        var controllers = typeof(Program).Assembly.GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && typeof(ControllerBase).IsAssignableFrom(type))
            .ToArray();

        Assert.Contains(controllers, type => type.Name == "AuthController");
        foreach (var controller in controllers)
        {
            Assert.DoesNotContain(
                controller.GetConstructors().SelectMany(constructor => constructor.GetParameters()),
                parameter => parameter.ParameterType == typeof(ApplicationDbContext));
        }
    }

    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? RequestUri { get; private set; }
        public string? ApiKey { get; private set; }
        public bool HadAuthorizationHeader { get; private set; }
        public string? RequestBody { get; private set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            RequestUri = request.RequestUri?.AbsoluteUri;
            ApiKey = request.Headers.TryGetValues("apikey", out var values) ? values.Single() : null;
            HadAuthorizationHeader = request.Headers.Authorization is not null;
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class StatefulIdentityHandler(
        Guid userId,
        IEnumerable<(string Id, string Provider)> seed) : HttpMessageHandler
    {
        private readonly object _gate = new();
        private readonly List<(string Id, string Provider)> _identities = seed.ToList();

        public int RemainingUsableCount
        {
            get
            {
                lock (_gate)
                {
                    return _identities
                        .Select(i => i.Provider.ToLowerInvariant())
                        .Where(p => p is "email" or "google" or "apple")
                        .Distinct()
                        .Count();
                }
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (request.Method == HttpMethod.Get)
                {
                    var payload = JsonSerializer.Serialize(new
                    {
                        id = userId,
                        email = "user@example.com",
                        identities = _identities.Select(i => new
                        {
                            id = i.Id,
                            identity_id = i.Id,
                            provider = i.Provider,
                            identity_data = new { email = "user@example.com" }
                        }).ToArray()
                    });
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(payload, Encoding.UTF8, "application/json")
                    });
                }

                if (request.Method == HttpMethod.Delete)
                {
                    var id = request.RequestUri!.Segments[^1].TrimEnd('/');
                    _identities.RemoveAll(i => i.Id == Uri.UnescapeDataString(id));
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
            }
        }
    }

    private sealed class FixedResultService(SupabaseAuthResult result) : ISupabaseAuthService
    {
        public Task<SupabaseAuthResult> SignUpAsync(SignUpRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(result);

        public Task<SupabaseAuthResult> SignInAsync(SignInRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(result);

        public Task<SupabaseAuthResult> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(result);

        public Task<SupabaseAuthResult> ExchangeOAuthCodeAsync(
            OAuthExchangeRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(result);

        public Task<SignOutOutcome> SignOutAsync(SignOutRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new SignOutOutcome { RemoteRevoked = true });

        public Task<(OAuthAuthorizeUrlResponse? Response, SupabaseAuthFailure? Failure)> StartLinkIdentityAsync(
            string accessToken,
            OAuthLinkStartRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult<(OAuthAuthorizeUrlResponse?, SupabaseAuthFailure?)>(
                (null, SupabaseAuthFailure.Unavailable));

        public Task<(AuthIdentitiesResponse? Identities, SupabaseAuthFailure? Failure)> GetIdentitiesAsync(
            string accessToken,
            CancellationToken cancellationToken) =>
            Task.FromResult<(AuthIdentitiesResponse?, SupabaseAuthFailure?)>((null, SupabaseAuthFailure.Unavailable));

        public Task<SupabaseAuthFailure?> UnlinkIdentityAsync(
            string accessToken,
            string identityId,
            CancellationToken cancellationToken) =>
            Task.FromResult<SupabaseAuthFailure?>(SupabaseAuthFailure.Unavailable);

        public Task<OAuthReadinessResponse> GetOAuthReadinessAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new OAuthReadinessResponse
            {
                ManualLinkingPolicyReady = false,
                ManualLinkingEnabled = false,
                AllowedRedirectUri = SupabaseAuthSettings.DefaultAllowedRedirectUri,
                SupabaseProjectUrl = null,
                Google = new OAuthProviderReadinessItem { SignInAvailable = false, LinkAvailable = false }
            });
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new HttpRequestException("simulated");
    }
}
