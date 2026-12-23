using System.Text;
using System.Text.Json;

namespace SmartNutrition.Auth;

// Settings for calling Supabase Auth on behalf of sign-up and sign-in requests.
//
// Authentication:SupabaseJwt:Issuer
//     Reused as the Supabase Auth base URL, for example https://<ref>.supabase.co/auth/v1.
// Authentication:SupabaseAuth:PublishableKey
//     The project's publishable key (sb_publishable_...) or legacy anon key.
//     Secret keys (sb_secret_...) and service_role keys are rejected at startup.
//     The key is sent only from this server to Supabase and is never returned to clients.
// Authentication:SupabaseAuth:OAuth:GoogleEnabled
//     Optional. Unset: follow the Auth project's live Google provider status
//     (GET /auth/v1/settings). false: keep Google off on this API. true: same as unset;
//     it can never show Google when the Auth project reports the provider disabled.
// Authentication:SupabaseAuth:OAuth:ManualLinkingEnabled
//     Operator-certified manual-linking policy. Does not change the Supabase Dashboard.
//     Apple Sign-In is out of product scope and is not supported.
public sealed class SupabaseAuthSettings
{
    public const string SectionName = "Authentication:SupabaseAuth";
    public const string PublishableKeyName = SectionName + ":PublishableKey";
    public const string DefaultAllowedRedirectUri = "smartnutrition://auth/callback";

    private const string PublishablePrefix = "sb_publishable_";
    private const string SecretPrefix = "sb_secret_";

    public required Uri AuthBaseUri { get; init; }
    public required string PublishableKey { get; init; }
    public required IReadOnlyList<string> AllowedOAuthRedirectUris { get; init; }
    /// <summary>null = follow the Auth project; false = forced off on this API.</summary>
    public required bool? GoogleEnabled { get; init; }
    /// <summary>
    /// Operator certifies that Supabase Dashboard Manual Linking (beta) is enabled.
    /// Does not disable automatic same-email linking (Supabase has no such setting).
    /// </summary>
    public required bool ManualLinkingEnabled { get; init; }

    public bool PolicyReadyForManualLinking => ManualLinkingEnabled;

    public bool IsProviderEnabled(string provider) =>
        provider.Equals("google", StringComparison.OrdinalIgnoreCase) && GoogleEnabled != false;

    public bool IsAllowedRedirectUri(string? redirectUri)
    {
        if (string.IsNullOrWhiteSpace(redirectUri))
        {
            return false;
        }

        var candidate = redirectUri.Trim();
        return AllowedOAuthRedirectUris.Any(allowed =>
            string.Equals(allowed, candidate, StringComparison.Ordinal));
    }

    // Returns null when the publishable key is not configured, so the rest of
    // the site can still start. Throws when a configured value is unsafe.
    public static SupabaseAuthSettings? FromConfiguration(IConfiguration configuration)
    {
        var key = configuration[PublishableKeyName];
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        key = key.Trim();
        if (!IsPublishableKey(key))
        {
            throw new InvalidOperationException(
                $"{PublishableKeyName} must be a publishable or anon key. Secret and service_role keys are not accepted.");
        }

        var issuer = configuration[$"{SupabaseJwtSettings.SectionName}:Issuer"];
        if (string.IsNullOrWhiteSpace(issuer)
            || !Uri.TryCreate(issuer.TrimEnd('/') + "/", UriKind.Absolute, out var baseUri)
            || baseUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                $"{SupabaseJwtSettings.SectionName}:Issuer must be an absolute https URL to call Supabase Auth.");
        }

        var allowed = configuration.GetSection($"{SectionName}:AllowedOAuthRedirectUris")
            .GetChildren()
            .Select(c => c.Value?.Trim())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (allowed.Count == 0)
        {
            allowed.Add(DefaultAllowedRedirectUri);
        }

        return new SupabaseAuthSettings
        {
            AuthBaseUri = baseUri,
            PublishableKey = key,
            AllowedOAuthRedirectUris = allowed,
            GoogleEnabled = configuration.GetValue<bool?>($"{SectionName}:OAuth:GoogleEnabled"),
            ManualLinkingEnabled = configuration.GetValue($"{SectionName}:OAuth:ManualLinkingEnabled", false)
        };
    }

    public static bool IsPublishableKey(string key)
    {
        if (key.StartsWith(SecretPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        if (key.StartsWith(PublishablePrefix, StringComparison.Ordinal))
        {
            return key.Length > PublishablePrefix.Length;
        }

        return string.Equals(ReadLegacyKeyRole(key), "anon", StringComparison.Ordinal);
    }

    private static string? ReadLegacyKeyRole(string key)
    {
        var parts = key.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("role", out var role)
                && role.ValueKind == JsonValueKind.String
                    ? role.GetString()
                    : null;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
