using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartNutrition.Data;

namespace SmartNutrition.Billing;

/// <summary>DI entry point for <see cref="PlanAccess.LoadAsync"/> with Development Premium options.</summary>
public sealed class PlanAccessLoader : IPlanAccessLoader
{
    private readonly IHostEnvironment _environment;
    private readonly DevelopmentPremiumOptions _options;
    private readonly ILogger<PlanAccessLoader> _logger;

    public PlanAccessLoader(
        IHostEnvironment environment,
        IOptions<DevelopmentPremiumOptions> options,
        ILogger<PlanAccessLoader> logger)
    {
        _environment = environment;
        _options = options.Value;
        _logger = logger;
    }

    public Task<PlanAccess> LoadAsync(
        ApplicationDbContext db,
        Guid userId,
        DateOnly today,
        CancellationToken cancellationToken) =>
        PlanAccess.LoadAsync(
            db,
            userId,
            today,
            cancellationToken,
            new DevelopmentPremiumGate(_environment.EnvironmentName, _options, _logger));
}

/// <summary>Pass-through loader with Development Premium disabled (unit tests).</summary>
public sealed class PassthroughPlanAccessLoader : IPlanAccessLoader
{
    public static PassthroughPlanAccessLoader Instance { get; } = new();

    public Task<PlanAccess> LoadAsync(
        ApplicationDbContext db,
        Guid userId,
        DateOnly today,
        CancellationToken cancellationToken) =>
        PlanAccess.LoadAsync(db, userId, today, cancellationToken);
}

/// <summary>Inputs for the Development Premium allowlist check inside <see cref="PlanAccess"/>.</summary>
public sealed class DevelopmentPremiumGate
{
    public DevelopmentPremiumGate(
        string environmentName,
        DevelopmentPremiumOptions options,
        ILogger? logger = null)
    {
        EnvironmentName = environmentName ?? string.Empty;
        Options = options ?? new DevelopmentPremiumOptions();
        Logger = logger;
    }

    public string EnvironmentName { get; }
    public DevelopmentPremiumOptions Options { get; }
    public ILogger? Logger { get; }
}
