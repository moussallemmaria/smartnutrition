using System.Net;
using System.Text.Json;

namespace SmartNutrition.Assistant;

/// <summary>
/// Sanitized upstream failure fields for FR-023 diagnostics. Never carries
/// response bodies, API keys, or user content.
/// </summary>
public readonly record struct NutritionAssistantUpstreamError(
    int StatusCode,
    string? Type,
    string? Code);

public static class NutritionAssistantUpstreamErrorParser
{
    public static NutritionAssistantUpstreamError Parse(HttpStatusCode statusCode, string? responseBody)
    {
        string? type = null;
        string? code = null;
        if (!string.IsNullOrWhiteSpace(responseBody))
        {
            try
            {
                using var document = JsonDocument.Parse(responseBody);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("error", out var error)
                    && error.ValueKind == JsonValueKind.Object)
                {
                    type = ReadOptionalString(error, "type");
                    code = ReadOptionalString(error, "code");
                }
            }
            catch (JsonException)
            {
                // Body was not JSON; leave type/code null. Do not keep the body.
            }
        }

        return new NutritionAssistantUpstreamError((int)statusCode, type, code);
    }

    private static string? ReadOptionalString(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => NullIfWhiteSpace(value.GetString()),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => null,
            _ => null
        };
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
