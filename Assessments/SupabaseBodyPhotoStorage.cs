using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SmartNutrition.Data;

namespace SmartNutrition.Assessments;

// Uploads with the signed-in user's JWT so Storage RLS keeps objects under auth.uid().
public sealed class SupabaseBodyPhotoStorage : IBodyPhotoStorage
{
    public const int DefaultSignedUrlSeconds = 900;

    private readonly HttpMessageHandler _handler;
    private readonly Uri _projectUrl;

    public SupabaseBodyPhotoStorage(HttpMessageHandler handler, Uri projectUrl)
    {
        if (handler is null || projectUrl?.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("A https Supabase project URL is required.");
        }

        _handler = handler;
        _projectUrl = projectUrl.AbsoluteUri.EndsWith('/')
            ? projectUrl
            : new Uri(projectUrl.AbsoluteUri + "/");
    }

    public async Task<BodyPhotoStorageResult> UploadAsync(
        Guid userId,
        string accessToken,
        string safeFileName,
        string contentType,
        Stream content,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return new BodyPhotoStorageResult(BodyPhotoStorageStatus.Rejected, FailureCode: "missing_access_token");
        }

        string path;
        try
        {
            path = MediaPathGuard.BuildOwnedPath(userId, safeFileName);
        }
        catch (Exception)
        {
            return new BodyPhotoStorageResult(BodyPhotoStorageStatus.Rejected, FailureCode: "invalid_storage_path");
        }

