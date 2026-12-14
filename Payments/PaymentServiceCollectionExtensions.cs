using Microsoft.Extensions.Hosting;

namespace SmartNutrition.Payments;

public static class PaymentServiceCollectionExtensions
{
    /// <summary>
    /// FR-069 registration. Validates the "Payments" section against the host environment first and
    /// throws (stopping startup) if it is unsafe. The simulated provider is registered only when the
    /// plan uses it, which <see cref="PaymentMethodPlan.Resolve"/> allows only in verified Fr060Isolated.
    /// Without a "Payments" section every method is off and no provider is registered.
    /// </summary>
    public static PaymentMethodPlan AddSmartNutritionPayments(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var plan = PaymentMethodPlan.Resolve(configuration, environment);
        services.Configure<PaymentOptions>(configuration.GetSection(PaymentOptions.SectionName));
        services.AddSingleton(plan);

        if (plan.UsesSimulated)
        {
            // One instance per API start: its instance ID and signing key live as long as the process.
            services.AddSingleton<SimulatedPaymentProvider>();
            services.AddSingleton<IPaymentProvider>(provider => provider.GetRequiredService<SimulatedPaymentProvider>());
        }

        services.AddSingleton(provider => new PaymentMethodCatalog(
            provider.GetRequiredService<PaymentMethodPlan>(),
            provider.GetServices<IPaymentProvider>()));
        return plan;
    }
}
