using System.Net;
using UrlCrawler.Domain;

namespace UrlCrawler.Tests;

internal static class TestHttp
{
    public static HttpResponseMessage Response(HttpStatusCode status, string contentType, string content)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(content) };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        return response;
    }

    public static HttpResponseMessage Html(string content) => Response(HttpStatusCode.OK, "text/html", content);

    public static HttpResponseMessage Redirect(HttpStatusCode status, string location)
    {
        var response = new HttpResponseMessage(status);
        response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return response;
    }
}

internal sealed class SyncHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> send) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(send(request, cancellationToken));
}

internal sealed class AsyncHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        send(request, cancellationToken);
}

internal sealed class OversizedContent : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        stream.WriteAsync(new byte[CrawlLimits.MaxHtmlBytes + 1], 0, CrawlLimits.MaxHtmlBytes + 1);

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}

internal sealed class StubResolver(params IPAddress[] addresses) : IHostResolver
{
    public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IPAddress>>(addresses);
}

/// <summary>Container-backed tests run only when RUN_DOCKER_TESTS=1 (CI sets it).</summary>
internal static class DockerTests
{
    public static bool Enabled => Environment.GetEnvironmentVariable("RUN_DOCKER_TESTS") == "1";
    public const string SkipReason = "Set RUN_DOCKER_TESTS=1 (Docker required) to run container-backed tests.";
}
