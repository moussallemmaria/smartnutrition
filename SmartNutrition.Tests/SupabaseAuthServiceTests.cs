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

    private static SupabaseAuthSettings Settings() => new()
    {
        AuthBaseUri = new Uri(Issuer + "/"),
        PublishableKey = PublishableKey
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

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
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

    private sealed class FixedResultService(SupabaseAuthResult result) : ISupabaseAuthService
    {
        public Task<SupabaseAuthResult> SignUpAsync(SignUpRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(result);

        public Task<SupabaseAuthResult> SignInAsync(SignInRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(result);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new HttpRequestException("simulated");
    }
}
