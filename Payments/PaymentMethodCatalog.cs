using Microsoft.Extensions.Hosting;
using SmartNutrition.Auth;
using SmartNutrition.Data;

namespace SmartNutrition.Payments;

/// <summary>
/// FR-069 startup decision (BR-055): which method uses which provider. Built once from server
/// configuration and the host environment; an invalid or unsafe configuration stops the API.
/// </summary>
public sealed class PaymentMethodPlan
{
    private PaymentMethodPlan(IReadOnlyDictionary<string, string> providers) => Providers = providers;

    /// <summary>Enabled method (canonical spelling) to provider name. Disabled methods are absent.</summary>
    public IReadOnlyDictionary<string, string> Providers { get; }

    public bool UsesSimulated => Providers.Values.Contains(PaymentProviderNames.Simulated, StringComparer.Ordinal);

    /// <summary>Every method off: what any environment without a "Payments" section gets.</summary>
    public static PaymentMethodPlan AllDisabled { get; } = new(new Dictionary<string, string>(StringComparer.Ordinal));

    /// <exception cref="InvalidOperationException">The configuration is invalid or unsafe here.</exception>
    public static PaymentMethodPlan Resolve(IConfiguration configuration, IHostEnvironment environment)
    {
        var options = new PaymentOptions();
        configuration.GetSection(PaymentOptions.SectionName).Bind(options);

        var providers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, rawValue) in options.Methods)
        {
            var method = DomainRules.PaymentMethods.All.FirstOrDefault(
                item => string.Equals(item, key, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException(
                    $"Payments:Methods:{key} is not a payment method. Use Card, Whish or OMT.");
            var value = (rawValue ?? string.Empty).Trim();

            if (string.Equals(value, PaymentProviderNames.Disabled, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(value, PaymentProviderNames.Simulated, StringComparison.OrdinalIgnoreCase))
            {
                // Phase A has no real provider. Real OMT stays off until official merchant
                // documentation and a reliable verification method exist.
                throw new InvalidOperationException(
                    method == DomainRules.PaymentMethods.Omt
                        ? $"Payments:Methods:OMT cannot use '{value}'. Real OMT integration is disabled; use Simulated (isolated test only) or Disabled."
                        : $"Payments:Methods:{method} cannot use '{value}'. No real payment provider is available; use Simulated (isolated test only) or Disabled.");
            }

            providers[method] = PaymentProviderNames.Simulated;
        }

        var simulatorRequested = providers.Count > 0
            || options.Simulated.LatePaymentWindowEnabled
            || options.Simulated.ForceReversalFailure;
        if (simulatorRequested)
        {
            EnsureSimulatorAllowed(configuration, environment);
        }

        return providers.Count == 0 ? AllDisabled : new PaymentMethodPlan(providers);
    }

    /// <summary>
    /// The simulated provider (and its test switches) runs only in Fr060Isolated with every isolated
    /// connection check passing (oyfkgluxjnflnppkijyb only, shared project refused).
    /// </summary>
    public static void EnsureSimulatorAllowed(IConfiguration configuration, IHostEnvironment environment) =>
        EnsureSimulatorAllowed(configuration, environment, Fr075DisposableTestMode.ReadFlag());

    internal static void EnsureSimulatorAllowed(IConfiguration configuration, IHostEnvironment environment, string? disposableFlag)
    {
        // FR-075 disposable billing tests (test-only, off by default): the local marked database only.
        var disposable = Fr075DisposableTestMode.Evaluate(configuration, environment, disposableFlag);
        if (disposable.Requested)
        {
            if (!disposable.Ready)
            {
                throw new InvalidOperationException("The simulated payment provider refused FR-075 disposable test mode: " + disposable.FailureReason);
            }

            return;
        }

        if (!Fr060IsolatedEnvironment.IsActive(environment))
        {
            throw new InvalidOperationException(
                $"The simulated payment provider is allowed only in the {Fr060IsolatedEnvironment.EnvironmentName} environment "
                + $"(current: {environment.EnvironmentName}). Remove the Payments section or set every method to Disabled.");
        }

        var evaluation = Fr060IsolatedEnvironment.Evaluate(configuration, environment);
        if (!evaluation.Ready)
        {
            throw new InvalidOperationException(
                "The simulated payment provider needs a verified isolated environment: " + evaluation.FailureReason);
        }
    }
}

/// <summary>A method the user can choose (BR-055: only enabled methods are listed).</summary>
public sealed record PaymentMethodAvailability(
    string Method,
    string ProviderName,
    bool IsTest,
    string? TestLabel);

/// <summary>FR-069 method catalogue: enabled methods and their providers. No request can change it.</summary>
public sealed class PaymentMethodCatalog
{
    private readonly Dictionary<string, IPaymentProvider> _byMethod = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IPaymentProvider> _byName = new(StringComparer.Ordinal);

    /// <exception cref="InvalidOperationException">An enabled method has no registered provider supporting it.</exception>
    public PaymentMethodCatalog(PaymentMethodPlan plan, IEnumerable<IPaymentProvider> providers)
    {
        foreach (var provider in providers)
        {
            _byName[provider.Name] = provider;
        }

        var methods = new List<PaymentMethodAvailability>();
        foreach (var method in DomainRules.PaymentMethods.All)
        {
            if (!plan.Providers.TryGetValue(method, out var name))
            {
                continue;
            }

            if (!_byName.TryGetValue(name, out var provider)
                || !provider.SupportedMethods.Contains(method, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"Payment method {method} is enabled but provider {name} is not available for it.");
            }

            _byMethod[method] = provider;
            methods.Add(new PaymentMethodAvailability(
                method, provider.Name, provider.IsTest, provider.IsTest ? PaymentLabels.TestPayment : null));
        }

        EnabledMethods = methods;
    }

    /// <summary>In Card, Whish, OMT order. Empty when online payment is unavailable.</summary>
    public IReadOnlyList<PaymentMethodAvailability> EnabledMethods { get; }

    public bool IsEnabled(string method) => _byMethod.ContainsKey(method);

    /// <summary>The provider for a new attempt, or null when the method is off.</summary>
    public IPaymentProvider? ProviderFor(string method) => _byMethod.GetValueOrDefault(method);

    /// <summary>
    /// The provider of an existing payment, by <c>Payments.Provider</c>. For verifying and reversing
    /// attempts started earlier, even if their method has been turned off since.
    /// </summary>
    public IPaymentProvider? ProviderNamed(string? providerName) =>
        providerName is null ? null : _byName.GetValueOrDefault(providerName);

    /// <summary>False when no payment provider is registered: background payment work then has nothing to call.</summary>
    public bool HasProviders => _byName.Count > 0;
}
