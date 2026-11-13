using System.Net;
using System.Text;
using System.Text.Json;
using SmartNutrition.Auth;

namespace SmartNutrition.Deletion;

// Rejects the Expo publishable key. The admin key is never read from appsettings.json.
public static class PrivilegedDeletionKey
{
    public static bool IsServerAdminKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var trimmed = key.Trim();
        return trimmed.Length >= 20 && !SupabaseAuthSettings.IsPublishableKey(trimmed);
    }
}

public sealed class UnconfiguredSupabaseAuthDeletion : IUserAuthCleanup
{
    public Task DeleteAsync(Guid userId, CancellationToken cancellationToken) =>
        throw new DeletionStepException("auth_admin_not_configured");
}

public sealed class UnconfiguredSupabaseStorageDeletion : IUserStorageCleanup
{
    public Task DeletePrefixAsync(
        Guid userId,
        IReadOnlyCollection<string> objectPaths,
        CancellationToken cancellationToken) =>
        throw new DeletionStepException("storage_admin_not_configured");
}

// Server-only Auth admin delete. 404 is success so a retry can continue.
public sealed class SupabaseAuthUserDeleter : IUserAuthCleanup
{
    private readonly HttpMessageHandler _handler;
    private readonly Uri _projectUrl;
    private readonly string _adminKey;

    public SupabaseAuthUserDeleter(HttpMessageHandler handler, Uri projectUrl, string adminKey)
    {
        if (handler is null || !PrivilegedDeletionKey.IsServerAdminKey(adminKey) || projectUrl?.Scheme != Uri.UriSchemeHttps)
        {
            throw new DeletionStepException("auth_admin_not_configured");
        }

        _handler = handler;
        _projectUrl = projectUrl;
        _adminKey = adminKey;
    }

    public async Task DeleteAsync(Guid userId, CancellationToken cancellationToken)
    {
        var url = new Uri(_projectUrl, "auth/v1/admin/users/" + userId);
        using var request = new HttpRequestMessage(HttpMethod.Delete, url);
        request.Headers.TryAddWithoutValidation("apikey", _adminKey);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _adminKey);
        using var client = new HttpClient(_handler, disposeHandler: false);
        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent or HttpStatusCode.NotFound)
        {
            return;
        }

        throw new DeletionStepException("auth_delete_failed");
    }
}

// Deletes objects only inside nutrition-photos/{userId}/. It does not list another user's folder.
public sealed class SupabaseStorageObjectDeleter : IUserStorageCleanup
{
    public const string Bucket = "nutrition-photos";

    private readonly HttpMessageHandler _handler;
    private readonly Uri _projectUrl;
    private readonly string _adminKey;

    public SupabaseStorageObjectDeleter(HttpMessageHandler handler, Uri projectUrl, string adminKey)
    {
        if (handler is null || !PrivilegedDeletionKey.IsServerAdminKey(adminKey) || projectUrl?.Scheme != Uri.UriSchemeHttps)
        {
            throw new DeletionStepException("storage_admin_not_configured");
        }

        _handler = handler;
        _projectUrl = projectUrl;
        _adminKey = adminKey;
    }

    public async Task DeletePrefixAsync(
        Guid userId,
        IReadOnlyCollection<string> objectPaths,
        CancellationToken cancellationToken)
    {
        var prefix = userId + "/";
        using var client = new HttpClient(_handler, disposeHandler: false);
        foreach (var path in objectPaths)
        {
            if (!path.StartsWith(prefix, StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal))
            {
                throw new DeletionStepException("storage_path_rejected");
            }

            var url = new Uri(_projectUrl, "storage/v1/object/" + Bucket + "/" + path);
            using var request = new HttpRequestMessage(HttpMethod.Delete, url);
            request.Headers.TryAddWithoutValidation("apikey", _adminKey);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _adminKey);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.NoContent or HttpStatusCode.NotFound))
            {
                throw new DeletionStepException("storage_delete_failed");
            }
        }
    }

    public async Task DeleteUserFolderAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rootPrefix = userId + "/";
        using var client = new HttpClient(_handler, disposeHandler: false);
        var prefixes = new Queue<string>();
        prefixes.Enqueue(rootPrefix);
        var pages = 0;
        // Safety bound only; listing continues until each prefix returns a short page.
        const int maxPages = 100_000;

        while (prefixes.Count > 0)
        {
            var prefix = prefixes.Dequeue();
            for (var offset = 0; ; offset += 100)
            {
                if (++pages > maxPages)
                {
                    throw new DeletionStepException("storage_delete_failed");
                }

                using var request = new HttpRequestMessage(
                    HttpMethod.Post,
                    new Uri(_projectUrl, "storage/v1/object/list/" + Bucket));
                request.Headers.TryAddWithoutValidation("apikey", _adminKey);
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _adminKey);
                request.Content = new StringContent(
                    JsonSerializer.Serialize(new { prefix, limit = 100, offset }),
                    Encoding.UTF8,
                    "application/json");
                using var response = await client.SendAsync(request, cancellationToken);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    break;
                }

                if (response.StatusCode != HttpStatusCode.OK)
                {
                    throw new DeletionStepException("storage_delete_failed");
                }

                var names = ReadObjectNames(await response.Content.ReadAsStringAsync(cancellationToken));
                foreach (var name in names)
                {
                    if (name.Contains("..", StringComparison.Ordinal))
                    {
                        throw new DeletionStepException("storage_path_rejected");
                    }

                    // Nested relative paths are owned objects. Trailing '/' is a folder to list.
                    if (name.EndsWith("/", StringComparison.Ordinal))
                    {
                        prefixes.Enqueue(prefix + name);
                        continue;
                    }

                    await DeletePrefixAsync(userId, [prefix + name], cancellationToken);
                }

                if (names.Count < 100)
                {
                    break;
                }
            }
        }
    }

    private static List<string> ReadObjectNames(string json)
    {
        var names = new List<string>();
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return names;
        }

        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } value)
            {
                names.Add(value);
            }
        }

        return names;
    }
}
