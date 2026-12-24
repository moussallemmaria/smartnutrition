using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Xunit;
using Xunit.Abstractions;

namespace SmartNutrition.Tests;

// NFR-004 (2026-12-23): repository-wide endpoint authorization coverage. No database, no network.
// 1. Structural: every controller action is protected by [Authorize] (class or action) unless it is on the
//    explicit anonymous allow-list below. A new endpoint without [Authorize] fails this test.
// 2. Behavioural (defence in depth behind the [Authorize] middleware): every protected action, called
//    directly with an anonymous principal, answers 401 before it touches any service. Controllers are
//    created without running their constructors, so any service use before the identity check throws
//    and fails the test.
public sealed class EndpointAuthorizationCoverageTests
{
    private readonly ITestOutputHelper _output;

    public EndpointAuthorizationCoverageTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// The only endpoints that may be reached without signing in. Key: "Controller.Action".
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> AnonymousAllowList = new Dictionary<string, string>
    {
        ["AuthController.OAuthReadiness"] = "Sign-in readiness probe used before sign-in; returns no account data.",
        ["AuthController.SignUp"] = "Account creation; rate-limited (SupabaseAuthServiceExtensions.RateLimitPolicy).",
        ["AuthController.SignIn"] = "Password sign-in; rate-limited.",
        ["AuthController.Refresh"] = "Token refresh with a refresh token; rate-limited.",
        ["AuthController.SignOut"] = "Revokes the supplied refresh token; rate-limited.",
        ["AuthController.ExchangeOAuth"] = "OAuth code exchange after the provider redirect; rate-limited.",
        ["PaymentCallbacksController.*"] = "Provider callbacks; signature and age verified, never a payment result (BR-057).",
        ["SimulatedCheckoutController.*"] = "FR-069 simulated provider page; works only from the provider reference.",
        ["HomeController.*"] = "Static MVC web shell (Index, Privacy, Profile shell, Error); data comes from authorized APIs.",
    };

    /// <summary>
    /// Protected by [Authorize] (checked above) but answering before the identity check, for a reviewed reason.
    /// The middleware still refuses anonymous callers for these. Key: "Controller.Action".
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> IdentityCheckNotFirst = new Dictionary<string, string>
    {
        ["MealPlanController.GetSettings"] = "Static plan settings (MealPlanService.Settings()); no user data.",
        ["AdminAccountStatusController.Suspend"] = "Suspension gate (off by owner decision) answers 404 before the Admin check.",
        ["AdminAccountStatusController.Reactivate"] = "Suspension gate (off by owner decision) answers 404 before the Admin check.",
    };

    private static IEnumerable<Type> Controllers() =>
        typeof(SmartNutrition.Controllers.HomeController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract && type.IsPublic);

