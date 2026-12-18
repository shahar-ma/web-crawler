using System.Net;
using UrlCrawler.Domain;

namespace UrlCrawler.Tests;

/// <summary>Factories for canned <see cref="HttpResponseMessage"/> instances used by fetcher and parser tests.</summary>
internal static class TestHttp
{
    /// <summary>Creates a response with the given status and a string body of the given content type.</summary>
    /// <param name="status">HTTP status code of the response.</param>
    /// <param name="contentType">Media type set on the content headers (for example <c>text/html</c>).</param>
    /// <param name="content">Response body text.</param>
    /// <returns>The constructed response; the caller is responsible for disposing it.</returns>
    public static HttpResponseMessage Response(HttpStatusCode status, string contentType, string content)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(content) };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        return response;
    }

    /// <summary>Creates a <c>200 OK</c> response with an HTML body.</summary>
    /// <param name="content">HTML markup for the response body.</param>
    /// <returns>The constructed response; the caller is responsible for disposing it.</returns>
    public static HttpResponseMessage Html(string content) => Response(HttpStatusCode.OK, "text/html", content);

    /// <summary>Creates a bodyless redirect response with a <c>Location</c> header.</summary>
    /// <param name="status">Redirect status code (for example <c>301</c> or <c>302</c>).</param>
    /// <param name="location">Redirect target; may be relative or absolute.</param>
    /// <returns>The constructed response; the caller is responsible for disposing it.</returns>
    public static HttpResponseMessage Redirect(HttpStatusCode status, string location)
    {
        var response = new HttpResponseMessage(status);
        response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return response;
    }
}

/// <summary>Message handler that answers every request by invoking a synchronous delegate.</summary>
/// <param name="send">Delegate producing the response for a request; receives the request and the caller's cancellation token.</param>
internal sealed class SyncHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> send) : HttpMessageHandler
{
    /// <inheritdoc/>
    /// <remarks>Returns the delegate's response as an already-completed task.</remarks>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(send(request, cancellationToken));
}

/// <summary>Message handler that answers every request by invoking an asynchronous delegate.</summary>
/// <param name="send">Delegate producing the response for a request; receives the request and the caller's cancellation token.</param>
internal sealed class AsyncHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
{
    /// <inheritdoc/>
    /// <remarks>Returns the delegate's task directly, so tests can simulate delays and cancellation.</remarks>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        send(request, cancellationToken);
}

/// <summary>
/// HTTP content one byte larger than <see cref="CrawlLimits.MaxHtmlBytes"/>, for verifying that
/// the page fetcher enforces its response-size limit.
/// </summary>
internal sealed class OversizedContent : HttpContent
{
    /// <inheritdoc/>
    /// <remarks>Writes <see cref="CrawlLimits.MaxHtmlBytes"/> + 1 zero bytes to <paramref name="stream"/>.</remarks>
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        stream.WriteAsync(new byte[CrawlLimits.MaxHtmlBytes + 1], 0, CrawlLimits.MaxHtmlBytes + 1);

    /// <inheritdoc/>
    /// <remarks>
    /// Always returns <see langword="false"/> (with <paramref name="length"/> set to 0), so the
    /// content length is unknown up front and consumers must enforce limits while streaming.
    /// </remarks>
    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}

/// <summary><see cref="IHostResolver"/> stub that returns a fixed set of addresses for every host.</summary>
/// <param name="addresses">Addresses returned by every resolution, in the order given.</param>
internal sealed class StubResolver(params IPAddress[] addresses) : IHostResolver
{
    /// <summary>Returns the fixed addresses, ignoring <paramref name="host"/>.</summary>
    /// <param name="host">Host name being resolved; ignored by this stub.</param>
    /// <param name="cancellationToken">Ignored; the result is already completed.</param>
    /// <returns>The addresses supplied at construction.</returns>
    public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IPAddress>>(addresses);
}

/// <summary>Container-backed tests run only when RUN_DOCKER_TESTS=1 (CI sets it).</summary>
internal static class DockerTests
{
    /// <summary><see langword="true"/> when <c>RUN_DOCKER_TESTS</c> is set to <c>1</c>.</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("RUN_DOCKER_TESTS") == "1";
    /// <summary>Skip message shown for container-backed tests when <see cref="Enabled"/> is <see langword="false"/>.</summary>
    public const string SkipReason = "Set RUN_DOCKER_TESTS=1 (Docker required) to run container-backed tests.";
}