        var url = new Uri(
            _projectUrl,
            $"storage/v1/object/{MediaPathGuard.BucketName}/{path}");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + accessToken);
            request.Headers.TryAddWithoutValidation("x-upsert", "false");
            request.Content = new StreamContent(content);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);

            using var client = new HttpClient(_handler, disposeHandler: false);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, StoragePath: path);
            }

            return new BodyPhotoStorageResult(
                BodyPhotoStorageStatus.Unavailable,
                FailureCode: "storage_unavailable");
        }
        catch (HttpRequestException)
        {
            return new BodyPhotoStorageResult(
                BodyPhotoStorageStatus.Unavailable,
                FailureCode: "storage_unavailable");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new BodyPhotoStorageResult(
                BodyPhotoStorageStatus.Unavailable,
                FailureCode: "storage_unavailable");
        }
    }

    public async Task<BodyPhotoStorageResult> DeleteAsync(
        Guid userId,
        string accessToken,
        string storagePath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return new BodyPhotoStorageResult(BodyPhotoStorageStatus.Rejected, FailureCode: "missing_access_token");
        }

        string path;
        try
        {
            path = MediaPathGuard.RequireOwnedPath(userId, storagePath);
        }
        catch (Exception)
        {
            return new BodyPhotoStorageResult(BodyPhotoStorageStatus.Rejected, FailureCode: "invalid_storage_path");
        }

        var url = new Uri(
            _projectUrl,
            $"storage/v1/object/{MediaPathGuard.BucketName}/{path}");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, url);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + accessToken);
            using var client = new HttpClient(_handler, disposeHandler: false);
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return new BodyPhotoStorageResult(BodyPhotoStorageStatus.Success, StoragePath: path);
            }

            return new BodyPhotoStorageResult(
                BodyPhotoStorageStatus.Unavailable,
                FailureCode: "storage_delete_failed");
        }
        catch (HttpRequestException)
        {
            return new BodyPhotoStorageResult(
                BodyPhotoStorageStatus.Unavailable,
                FailureCode: "storage_delete_failed");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new BodyPhotoStorageResult(
                BodyPhotoStorageStatus.Unavailable,
                FailureCode: "storage_delete_failed");
        }
    }

    // FR-006. Authenticated download of the caller's own object; the path must sit under userId/.
    public async Task<BodyPhotoDownloadResult> DownloadAsync(
        Guid userId,
        string accessToken,
        string storagePath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return new BodyPhotoDownloadResult(BodyPhotoStorageStatus.Rejected, FailureCode: "missing_access_token");
        }

        string path;
        try
        {
            path = MediaPathGuard.RequireOwnedPath(userId, storagePath);
        }
        catch (Exception)
        {
            return new BodyPhotoDownloadResult(BodyPhotoStorageStatus.Rejected, FailureCode: "invalid_storage_path");
        }

        var url = new Uri(
            _projectUrl,
            $"storage/v1/object/authenticated/{MediaPathGuard.BucketName}/{path}");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + accessToken);
            using var client = new HttpClient(_handler, disposeHandler: false);
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new BodyPhotoDownloadResult(BodyPhotoStorageStatus.Unavailable, FailureCode: "storage_download_failed");
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return bytes.Length is > 0 and <= BodyPhotoValidation.MaxBytes
                ? new BodyPhotoDownloadResult(BodyPhotoStorageStatus.Success, Content: bytes)
                : new BodyPhotoDownloadResult(BodyPhotoStorageStatus.Rejected, FailureCode: "invalid_object_size");
        }
        catch (HttpRequestException)
        {
            return new BodyPhotoDownloadResult(BodyPhotoStorageStatus.Unavailable, FailureCode: "storage_download_failed");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new BodyPhotoDownloadResult(BodyPhotoStorageStatus.Unavailable, FailureCode: "storage_download_failed");
        }
    }

    public async Task<BodyPhotoSignedUrlResult> CreateSignedUrlAsync(
        Guid userId,
        string accessToken,
        string storagePath,
        int expiresInSeconds,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Rejected,
                FailureCode: "missing_access_token");
        }

        if (expiresInSeconds < 60 || expiresInSeconds > 3600)
        {
            return new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Rejected,
                FailureCode: "invalid_expiry");
        }

        string path;
        try
        {
            path = MediaPathGuard.RequireOwnedPath(userId, storagePath);
        }
        catch (Exception)
        {
            return new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Rejected,
                FailureCode: "invalid_storage_path");
        }

        var url = new Uri(
            _projectUrl,
            $"storage/v1/object/sign/{MediaPathGuard.BucketName}/{path}");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + accessToken);
            request.Content = new StringContent(
                JsonSerializer.Serialize(new { expiresIn = expiresInSeconds }),
                Encoding.UTF8,
                "application/json");

            using var client = new HttpClient(_handler, disposeHandler: false);
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new BodyPhotoSignedUrlResult(
                    BodyPhotoStorageStatus.Unavailable,
                    FailureCode: "storage_unavailable");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var payload = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var signed = ReadSignedUrl(payload.RootElement);
            if (string.IsNullOrWhiteSpace(signed))
            {
                return new BodyPhotoSignedUrlResult(
                    BodyPhotoStorageStatus.Unavailable,
                    FailureCode: "storage_unavailable");
            }

            var absolute = ToAbsoluteSignedUrl(signed);
            if (absolute is null)
            {
                return new BodyPhotoSignedUrlResult(
                    BodyPhotoStorageStatus.Unavailable,
                    FailureCode: "storage_unavailable");
            }

            return new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Success,
                SignedUrl: absolute,
                ExpiresAt: DateTimeOffset.UtcNow.AddSeconds(expiresInSeconds));
        }
        catch (HttpRequestException)
        {
            return new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Unavailable,
                FailureCode: "storage_unavailable");
        }
        catch (JsonException)
        {
            return new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Unavailable,
                FailureCode: "storage_unavailable");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new BodyPhotoSignedUrlResult(
                BodyPhotoStorageStatus.Unavailable,
                FailureCode: "storage_unavailable");
        }
    }

    private static string? ReadSignedUrl(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var name in new[] { "signedURL", "signedUrl", "SignedURL", "SignedUrl" })
        {
            if (root.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }

        return null;
    }

    private string? ToAbsoluteSignedUrl(string signed)
    {
        if (Uri.TryCreate(signed, UriKind.Absolute, out var absolute)
            && absolute.Scheme == Uri.UriSchemeHttps)
        {
            return absolute.AbsoluteUri;
        }

        var relative = signed.TrimStart('/');
        if (relative.StartsWith("storage/v1/", StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(_projectUrl, relative).AbsoluteUri;
        }

        if (relative.StartsWith("object/", StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(_projectUrl, "storage/v1/" + relative).AbsoluteUri;
        }

        return null;
    }

}
