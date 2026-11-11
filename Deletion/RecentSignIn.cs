using System.Text;
using System.Text.Json;

namespace SmartNutrition.Deletion;

// Reads the iat claim from an access token that JwtBearer has already accepted.
// The password is never read here. A missing or old iat means the caller must sign in again.
public static class RecentSignIn
{
    public static DateTimeOffset? ReadIssuedAt(string? authorizationHeader)
    {
        if (string.IsNullOrWhiteSpace(authorizationHeader))
        {
            return null;
        }

        const string prefix = "Bearer ";
        if (!authorizationHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = authorizationHeader[prefix.Length..].Trim();
        var parts = token.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            var padding = (4 - payload.Length % 4) % 4;
            payload = payload.PadRight(payload.Length + padding, '=');
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            if (!document.RootElement.TryGetProperty("iat", out var iat))
            {
                return null;
            }

            long seconds = iat.ValueKind == JsonValueKind.Number
                ? iat.GetInt64()
                : long.Parse(iat.GetString() ?? "", System.Globalization.CultureInfo.InvariantCulture);
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
