using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SmartNutrition.Auth;
using SmartNutrition.Controllers;
using SmartNutrition.Models.Auth;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// Password sign-in over HTTP with the REAL SupabaseAuthService and AuthController, against a
/// simulated Supabase Auth project that answers the way GoTrue does. Covers every role, wrong
/// and missing passwords (Google-only accounts), unconfirmed and disabled accounts, a wrong API
/// key, an unreachable or failing Auth server, and an app built for a different project.
/// Sign-in never touches the SmartNutrition database: no IUserDatabase is registered at all,
/// so a missing profile or role row cannot affect authentication.
/// </summary>
public class PasswordSignInDiagnosticsTests
{
    // Fake values only. None of these are Supabase credentials.
    private const string ProjectUrl = "https://isolated-ref.example";
    private const string OtherProjectUrl = "https://shared-ref.example";
    private const string PublishableKey = "sb_publishable_test-only-not-real";
    private const string Password = "Correct-Horse-2026";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("regular@example.test", "User")]
    [InlineData("dietitian@example.test", "Dietitian")]
    [InlineData("manager@example.test", "ClinicAdmin")]
    [InlineData("admin@example.test", "Admin")]
    [InlineData("noprofile@example.test", null)]
    public async Task Every_role_and_an_account_without_profile_signs_in_with_correct_password(string email, string? role)
    {
        await using var app = await SignInApp.StartAsync();

        var response = await app.SignInAsync(email, Password, ProjectUrl);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var session = await response.Content.ReadFromJsonAsync<AuthSessionResponse>(Json);
        Assert.Equal(app.Supabase.Accounts[email].Id, session!.User.Id);
        Assert.Equal(email, session.User.Email);
        Assert.Equal(role, app.Supabase.Accounts[email].Role);
    }

    [Fact]
    public async Task Email_is_normalized_before_the_password_grant()
    {
        await using var app = await SignInApp.StartAsync();
        var response = await app.SignInAsync("  Regular@Example.TEST ", Password, ProjectUrl);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("regular@example.test", "wrong-password")]
    [InlineData("nobody@example.test", Password)]
    [InlineData("google-only@example.test", Password)]
    public async Task Refused_credentials_get_401_invalid_credentials_with_google_hint(string email, string password)
    {
        await using var app = await SignInApp.StartAsync();

        var problem = await app.ProblemAsync(await app.SignInAsync(email, password, ProjectUrl));

        Assert.Equal(401, problem.Status);
        Assert.Equal("invalid_credentials", problem.Code);
        Assert.Equal(AuthController.InvalidCredentialsTitle, problem.Title);
        Assert.Contains("Continue with Google", problem.Title);
    }

    [Fact]
    public async Task Wrong_password_unknown_email_and_google_only_are_indistinguishable()
    {
        // No account enumeration: the three cases produce byte-identical problem fields.
        await using var app = await SignInApp.StartAsync();
        var wrong = await app.ProblemAsync(await app.SignInAsync("regular@example.test", "nope-nope-1", ProjectUrl));
        var unknown = await app.ProblemAsync(await app.SignInAsync("nobody@example.test", "nope-nope-1", ProjectUrl));
        var google = await app.ProblemAsync(await app.SignInAsync("google-only@example.test", "nope-nope-1", ProjectUrl));
        Assert.Equal((wrong.Status, wrong.Code, wrong.Title), (unknown.Status, unknown.Code, unknown.Title));
        Assert.Equal((wrong.Status, wrong.Code, wrong.Title), (google.Status, google.Code, google.Title));
    }

    [Fact]
    public async Task Unconfirmed_email_gets_403_email_not_confirmed()
    {
        await using var app = await SignInApp.StartAsync();
        var problem = await app.ProblemAsync(await app.SignInAsync("unconfirmed@example.test", Password, ProjectUrl));
        Assert.Equal(403, problem.Status);
        Assert.Equal("email_not_confirmed", problem.Code);
    }

    [Fact]
    public async Task Disabled_account_gets_403_account_disabled_not_invalid_password()
    {
        await using var app = await SignInApp.StartAsync();
        var problem = await app.ProblemAsync(await app.SignInAsync("banned@example.test", Password, ProjectUrl));
        Assert.Equal(403, problem.Status);
        Assert.Equal("account_disabled", problem.Code);
        Assert.DoesNotContain("Invalid email or password", problem.Title);
    }

    [Fact]
    public async Task Wrong_api_key_is_a_server_configuration_error_not_invalid_password()
    {
        await using var app = await SignInApp.StartAsync(publishableKey: "sb_publishable_for-another-project");
        var problem = await app.ProblemAsync(await app.SignInAsync("regular@example.test", Password, ProjectUrl));
        Assert.Equal(503, problem.Status);
        Assert.Equal("auth_server_misconfigured", problem.Code);
        Assert.Contains("not a problem with your email or password", problem.Title);
    }

    [Fact]
    public async Task Wrong_auth_path_is_a_server_configuration_error()
    {
        await using var app = await SignInApp.StartAsync(authPath: "/wrong/v1/");
        var problem = await app.ProblemAsync(await app.SignInAsync("regular@example.test", Password, ProjectUrl));
        Assert.Equal(503, problem.Status);
        Assert.Equal("auth_server_misconfigured", problem.Code);
    }

    [Fact]
    public async Task Auth_outage_is_503_auth_unavailable()
    {
        await using var app = await SignInApp.StartAsync();
        app.Supabase.Outage = true;
        var problem = await app.ProblemAsync(await app.SignInAsync("regular@example.test", Password, ProjectUrl));
        Assert.Equal(503, problem.Status);
        Assert.Equal("auth_unavailable", problem.Code);
    }

    [Fact]
    public async Task App_built_for_another_project_is_refused_before_supabase_is_called()
    {
        await using var app = await SignInApp.StartAsync();
        var problem = await app.ProblemAsync(await app.SignInAsync("regular@example.test", Password, OtherProjectUrl));
        Assert.Equal(409, problem.Status);
        Assert.Equal("supabase_project_mismatch", problem.Code);
        Assert.Equal(0, app.Supabase.TokenCalls);

        var unparseable = await app.ProblemAsync(await app.SignInAsync("regular@example.test", Password, "not a url"));
        Assert.Equal(409, unparseable.Status);
        Assert.Equal(0, app.Supabase.TokenCalls);
    }

    [Fact]
    public async Task Sign_up_for_another_project_is_refused_before_supabase_is_called()
    {
        await using var app = await SignInApp.StartAsync();
        var response = await app.Client.PostAsJsonAsync("/api/auth/signup", new
        {
            fullName = "Mismatch Tester",
            email = "new@example.test",
            password = Password,
            confirmPassword = Password,
            supabaseProjectUrl = OtherProjectUrl
        });
        var problem = await app.ProblemAsync(response);
        Assert.Equal(409, problem.Status);
        Assert.Equal("supabase_project_mismatch", problem.Code);
        Assert.Equal(0, app.Supabase.SignUpCalls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://ISOLATED-REF.example/")]
    public async Task Missing_or_same_project_url_is_accepted(string? projectUrl)
    {
        await using var app = await SignInApp.StartAsync();
        var response = await app.SignInAsync("regular@example.test", Password, projectUrl);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Sign_in_sign_out_and_sign_in_again()
    {
        await using var app = await SignInApp.StartAsync();

        var first = await (await app.SignInAsync("dietitian@example.test", Password, ProjectUrl))
            .Content.ReadFromJsonAsync<AuthSessionResponse>(Json);
        var signOut = await app.Client.PostAsJsonAsync("/api/auth/signout", new
        {
            accessToken = first!.AccessToken,
            refreshToken = first.RefreshToken,
            scope = "local"
        });
        Assert.Equal(HttpStatusCode.OK, signOut.StatusCode);
        Assert.True((await signOut.Content.ReadFromJsonAsync<SignOutResponse>(Json))!.RemoteRevoked);
        Assert.Contains(first.AccessToken, app.Supabase.RevokedAccessTokens);

        var again = await app.SignInAsync("dietitian@example.test", Password, ProjectUrl);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var second = await again.Content.ReadFromJsonAsync<AuthSessionResponse>(Json);
        Assert.Equal(first.User.Id, second!.User.Id);
        Assert.NotEqual(first.AccessToken, second.AccessToken);
    }

    [Fact]
    public async Task Problem_responses_never_echo_the_password()
    {
        await using var app = await SignInApp.StartAsync();
        foreach (var email in new[] { "regular@example.test", "banned@example.test", "unconfirmed@example.test" })
        {
            var text = await (await app.SignInAsync(email, "Secret-Typed-Password-9", ProjectUrl)).Content.ReadAsStringAsync();
            Assert.DoesNotContain("Secret-Typed-Password-9", text);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "{\"error_code\":\"invalid_credentials\"}", SupabaseAuthFailure.InvalidCredentials)]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":\"invalid_grant\"}", SupabaseAuthFailure.InvalidCredentials)]
    [InlineData(HttpStatusCode.BadRequest, "{\"error_code\":\"email_not_confirmed\"}", SupabaseAuthFailure.EmailNotConfirmed)]
    [InlineData(HttpStatusCode.BadRequest, "{\"error_code\":\"user_banned\"}", SupabaseAuthFailure.AccountDisabled)]
    [InlineData(HttpStatusCode.Unauthorized, "{\"message\":\"Invalid API key\"}", SupabaseAuthFailure.ServerMisconfigured)]
    [InlineData(HttpStatusCode.Unauthorized, "{\"error_code\":\"no_authorization\"}", SupabaseAuthFailure.ServerMisconfigured)]
    [InlineData(HttpStatusCode.Forbidden, "{}", SupabaseAuthFailure.ServerMisconfigured)]
    [InlineData(HttpStatusCode.NotFound, "", SupabaseAuthFailure.ServerMisconfigured)]
    [InlineData(HttpStatusCode.BadRequest, "{\"error_code\":\"validation_failed\"}", SupabaseAuthFailure.Rejected)]
    [InlineData(HttpStatusCode.UnprocessableEntity, "{}", SupabaseAuthFailure.Rejected)]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", SupabaseAuthFailure.RateLimited)]
    [InlineData(HttpStatusCode.BadGateway, "", SupabaseAuthFailure.Unavailable)]
    public async Task Password_grant_responses_are_classified_precisely(
        HttpStatusCode status,
        string body,
        SupabaseAuthFailure expected)
    {
        var service = new SupabaseAuthService(
            new HttpClient(new StaticHandler(status, body)),
            NullLogger<SupabaseAuthService>.Instance,
            Settings(ProjectUrl + "/auth/v1/", PublishableKey));
        var result = await service.SignInAsync(
            new SignInRequest { Email = "user@example.test", Password = Password },
            CancellationToken.None);
        Assert.Equal(expected, result.Failure);
    }

    [Fact]
    public void OAuth_and_refresh_mapping_is_unchanged()
    {
        // Google sign-in (PKCE exchange) and refresh keep their previous classification.
        Assert.Equal(SupabaseAuthFailure.InvalidCredentials,
            SupabaseAuthService.MapOAuthOrSignInFailure(HttpStatusCode.Unauthorized, null));
        Assert.Equal(SupabaseAuthFailure.InvalidCredentials,
            SupabaseAuthService.MapOAuthOrSignInFailure(HttpStatusCode.BadRequest, "flow_state_not_found"));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("  ", true)]
    [InlineData("https://isolated-ref.example", true)]
    [InlineData("https://isolated-ref.example/auth/v1", true)]
    [InlineData("https://shared-ref.example", false)]
    [InlineData("isolated-ref.example", false)]
    public void Project_comparison_uses_the_host(string? expected, bool same) =>
        Assert.Equal(same, SupabaseAuthService.IsSameSupabaseProject(new Uri(ProjectUrl + "/auth/v1/"), expected));

    private static SupabaseAuthSettings Settings(string authBase, string key) => new()
    {
        AuthBaseUri = new Uri(authBase),
        PublishableKey = key,
        AllowedOAuthRedirectUris = [SupabaseAuthSettings.DefaultAllowedRedirectUri],
        GoogleEnabled = true,
        ManualLinkingEnabled = false
    };

    private sealed record Problem(int Status, string? Code, string Title);

    private sealed class SignInApp : IAsyncDisposable
    {
        private readonly IHost _host;

        private SignInApp(IHost host, FakeSupabaseAuthProject supabase)
        {
            _host = host;
            Supabase = supabase;
            Client = host.GetTestClient();
        }

        public HttpClient Client { get; }
        public FakeSupabaseAuthProject Supabase { get; }

        public static async Task<SignInApp> StartAsync(string publishableKey = PublishableKey, string authPath = "/auth/v1/")
        {
            var supabase = new FakeSupabaseAuthProject();
            var service = new SupabaseAuthService(
                new HttpClient(supabase),
                NullLogger<SupabaseAuthService>.Instance,
                Settings(ProjectUrl + authPath, publishableKey));
            var host = await new HostBuilder()
                .ConfigureWebHost(web =>
                {
                    web.UseTestServer();
                    web.ConfigureServices(services =>
                    {
                        services.AddLogging();
                        services.AddSingleton<ISupabaseAuthService>(service);
                        services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
                    });
                    web.Configure(pipeline =>
                    {
                        pipeline.UseRouting();
                        pipeline.UseEndpoints(endpoints => endpoints.MapControllers());
                    });
                })
                .StartAsync();
            return new SignInApp(host, supabase);
        }

        public Task<HttpResponseMessage> SignInAsync(string email, string password, string? projectUrl) =>
            Client.PostAsJsonAsync("/api/auth/signin", new { email, password, supabaseProjectUrl = projectUrl });

        public async Task<Problem> ProblemAsync(HttpResponseMessage response)
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = document.RootElement;
            return new Problem(
                (int)response.StatusCode,
                root.TryGetProperty("code", out var code) ? code.GetString() : null,
                root.GetProperty("title").GetString()!);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _host.StopAsync();
            _host.Dispose();
        }
    }

    /// <summary>GoTrue-like answers for /token?grant_type=password, /signup and /logout.</summary>
    private sealed class FakeSupabaseAuthProject : HttpMessageHandler
    {
        public sealed record Account(Guid Id, string? Password, bool Confirmed, bool Banned, string? Role);

        public Dictionary<string, Account> Accounts { get; } = new(StringComparer.OrdinalIgnoreCase)
        {
            ["regular@example.test"] = new(Guid.NewGuid(), Password, true, false, "User"),
            ["dietitian@example.test"] = new(Guid.NewGuid(), Password, true, false, "Dietitian"),
            ["manager@example.test"] = new(Guid.NewGuid(), Password, true, false, "ClinicAdmin"),
            ["admin@example.test"] = new(Guid.NewGuid(), Password, true, false, "Admin"),
            ["noprofile@example.test"] = new(Guid.NewGuid(), Password, true, false, null),
            ["google-only@example.test"] = new(Guid.NewGuid(), null, true, false, "User"),
            ["unconfirmed@example.test"] = new(Guid.NewGuid(), Password, false, false, null),
            ["banned@example.test"] = new(Guid.NewGuid(), Password, true, true, "User"),
        };

        public bool Outage { get; set; }
        public int TokenCalls { get; private set; }
        public int SignUpCalls { get; private set; }
        public List<string> RevokedAccessTokens { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Outage)
            {
                return Respond(HttpStatusCode.BadGateway, "upstream error", json: false);
            }

            var path = request.RequestUri!.AbsolutePath;
            if (!path.StartsWith("/auth/v1/", StringComparison.Ordinal))
            {
                return Respond(HttpStatusCode.NotFound, "{\"message\":\"no Route matched with those values\"}");
            }

            if (!request.Headers.TryGetValues("apikey", out var keys) || keys.Single() != PublishableKey)
            {
                return Respond(HttpStatusCode.Unauthorized, "{\"message\":\"Invalid API key\"}");
            }

            if (path == "/auth/v1/logout")
            {
                RevokedAccessTokens.Add(request.Headers.Authorization?.Parameter ?? "");
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (path == "/auth/v1/signup")
            {
                SignUpCalls++;
                return Respond(HttpStatusCode.OK, "{\"id\":\"" + Guid.NewGuid() + "\"}");
            }

            TokenCalls++;
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var email = body.RootElement.GetProperty("email").GetString()!;
            var password = body.RootElement.GetProperty("password").GetString();
            if (!email.Equals(email.Trim().ToLowerInvariant(), StringComparison.Ordinal)
                || !Accounts.TryGetValue(email, out var account)
                || account.Password is null
                || account.Password != password)
            {
                // GoTrue answers unknown email, wrong password and password-less users identically.
                return Respond(HttpStatusCode.BadRequest,
                    "{\"code\":400,\"error_code\":\"invalid_credentials\",\"msg\":\"Invalid login credentials\"}");
            }

            if (!account.Confirmed)
            {
                return Respond(HttpStatusCode.BadRequest, "{\"code\":400,\"error_code\":\"email_not_confirmed\"}");
            }

            if (account.Banned)
            {
                return Respond(HttpStatusCode.BadRequest, "{\"code\":400,\"error_code\":\"user_banned\"}");
            }

            return Respond(HttpStatusCode.OK, JsonSerializer.Serialize(new
            {
                access_token = "access-" + Guid.NewGuid().ToString("N"),
                token_type = "bearer",
                expires_in = 3600,
                expires_at = 1_900_000_000L,
                refresh_token = "refresh-" + Guid.NewGuid().ToString("N"),
                user = new
                {
                    id = account.Id,
                    email,
                    app_metadata = new { provider = "email", role = account.Role },
                    user_metadata = new { full_name = "Tester" }
                }
            }));
        }

        private static HttpResponseMessage Respond(HttpStatusCode status, string body, bool json = true) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, json ? "application/json" : "text/plain") };
    }

    private sealed class StaticHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }
}
