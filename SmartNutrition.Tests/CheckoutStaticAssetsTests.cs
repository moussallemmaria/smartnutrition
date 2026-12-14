using System.IO.Compression;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using SmartNutrition.Auth;
using Xunit;

namespace SmartNutrition.Tests;

/// <summary>
/// FR-069 Phase 7 regression. In Fr060Isolated, MapStaticAssets mapped gzip requests for the simulated checkout's
/// JS and CSS to build-output files it could not find, and answered 200 with an empty body (the page stayed on
/// "Loading"). Program enables static web assets in Fr060Isolated; these tests serve the real wwwroot files
/// through the real static-asset manifests and check every encoding a browser may ask for.
/// </summary>
public sealed class CheckoutStaticAssetsTests
{
    private static readonly string[] Files = ["js/simulated-checkout.js", "css/simulated-checkout.css", "js/simulated-checkout-form.js"];

    private static async Task<WebApplication> HostAsync(bool staticWebAssets)
    {
        var root = PaymentEndpointsTests.RepoRoot();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Fr060IsolatedEnvironment.EnvironmentName,
            ApplicationName = "SmartNutrition",
            ContentRootPath = root,
            WebRootPath = Path.Combine(root, "wwwroot"),
        });
        builder.WebHost.UseTestServer();
        if (staticWebAssets)
        {
            builder.WebHost.UseStaticWebAssets();
        }

        var app = builder.Build();
        app.MapStaticAssets();
        await app.StartAsync();
        return app;
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(WebApplication app, string path, string? encoding)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/" + path);
        if (encoding is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Encoding", encoding);
        }

        using var response = await app.GetTestClient().SendAsync(request);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        if (response.Content.Headers.ContentEncoding.Contains("gzip"))
        {
            await using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            await gzip.CopyToAsync(plain);
            bytes = plain.ToArray();
        }
        else if (response.Content.Headers.ContentEncoding.Contains("br"))
        {
            await using var brotli = new BrotliStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            await brotli.CopyToAsync(plain);
            bytes = plain.ToArray();
        }

        return (response.StatusCode, System.Text.Encoding.UTF8.GetString(bytes));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("gzip")]
    [InlineData("br")]
    [InlineData("gzip, deflate, br, zstd")]
    public async Task In_Fr060Isolated_the_checkout_script_and_style_are_served_in_full_for_every_encoding(string? encoding)
    {
        await using var app = await HostAsync(staticWebAssets: true);
        foreach (var file in Files)
        {
            var expected = File.ReadAllText(Path.Combine(PaymentEndpointsTests.RepoRoot(), "wwwroot", file));
            var (status, body) = await GetAsync(app, file, encoding);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(expected, body);
        }
    }

    [Fact]
    public async Task Without_static_web_assets_a_gzip_request_gets_an_empty_body_which_is_the_bug_this_guards()
    {
        await using var app = await HostAsync(staticWebAssets: false);
        var (status, body) = await GetAsync(app, Files[0], "gzip");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(body);
    }

    [Fact]
    public void Program_enables_static_web_assets_in_Fr060Isolated_before_the_app_is_built()
    {
        var program = File.ReadAllText(Path.Combine(PaymentEndpointsTests.RepoRoot(), "Program.cs"));
        const string guard = "if (Fr060IsolatedEnvironment.IsActive(builder.Environment))\r\n                builder.WebHost.UseStaticWebAssets();";
        var normalized = program.Replace("\r\n", "\n");
        var at = normalized.IndexOf(guard.Replace("\r\n", "\n"), StringComparison.Ordinal);
        Assert.True(at > 0, "Program.cs must enable static web assets in Fr060Isolated.");
        Assert.True(at < normalized.IndexOf("builder.Build()", StringComparison.Ordinal));
        Assert.Contains("app.MapStaticAssets();", normalized);
        Assert.Equal(1, normalized.Split("UseStaticWebAssets()").Length - 1);
    }
}
