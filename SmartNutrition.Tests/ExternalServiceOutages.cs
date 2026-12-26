using System.Net;

namespace SmartNutrition.Tests;

/// <summary>NFR-008: the ways an outside service breaks, played by a fake connection. No network and no cost.</summary>
internal static class ExternalServiceOutages
{
    public static readonly string[] All =
        ["offline", "timeout", "server-error", "json-text-error", "too-many-requests", "maintenance-page", "cut-off", "empty"];

    public static IEnumerable<object[]> Cases() => All.Select(name => new object[] { name });

    public static IHttpClientFactory Factory(string outage) => new BrokenFactory(outage);

    private sealed class BrokenFactory(string outage) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new BrokenHandler(outage));
    }

    internal sealed class BrokenHandler(string outage) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => outage switch
        {
            "offline" => throw new HttpRequestException("No such host."),
            "timeout" => throw new TaskCanceledException("timeout"),
            "server-error" => Answer(HttpStatusCode.ServiceUnavailable, "<html>Service Unavailable</html>"),
            "json-text-error" => Answer(HttpStatusCode.BadGateway, "\"upstream failed\""),
            "too-many-requests" => Answer(HttpStatusCode.TooManyRequests, """{"error":{"type":"tokens","code":"rate_limit_exceeded"}}"""),
            "maintenance-page" => Answer(HttpStatusCode.OK, "<html>Down for maintenance</html>"),
            "cut-off" => Answer(HttpStatusCode.OK, """{"choices":[{"message":{"content":"Bea"""),
            "empty" => Answer(HttpStatusCode.OK, ""),
            _ => throw new ArgumentOutOfRangeException(nameof(outage), outage, null)
        };

        private static Task<HttpResponseMessage> Answer(HttpStatusCode status, string body) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
