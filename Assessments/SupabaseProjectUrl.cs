using SmartNutrition.Auth;

namespace SmartNutrition.Assessments;

// Resolves the Supabase project root for Storage calls. No secrets are returned.
public static class SupabaseProjectUrl
{
    public static bool TryResolve(IConfiguration configuration, out Uri url)
    {
        if (TryHttpsProjectRoot(configuration["Deletion:Privileged:ProjectUrl"], out url))
        {
            return true;
        }

        return TryHttpsProjectRoot(
            configuration[$"{SupabaseJwtSettings.SectionName}:Issuer"],
            out url);
    }

    public static bool TryHttpsProjectRoot(string? text, out Uri url)
    {
        url = null!;
        if (string.IsNullOrWhiteSpace(text)
            || !Uri.TryCreate(text.Trim(), UriKind.Absolute, out var parsed)
            || parsed.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        var builder = new UriBuilder(parsed.Scheme, parsed.Host, parsed.IsDefaultPort ? -1 : parsed.Port)
        {
            Path = "/"
        };
        url = builder.Uri;
        return true;
    }
}