    private static IEnumerable<MethodInfo> Actions(Type controller) =>
        controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName
                && method.GetCustomAttribute<NonActionAttribute>() is null);

    private static bool IsAllowListed(Type controller, MethodInfo action) =>
        AnonymousAllowList.ContainsKey($"{controller.Name}.*")
        || AnonymousAllowList.ContainsKey($"{controller.Name}.{action.Name}");

    private static bool HasAuthorize(Type controller, MethodInfo action) =>
        controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Any()
        || action.GetCustomAttributes<AuthorizeAttribute>(inherit: true).Any();

    private static bool HasAllowAnonymous(Type controller, MethodInfo action) =>
        controller.GetCustomAttributes<AllowAnonymousAttribute>(inherit: true).Any()
        || action.GetCustomAttributes<AllowAnonymousAttribute>(inherit: true).Any();

    [Fact]
    public void Controller_discovery_finds_the_application_controllers()
    {
        var names = Controllers().Select(type => type.Name).ToHashSet();
        Assert.True(names.Count >= 55, $"Only {names.Count} controllers discovered.");
        Assert.Contains("AdminUsersController", names);
        Assert.Contains("ClinicManagementController", names);
        Assert.Contains("DietitianClientController", names);
        Assert.Contains("PaymentHistoryController", names);
    }

    [Fact]
    public void Every_action_requires_authorization_unless_explicitly_allow_listed()
    {
        var unprotected = new List<string>();
        var anonymousOutsideList = new List<string>();
        foreach (var controller in Controllers())
        {
            foreach (var action in Actions(controller))
            {
                var key = $"{controller.Name}.{action.Name}";
                if (HasAllowAnonymous(controller, action) && !IsAllowListed(controller, action))
                {
                    anonymousOutsideList.Add(key);
                }

                if (!HasAuthorize(controller, action) && !IsAllowListed(controller, action))
                {
                    unprotected.Add(key);
                }
            }
        }

        Assert.True(unprotected.Count == 0, "Actions without [Authorize]: " + string.Join(", ", unprotected));
        Assert.True(anonymousOutsideList.Count == 0, "[AllowAnonymous] outside the allow-list: " + string.Join(", ", anonymousOutsideList));
    }

    [Fact]
    public void Allow_list_entries_all_match_a_real_endpoint()
    {
        var all = Controllers()
            .SelectMany(controller => Actions(controller).Select(action => (controller, action)))
            .ToList();
        foreach (var entry in AnonymousAllowList.Keys.Concat(IdentityCheckNotFirst.Keys))
        {
            var parts = entry.Split('.');
            Assert.Contains(all, item => item.controller.Name == parts[0] && (parts[1] == "*" || item.action.Name == parts[1]));
        }
    }

    [Fact]
    public async Task Every_protected_action_refuses_an_anonymous_caller_with_401_before_using_services()
    {
        var failures = new List<string>();
        var checkedCount = 0;
        foreach (var controller in Controllers())
        {
            foreach (var action in Actions(controller))
            {
                if (IsAllowListed(controller, action) || HasAllowAnonymous(controller, action))
                {
                    continue;
                }

                var key = $"{controller.Name}.{action.Name}";
                if (IdentityCheckNotFirst.ContainsKey(key))
                {
                    Assert.True(HasAuthorize(controller, action), key + " must keep [Authorize].");
                    continue;
                }

                checkedCount++;
                try
                {
                    var instance = (ControllerBase)RuntimeHelpers.GetUninitializedObject(controller);
                    instance.ControllerContext = new ControllerContext
                    {
                        HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) },
                        RouteData = new RouteData(),
                        ActionDescriptor = new ControllerActionDescriptor(),
                    };
                    var arguments = action.GetParameters().Select(DefaultArgument).ToArray();
                    var result = await Unwrap(action.Invoke(instance, arguments));
                    var status = StatusOf(result);
                    if (status != StatusCodes.Status401Unauthorized)
                    {
                        failures.Add($"{key} → {(status?.ToString() ?? result?.GetType().Name ?? "null")}");
                    }
                }
                catch (Exception exception)
                {
                    var inner = exception is TargetInvocationException { InnerException: { } real } ? real : exception;
                    failures.Add($"{key} → threw {inner.GetType().Name}");
                }
            }
        }

        _output.WriteLine($"Protected actions checked: {checkedCount}");
        foreach (var failure in failures)
        {
            _output.WriteLine(failure);
        }

        Assert.True(checkedCount >= 150, $"Only {checkedCount} protected actions checked.");
        Assert.True(failures.Count == 0, $"{failures.Count} actions did not answer 401 to an anonymous caller first: " + string.Join("; ", failures));
    }

    private static object? DefaultArgument(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        if (type == typeof(CancellationToken))
        {
            return CancellationToken.None;
        }

        if (type == typeof(string))
        {
            return "x";
        }

        if (type.IsValueType)
        {
            return Activator.CreateInstance(type);
        }

        // Request bodies: an empty instance where possible, so a null-body check cannot answer first.
        if (type.GetConstructor(Type.EmptyTypes) is not null)
        {
            try
            {
                return Activator.CreateInstance(type);
            }
            catch
            {
                return RuntimeHelpers.GetUninitializedObject(type);
            }
        }

        return type.IsAbstract || type.IsInterface ? null : RuntimeHelpers.GetUninitializedObject(type);
    }

    private static async Task<object?> Unwrap(object? returned)
    {
        if (returned is Task task)
        {
            await task;
            var resultProperty = task.GetType().GetProperty("Result");
            return resultProperty?.GetValue(task);
        }

        return returned;
    }

    private static int? StatusOf(object? result) => result switch
    {
        IStatusCodeActionResult statusResult => statusResult.StatusCode,
        IConvertToActionResult convertible => (convertible.Convert() as IStatusCodeActionResult)?.StatusCode,
        _ => null,
    };
}
