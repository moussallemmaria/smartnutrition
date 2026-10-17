using System.Text.RegularExpressions;

namespace SmartNutrition.Data;

// Builds and checks private storage paths. A privileged API must use this
// instead of downloading a path supplied by the client.
public static class MediaPathGuard
{
    public const string BucketName = "nutrition-photos";

    private static readonly Regex OwnedPath = new(
        "^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/[A-Za-z0-9._-]{1,200}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string BuildOwnedPath(Guid ownerUserId, string fileName)
    {
        if (ownerUserId == Guid.Empty)
        {
            throw new ArgumentException("A media path requires the owning user.", nameof(ownerUserId));
        }

        if (string.IsNullOrWhiteSpace(fileName)
            || fileName.Contains('/')
            || fileName.Contains('\\')
            || fileName.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("The file name must be a single safe segment.", nameof(fileName));
        }

        var path = $"{ownerUserId:D}/{fileName}";
        return RequireOwnedPath(ownerUserId, path);
    }

    public static string RequireOwnedPath(Guid ownerUserId, string storagePath)
    {
        if (string.IsNullOrWhiteSpace(storagePath) || !OwnedPath.IsMatch(storagePath))
        {
            throw new InvalidOperationException("The storage path is not in the owner's folder.");
        }

        var folder = storagePath.Split('/')[0];
        if (!Guid.TryParse(folder, out var folderId) || folderId != ownerUserId)
        {
            throw new InvalidOperationException("The storage path belongs to a different user.");
        }

        return storagePath;
    }
}
