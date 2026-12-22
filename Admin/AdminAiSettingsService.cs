using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using SmartNutrition.Assistant;
using SmartNutrition.Clinics;
using SmartNutrition.Data;
using SmartNutrition.FoodAnalysis;

namespace SmartNutrition.Admin;

/// <summary>The two AI features an administrator can configure.</summary>
public static class AiFeatures
{
    public const string Assistant = "assistant";
    public const string FoodPhoto = "food-photo";
    public static readonly string[] All = [Assistant, FoodPhoto];

    /// <summary>PlatformSettings key prefix and audit resource id for a feature.</summary>
    internal static string KeyPrefix(string feature) => feature == Assistant ? "ai.assistant" : "ai.food_photo";
}

/// <summary>
/// FR-077 Part 10. The models and timeouts the application itself is configured with. The allowlist for a feature is
/// its configured model plus the optional <c>AllowedModels</c> list in that feature's configuration section
/// (NutritionAssistant / FoodPhotoAnalysis); nothing a client sends is ever added. Endpoints and API keys stay in
/// configuration and are never read here.
/// </summary>
public sealed class AiModelCatalog
{
    public const int MinTimeoutSeconds = 5;
    public const int MaxTimeoutSeconds = 60;
    public const string DefaultModel = "gpt-4o-mini";
    private static readonly Regex ModelName = new("^[A-Za-z0-9][A-Za-z0-9._:/-]{0,99}$", RegexOptions.CultureInvariant);

    private readonly NutritionAssistantOptions _assistant;
    private readonly FoodPhotoAnalysisOptions _food;

    public AiModelCatalog(IOptions<NutritionAssistantOptions> assistant, IOptions<FoodPhotoAnalysisOptions> food)
    {
        _assistant = assistant.Value;
        _food = food.Value;
    }

    /// <summary>The model a feature uses when no administrator choice is stored (as Program.cs configures the providers).</summary>
    public string ConfiguredModel(string feature) => feature == AiFeatures.Assistant
        ? FirstNonEmpty(_assistant.Model) ?? DefaultModel
        : FoodPhotoDefaults(_food, _assistant).Model.Trim();

    /// <summary>The timeout a feature uses when no administrator choice is stored. May lie outside 5-60 if so configured.</summary>
    public int ConfiguredTimeoutSeconds(string feature) => feature == AiFeatures.Assistant
        ? _assistant.TimeoutSeconds
        : FoodPhotoDefaults(_food, _assistant).TimeoutSeconds;

