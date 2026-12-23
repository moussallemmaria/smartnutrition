using SmartNutrition.Data;

namespace SmartNutrition.Assessments;

public enum BodyPhotoInvalidReason
{
    None,
    InvalidView,
    EmptyFile,
    TooLarge,
    UnsupportedType,
    ContentMismatch
}

public static class BodyPhotoValidation
{
    public const int MaxBytes = 5 * 1024 * 1024;

    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };

    public static bool TryValidate(
        string? view,
        string? contentType,
        string? fileName,
        ReadOnlySpan<byte> content,
        out string normalizedView,
        out string normalizedContentType,
        out string safeFileName,
        out BodyPhotoInvalidReason reason)
    {
        normalizedView = string.Empty;
        normalizedContentType = string.Empty;
        safeFileName = string.Empty;
        reason = BodyPhotoInvalidReason.None;

        if (string.IsNullOrWhiteSpace(view)
            || !DomainRules.BodyViews.All.Contains(view, StringComparer.Ordinal))
        {
            reason = BodyPhotoInvalidReason.InvalidView;
            return false;
        }

        if (content.Length == 0)
        {
            reason = BodyPhotoInvalidReason.EmptyFile;
            return false;
        }

        if (content.Length > MaxBytes)
        {
            reason = BodyPhotoInvalidReason.TooLarge;
            return false;
        }

        var extension = Path.GetExtension(fileName ?? string.Empty);
        if (!TryMapType(contentType, extension, out var mappedType, out var mappedExtension))
        {
            reason = BodyPhotoInvalidReason.UnsupportedType;
            return false;
        }

        if (!MatchesMagic(mappedType, content))
        {
            reason = BodyPhotoInvalidReason.ContentMismatch;
            return false;
        }

        normalizedView = view;
        normalizedContentType = mappedType;
        safeFileName = $"{view.ToLowerInvariant()}-{Guid.NewGuid():N}{mappedExtension}";
        return true;
    }

    private static bool TryMapType(
        string? contentType,
        string extension,
        out string mappedType,
        out string mappedExtension)
    {
        mappedType = string.Empty;
        mappedExtension = string.Empty;

        var type = (contentType ?? string.Empty).Split(';')[0].Trim();
        if (string.IsNullOrWhiteSpace(type) || !AllowedContentTypes.Contains(type))
        {
            return false;
        }

        mappedExtension = extension.ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" when type.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase) => ".jpg",
            ".png" when type.Equals("image/png", StringComparison.OrdinalIgnoreCase) => ".png",
            ".webp" when type.Equals("image/webp", StringComparison.OrdinalIgnoreCase) => ".webp",
            _ => string.Empty
        };

        if (mappedExtension.Length == 0)
        {
            return false;
        }

        mappedType = type.ToLowerInvariant();
        return true;
    }

    // FR-006. Content type of stored bytes from their signature (JPEG, PNG or WebP), else null.
    public static string? DetectContentType(ReadOnlySpan<byte> content)
    {
        foreach (var type in new[] { "image/jpeg", "image/png", "image/webp" })
        {
            if (MatchesMagic(type, content))
            {
                return type;
            }
        }

        return null;
    }

    private static bool MatchesMagic(string contentType, ReadOnlySpan<byte> content)
    {
        if (contentType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase))
        {
            return content.Length >= 3
                && content[0] == 0xFF
                && content[1] == 0xD8
                && content[2] == 0xFF;
        }

        if (contentType.Equals("image/png", StringComparison.OrdinalIgnoreCase))
        {
            return content.Length >= 8
                && content[0] == 0x89
                && content[1] == 0x50
                && content[2] == 0x4E
                && content[3] == 0x47
                && content[4] == 0x0D
                && content[5] == 0x0A
                && content[6] == 0x1A
                && content[7] == 0x0A;
        }

        if (contentType.Equals("image/webp", StringComparison.OrdinalIgnoreCase))
        {
            return content.Length >= 12
                && content[0] == (byte)'R'
                && content[1] == (byte)'I'
                && content[2] == (byte)'F'
                && content[3] == (byte)'F'
                && content[8] == (byte)'W'
                && content[9] == (byte)'E'
                && content[10] == (byte)'B'
                && content[11] == (byte)'P';
        }

        return false;
    }
}
