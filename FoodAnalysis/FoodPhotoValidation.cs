namespace SmartNutrition.FoodAnalysis;

public enum FoodPhotoInvalidReason
{
    None,
    EmptyFile,
    TooLarge,
    UnsupportedType,
    ContentMismatch
}

/// <summary>
/// Same image rules as body photos (JPEG/PNG/WebP, 5 MiB) without a body-view requirement.
/// </summary>
public static class FoodPhotoValidation
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public static bool TryValidate(
        string? contentType,
        string? fileName,
        ReadOnlySpan<byte> content,
        out string normalizedContentType,
        out string safeFileName,
        out FoodPhotoInvalidReason reason)
    {
        normalizedContentType = string.Empty;
        safeFileName = string.Empty;
        reason = FoodPhotoInvalidReason.None;

        if (content.Length == 0)
        {
            reason = FoodPhotoInvalidReason.EmptyFile;
            return false;
        }

        if (content.Length > MaxBytes)
        {
            reason = FoodPhotoInvalidReason.TooLarge;
            return false;
        }

        if (!TryMapType(contentType, Path.GetExtension(fileName ?? string.Empty), out var mappedType, out var mappedExtension))
        {
            reason = FoodPhotoInvalidReason.UnsupportedType;
            return false;
        }

        if (!MatchesMagic(mappedType, content))
        {
            reason = FoodPhotoInvalidReason.ContentMismatch;
            return false;
        }

        normalizedContentType = mappedType;
        safeFileName = $"food-{Guid.NewGuid():N}{mappedExtension}";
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
        var ext = extension.Trim().ToLowerInvariant();

        if (type.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase)
            || type.Equals("image/jpg", StringComparison.OrdinalIgnoreCase)
            || ext is ".jpg" or ".jpeg")
        {
            mappedType = "image/jpeg";
            mappedExtension = ".jpg";
            return true;
        }

        if (type.Equals("image/png", StringComparison.OrdinalIgnoreCase) || ext == ".png")
        {
            mappedType = "image/png";
            mappedExtension = ".png";
            return true;
        }

        if (type.Equals("image/webp", StringComparison.OrdinalIgnoreCase) || ext == ".webp")
        {
            mappedType = "image/webp";
            mappedExtension = ".webp";
            return true;
        }

        return false;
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
                && content[3] == 0x47;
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