    public IReadOnlyList<string> AllowedModels(string feature)
    {
        var extra = feature == AiFeatures.Assistant ? _assistant.AllowedModels : _food.AllowedModels;
        return new[] { ConfiguredModel(feature) }
            .Concat(extra ?? [])
            .Where(model => !string.IsNullOrWhiteSpace(model) && ModelName.IsMatch(model.Trim()))
            .Select(model => model.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    public bool IsAllowed(string feature, string? model) =>
        model is not null && AllowedModels(feature).Contains(model, StringComparer.Ordinal);

    /// <summary>The food photo provider's model and timeout, falling back to the assistant's (FR-024 / FR-023).</summary>
    public static (string Model, int TimeoutSeconds) FoodPhotoDefaults(FoodPhotoAnalysisOptions food, NutritionAssistantOptions assistant)
    {
        // Exactly as Program.cs configured the provider before Part 10 (no trimming).
        var model = new[] { food.Model, assistant.Model }.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? DefaultModel;
        var timeout = food.TimeoutSeconds > 0 ? food.TimeoutSeconds : (assistant.TimeoutSeconds > 0 ? assistant.TimeoutSeconds : 60);
        return (model, timeout);
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
}

/// <summary>What an AI feature should do for one request. Null model or timeout: the configured value.</summary>
public sealed record AiFeatureRuntime(bool Enabled, string? Model, int? TimeoutSeconds)
{
    public static readonly AiFeatureRuntime Default = new(true, null, null);
}

public interface IAiRuntimeSettings
{
    /// <summary>The current settings for a feature, read per request so a change applies without a restart.</summary>
    Task<AiFeatureRuntime> GetAsync(string feature, CancellationToken cancellationToken);
}

/// <summary>
/// Reads the stored AI settings through the trusted backend login (PlatformSettings is admin-only under RLS). With no
/// stored value a feature keeps its configured behaviour. A stored model no longer in the allowlist, or a timeout
/// outside 5-60, is ignored in favour of the configured value. If the settings cannot be read, the feature is treated
/// as off (fail closed) so an administrator's "off" is never bypassed by a database outage.
/// </summary>
public sealed class AiRuntimeSettings : IAiRuntimeSettings
{
    private readonly ITrustedDatabase _trusted;
    private readonly AiModelCatalog _models;
    private readonly ILogger<AiRuntimeSettings> _logger;

    public AiRuntimeSettings(ITrustedDatabase trusted, AiModelCatalog models, ILogger<AiRuntimeSettings> logger)
    {
        _trusted = trusted;
        _models = models;
        _logger = logger;
    }

    public async Task<AiFeatureRuntime> GetAsync(string feature, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return AiFeatureRuntime.Default;
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var stored = await AdminAiSettingsService.LoadStoredAsync(scope.Db, feature, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return new AiFeatureRuntime(
                stored.Enabled ?? true,
                _models.IsAllowed(feature, stored.Model) ? stored.Model : null,
                stored.TimeoutSeconds is >= AiModelCatalog.MinTimeoutSeconds and <= AiModelCatalog.MaxTimeoutSeconds ? stored.TimeoutSeconds : null);
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException or InvalidOperationException)
        {
            _logger.LogWarning("AI settings for {Feature} could not be read; the feature is treated as off: {Reason}", feature, exception.GetType().Name);
            return new AiFeatureRuntime(false, null, null);
        }
    }
}

/// <summary>An administrator's settings for one feature. Every member is required except the two optional overrides.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AdminAiFeatureSettingsRequest
{
    public bool? Enabled { get; init; }

    /// <summary>One of the feature's allowed models; null uses the configured model.</summary>
    public string? Model { get; init; }

    /// <summary>5 to 60; null uses the configured timeout.</summary>
    public int? TimeoutSeconds { get; init; }
}

public sealed class AdminAiFeatureSettings
{
    public required string Feature { get; init; }
    public required bool Enabled { get; init; }

    /// <summary>Whether the server has provider credentials. The credentials themselves are never returned.</summary>
    public required bool ProviderConfigured { get; init; }

    public required string Model { get; init; }
    public required bool ModelOverridden { get; init; }
    public required string ConfiguredModel { get; init; }
    public required IReadOnlyList<string> AllowedModels { get; init; }
    public required int TimeoutSeconds { get; init; }
    public required bool TimeoutOverridden { get; init; }
    public required int ConfiguredTimeoutSeconds { get; init; }
    public int MinTimeoutSeconds => AiModelCatalog.MinTimeoutSeconds;
    public int MaxTimeoutSeconds => AiModelCatalog.MaxTimeoutSeconds;
    public DateTime? UpdatedAt { get; init; }
}

public sealed class AdminAiSettingsResponse
{
    public required AdminAiFeatureSettings Assistant { get; init; }
    public required AdminAiFeatureSettings FoodPhoto { get; init; }
}

/// <summary>
/// FR-077 Part 10: System Administrator AI settings. Only an active System Administrator (stored role Admin, account
/// Active) may read or change them. Values live in PlatformSettings under ai.assistant.* and ai.food_photo.*
/// (enabled, model, timeout_seconds); a missing value means "use the configuration". API keys, endpoints and other
/// credentials are never stored, read or returned here. Every change and its AdminAuditLog entry are saved in one
/// SaveChanges inside one transaction; if the audit entry cannot be written, nothing is kept.
/// </summary>
public sealed class AdminAiSettingsService
{
    public const string UpdateAction = "platform.ai.update";

    public static class Messages
    {
        public const string Forbidden = "Only an active System Administrator can manage AI settings.";
        public const string Invalid = "Check the AI settings.";
        public const string NotFound = "This AI feature was not found.";
        public const string Unavailable = "AI settings could not be changed right now. Nothing was changed. Try again shortly.";
        public const string ReadUnavailable = "AI settings are unavailable. Try again shortly.";
    }

    private readonly ITrustedDatabase _trusted;
    private readonly AdminAuditService _audit;
    private readonly AiModelCatalog _models;
    private readonly INutritionAssistantProvider _assistant;
    private readonly IFoodPhotoAnalysisProvider _foodPhoto;
    private readonly TimeProvider _clock;

    public AdminAiSettingsService(
        ITrustedDatabase trusted,
        AdminAuditService audit,
        AiModelCatalog models,
        INutritionAssistantProvider assistant,
        IFoodPhotoAnalysisProvider foodPhoto,
        TimeProvider clock)
    {
        _trusted = trusted;
        _audit = audit;
        _models = models;
        _assistant = assistant;
        _foodPhoto = foodPhoto;
        _clock = clock;
    }

    internal sealed record Stored(bool? Enabled, string? Model, int? TimeoutSeconds, DateTime? UpdatedAt, bool EnabledUnreadable);

    private static string Key(string feature, string name) => $"{AiFeatures.KeyPrefix(feature)}.{name}";

    internal static async Task<Stored> LoadStoredAsync(ApplicationDbContext db, string feature, CancellationToken cancellationToken)
    {
        var keys = new[] { Key(feature, "enabled"), Key(feature, "model"), Key(feature, "timeout_seconds") };
        var rows = await db.PlatformSettings.AsNoTracking()
            .Where(setting => keys.Contains(setting.SettingKey))
            .ToDictionaryAsync(setting => setting.SettingKey, StringComparer.Ordinal, cancellationToken);
        bool? enabled = null;
        var unreadable = false;
        if (rows.TryGetValue(keys[0], out var enabledRow))
        {
            if (enabledRow.SettingValue == "true") enabled = true;
            else if (enabledRow.SettingValue == "false") enabled = false;
            else
            {
                // An unreadable stored switch is treated as off rather than guessed.
                enabled = false;
                unreadable = true;
            }
        }

        int? timeout = rows.TryGetValue(keys[2], out var timeoutRow) && int.TryParse(timeoutRow.SettingValue, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seconds)
            ? seconds
            : null;
        var updated = rows.Count == 0 ? (DateTime?)null : rows.Values.Max(row => row.UpdatedAt);
        return new Stored(enabled, rows.TryGetValue(keys[1], out var modelRow) ? modelRow.SettingValue : null, timeout, updated, unreadable);
    }

    public async Task<ClinicManagementResult<AdminAiSettingsResponse>> GetAsync(Guid adminId, CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return ClinicManagementResult<AdminAiSettingsResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.ReadUnavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            if (!await AdminFoodCatalogService.IsActiveAdminAsync(scope.Db, adminId, cancellationToken))
            {
                await scope.CommitAsync(cancellationToken);
                return ClinicManagementResult<AdminAiSettingsResponse>.Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            var response = new AdminAiSettingsResponse
            {
                Assistant = Summary(AiFeatures.Assistant, await LoadStoredAsync(scope.Db, AiFeatures.Assistant, cancellationToken)),
                FoodPhoto = Summary(AiFeatures.FoodPhoto, await LoadStoredAsync(scope.Db, AiFeatures.FoodPhoto, cancellationToken)),
            };
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminAiSettingsResponse>.Ok(response);
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            return ClinicManagementResult<AdminAiSettingsResponse>.Fail(ClinicManagementOutcome.Unavailable, Messages.ReadUnavailable);
        }
    }

    /// <summary>Replaces one feature's settings. A null model or timeout removes the override (back to configuration).</summary>
    public async Task<ClinicManagementResult<AdminAiFeatureSettings>> UpdateAsync(
        AdminActor actor,
        string? feature,
        AdminAiFeatureSettingsRequest? request,
        CancellationToken cancellationToken)
    {
        if (!_trusted.IsConfigured)
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }

        try
        {
            await using var scope = await _trusted.BeginAsync(cancellationToken);
            var db = scope.Db;
            // The role is checked before the input, so a non-admin learns nothing from validation messages.
            if (!await AdminFoodCatalogService.IsActiveAdminAsync(db, actor.UserId, cancellationToken))
            {
                return Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden);
            }

            if (feature is null || !AiFeatures.All.Contains(feature, StringComparer.Ordinal))
            {
                return Fail(ClinicManagementOutcome.NotFound, Messages.NotFound);
            }

            var errors = Validate(feature, request);
            if (errors.Count > 0)
            {
                return Fail(ClinicManagementOutcome.Invalid, Messages.Invalid, errors);
            }

            var before = await LoadStoredAsync(db, feature, cancellationToken);
            var now = _clock.GetUtcNow().UtcDateTime;
            await SetAsync(db, Key(feature, "enabled"), request!.Enabled!.Value ? "true" : "false", now, cancellationToken);
            await SetAsync(db, Key(feature, "model"), request.Model, now, cancellationToken);
            await SetAsync(db, Key(feature, "timeout_seconds"), request.TimeoutSeconds?.ToString(System.Globalization.CultureInfo.InvariantCulture), now, cancellationToken);

            var audit = await _audit.RecordAsync(
                scope,
                actor,
                new AdminAuditEntryRequest(UpdateAction, DomainRules.AdminAudit.PlatformSetting, AiFeatures.KeyPrefix(feature), Snapshot(before.Enabled, before.Model, before.TimeoutSeconds), Snapshot(request.Enabled, request.Model, request.TimeoutSeconds)),
                cancellationToken);
            if (audit.Outcome != ClinicManagementOutcome.Ok)
            {
                // Never keep a change without its audit entry: the scope is disposed uncommitted.
                return audit.Outcome == ClinicManagementOutcome.Forbidden
                    ? Fail(ClinicManagementOutcome.Forbidden, Messages.Forbidden)
                    : Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
            }

            var stored = await LoadStoredAsync(db, feature, cancellationToken);
            await scope.CommitAsync(cancellationToken);
            return ClinicManagementResult<AdminAiFeatureSettings>.Ok(Summary(feature, stored));
        }
        catch (Exception exception) when (exception is UserDatabaseUnavailableException or NpgsqlException or TimeoutException or DbUpdateException
            or InvalidOperationException { InnerException: NpgsqlException })
        {
            return Fail(ClinicManagementOutcome.Unavailable, Messages.Unavailable);
        }
    }

    internal Dictionary<string, string[]> Validate(string feature, AdminAiFeatureSettingsRequest? request)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (request?.Enabled is null)
        {
            errors["enabled"] = ["Say whether the feature is on or off."];
        }

        // Exact names only: a model outside the allowlist (including one with extra spaces) is refused, not corrected.
        if (request?.Model is { } model && !_models.IsAllowed(feature, model))
        {
            errors["model"] = [$"Choose one of the allowed models: {string.Join(", ", _models.AllowedModels(feature))}."];
        }

        if (request?.TimeoutSeconds is { } seconds && (seconds < AiModelCatalog.MinTimeoutSeconds || seconds > AiModelCatalog.MaxTimeoutSeconds))
        {
            errors["timeoutSeconds"] = [$"Use a timeout from {AiModelCatalog.MinTimeoutSeconds} to {AiModelCatalog.MaxTimeoutSeconds} seconds."];
        }

        return errors;
    }

