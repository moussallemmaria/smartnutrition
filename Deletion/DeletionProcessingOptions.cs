namespace SmartNutrition.Deletion;

public sealed class DeletionProcessingOptions
{
    public const string SectionName = "Deletion";

    // Keep false in shared/default config. Enable only in DeletionIsolated after host checks.
    public bool PermanentProcessingEnabled { get; set; }

    // Exact isolated Supabase host, e.g. abcd1234.supabase.co. Required when processing is enabled.
    public string? IsolatedProjectHost { get; set; }
}

public sealed class ConfigurationDeletionProcessingGate : IDeletionProcessingGate
{
    private readonly DeletionProcessingOptions _options;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;

    public ConfigurationDeletionProcessingGate(
        Microsoft.Extensions.Options.IOptions<DeletionProcessingOptions> options,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        _options = options.Value;
        _configuration = configuration;
        _environment = environment;
    }

    public bool PermanentProcessingEnabled
    {
        get
        {
            if (!DeletionInventory.AllowsPermanentProcessing(_options.PermanentProcessingEnabled))
            {
                return false;
            }

            var identity = DeletionHostIdentity.Evaluate(
                permanentProcessingEnabled: true,
                _environment.EnvironmentName,
                _options.IsolatedProjectHost ?? _configuration["Deletion:IsolatedProjectHost"],
                _configuration.GetConnectionString("DefaultConnection"),
                _configuration[$"{Auth.SupabaseJwtSettings.SectionName}:Issuer"],
                _configuration["Deletion:Privileged:ProjectUrl"]);
            return identity.Succeeded;
        }
    }
}

public sealed class DisabledDeletionStepExecutor : IDeletionStepExecutor
{
    public Task ExecuteAsync(string step, DeletionWorkItem item, CancellationToken cancellationToken) =>
        throw new DeletionStepException("permanent_deletion_disabled");
}