    private static async Task SetAsync(ApplicationDbContext db, string key, string? value, DateTime now, CancellationToken cancellationToken)
    {
        var row = await db.PlatformSettings.SingleOrDefaultAsync(setting => setting.SettingKey == key, cancellationToken);
        if (value is null)
        {
            if (row is not null) db.PlatformSettings.Remove(row);
            return;
        }

        if (row is null)
        {
            db.PlatformSettings.Add(new PlatformSetting { SettingKey = key, SettingValue = value, UpdatedAt = now });
        }
        else if (row.SettingValue != value)
        {
            row.SettingValue = value;
            row.UpdatedAt = now;
        }
    }

    private AdminAiFeatureSettings Summary(string feature, Stored stored)
    {
        var model = _models.IsAllowed(feature, stored.Model) ? stored.Model! : null;
        var timeout = stored.TimeoutSeconds is >= AiModelCatalog.MinTimeoutSeconds and <= AiModelCatalog.MaxTimeoutSeconds ? stored.TimeoutSeconds : null;
        return new AdminAiFeatureSettings
        {
            Feature = feature,
            Enabled = stored.Enabled ?? true,
            ProviderConfigured = feature == AiFeatures.Assistant ? _assistant.IsConfigured : _foodPhoto.IsConfigured,
            Model = model ?? _models.ConfiguredModel(feature),
            ModelOverridden = model is not null,
            ConfiguredModel = _models.ConfiguredModel(feature),
            AllowedModels = _models.AllowedModels(feature),
            TimeoutSeconds = timeout ?? _models.ConfiguredTimeoutSeconds(feature),
            TimeoutOverridden = timeout is not null,
            ConfiguredTimeoutSeconds = _models.ConfiguredTimeoutSeconds(feature),
            UpdatedAt = stored.UpdatedAt,
        };
    }

    private static JsonObject Snapshot(bool? enabled, string? model, int? timeoutSeconds) => new()
    {
        ["Enabled"] = enabled,
        ["Model"] = model,
        ["TimeoutSeconds"] = timeoutSeconds,
    };

    private static ClinicManagementResult<AdminAiFeatureSettings> Fail(
        ClinicManagementOutcome outcome,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        ClinicManagementResult<AdminAiFeatureSettings>.Fail(outcome, message, errors);
}
