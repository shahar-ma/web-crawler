using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UrlCrawler.Domain;

namespace UrlCrawler.Worker;

/// <summary>How a page fetch ended, mapped by the caller onto the persisted page status.</summary>
public enum FetchOutcome
{
    /// <summary>HTML was downloaded within the size limit and is available on the result.</summary>
    Success,

    /// <summary>The request failed: HTTP error status, timeout, network error, or a rejected redirect chain.</summary>
    Failed,

    /// <summary>
    /// The response was deliberately not crawled, for example because it is not HTML or exceeds the
    /// size limit. Unlike <see cref="Failed"/>, this is not an error condition.
    /// </summary>
    Skipped
}

/// <summary>The outcome of fetching one URL, including where redirects actually led.</summary>
/// <param name="Outcome">Whether HTML was obtained, the fetch failed, or the response was skipped.</param>
/// <param name="FinalUrl">
/// The URL the content came from after following redirects. On failure before any response, this is
/// the last URL attempted.
/// </param>
/// <param name="Html">Decoded HTML body; only set when <paramref name="Outcome"/> is <see cref="FetchOutcome.Success"/>.</param>
/// <param name="Error">Short human-readable reason for a failed or skipped fetch; otherwise <see langword="null"/>.</param>
public sealed record FetchResult(FetchOutcome Outcome, Uri FinalUrl, string? Html = null, string? Error = null);

/// <summary>
/// Fetches pages and robots.txt for the crawler. Every request, including each redirect hop, is
/// validated against the public-host policy, and the whole operation is bounded by
/// <see cref="CrawlerOptions.PageTimeout"/>.
/// </summary>
public interface IPageFetcher
{
    /// <summary>
    /// Downloads <paramref name="url"/> as HTML, following up to <see cref="CrawlLimits.MaxRedirects"/>
    /// same-site redirects.
    /// </summary>
    /// <param name="url">The public HTTP/HTTPS URL to fetch.</param>
    /// <param name="cancellationToken">Cancels the fetch, typically on host shutdown.</param>
    /// <returns>
    /// A result describing success (with the decoded HTML), failure, or a deliberate skip (non-HTML
    /// or oversized response). Timeouts and network errors are reported as
    /// <see cref="FetchOutcome.Failed"/> rather than thrown.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled by the caller. The internal page-timeout
    /// budget expiring does not throw; it produces a failed result instead.
    /// </exception>
    Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken);

    /// <summary>Returns the robots.txt body of the origin, or null when absent or unreadable (treated as allow-all).</summary>
    /// <param name="origin">Origin whose <c>/robots.txt</c> is requested; any path on it is replaced.</param>
    /// <param name="cancellationToken">Cancels the fetch, typically on host shutdown.</param>
    /// <returns>
    /// The decoded robots.txt body, bounded by <see cref="CrawlLimits.MaxRobotsBytes"/>, or
    /// <see langword="null"/> when it is missing, not a success response, oversized, or unreachable.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled by the caller.
    /// </exception>
    Task<string?> FetchRobotsTxtAsync(Uri origin, CancellationToken cancellationToken);
}

/// <summary>
/// HTTP implementation of <see cref="IPageFetcher"/>. Redirects are followed manually so every hop
/// can be re-validated against the public-host policy and kept on the same site; response bodies are
/// read with a hard byte limit so a hostile or broken server cannot exhaust memory.
/// </summary>
/// <param name="httpClient">
/// Long-lived client whose handler refuses non-public addresses at connect time and does not follow
/// redirects itself.
/// </param>
/// <param name="resolver">DNS resolver used to validate that each hop resolves to a public address.</param>
/// <param name="options">Crawler settings supplying the user agent and the per-page time budget.</param>
public sealed class PageFetcher(
    HttpClient httpClient,
    IHostResolver resolver,
    IOptions<CrawlerOptions> options) : IPageFetcher
{
    /// <inheritdoc/>
    public async Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(options.Value.PageTimeout);

        try
        {
            var (response, finalUrl, error) = await SendAsync(url, budget.Token);
            if (response is null)
                return new FetchResult(FetchOutcome.Failed, finalUrl, Error: error);

            using (response)
                return await ReadHtmlAsync(finalUrl, response, budget.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new FetchResult(FetchOutcome.Failed, url, Error: "The request timed out.");
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or SocketException)
        {
            return new FetchResult(FetchOutcome.Failed, url, Error: TextLimits.Limit(exception.Message, 500) ?? "The request failed.");
        }
    }

    /// <inheritdoc/>
    public async Task<string?> FetchRobotsTxtAsync(Uri origin, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(options.Value.PageTimeout);

        try
        {
            var (response, _, _) = await SendAsync(new Uri(origin, "/robots.txt"), budget.Token);
            if (response is null)
                return null;

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                    return null;
                var bytes = await ReadBoundedAsync(response, CrawlLimits.MaxRobotsBytes, budget.Token);
                return bytes is null ? null : Decode(bytes, response);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException
                                              or SocketException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sends a GET, following up to <see cref="CrawlLimits.MaxRedirects"/> same-site redirects.
    /// Every hop is re-validated against the public-host policy. A null response means the chain
    /// was rejected and the error says why.
    /// </summary>
    private async Task<(HttpResponseMessage? Response, Uri FinalUrl, string? Error)> SendAsync(
        Uri url, CancellationToken cancellationToken)
    {
        var current = url;
        for (var hop = 0; hop <= CrawlLimits.MaxRedirects ; hop++)
        {
            await PublicUrlPolicy.EnsurePublicHostAsync(current, resolver, cancellationToken);
            var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.UserAgent.ParseAdd(options.Value.UserAgent);
            var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (!IsRedirect(response.StatusCode) || response.Headers.Location is not { } location)
                return (response, current, null);

            response.Dispose();
            request.Dispose();

            var next = location.IsAbsoluteUri ? location : new Uri(current, location);
            if ((next.Scheme != Uri.UriSchemeHttp && next.Scheme != Uri.UriSchemeHttps) ||
                !PublicUrlPolicy.IsSameSite(current, next))
                return (null, current, "The redirect leaves the site or uses an unsupported scheme.");
            current = next;
        }
        return (null, current, "Too many redirects.");
    }

    private static async Task<FetchResult> ReadHtmlAsync(
        Uri finalUrl, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
            return new FetchResult(FetchOutcome.Failed, finalUrl, Error: $"HTTP {(int)response.StatusCode}");

        if (response.Content.Headers.ContentType?.MediaType is not { } mediaType ||
            !(mediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase) ||
              mediaType.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase)))
            return new FetchResult(FetchOutcome.Skipped, finalUrl, Error: "The response is not HTML.");

        const string tooLarge = "The HTML document exceeds the 2 MB limit.";
        if (response.Content.Headers.ContentLength > CrawlLimits.MaxHtmlBytes)
            return new FetchResult(FetchOutcome.Skipped, finalUrl, Error: tooLarge);

        var bytes = await ReadBoundedAsync(response, CrawlLimits.MaxHtmlBytes, cancellationToken);
        return bytes is null
            ? new FetchResult(FetchOutcome.Skipped, finalUrl, Error: tooLarge)
            : new FetchResult(FetchOutcome.Success, finalUrl, Html: Decode(bytes, response));
    }

    /// <summary>Reads at most <paramref name="limit"/> bytes; returns null when the body is larger.</summary>
    private static async Task<byte[]?> ReadBoundedAsync(
        HttpResponseMessage response, int limit, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (buffer.Length <= limit)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
                break;
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }
        return buffer.Length > limit ? null : buffer.ToArray();
    }

    private static string Decode(byte[] bytes, HttpResponseMessage response)
    {
        var encoding = ResolveEncoding(response.Content.Headers.ContentType?.CharSet);
        using var reader = new StreamReader(new MemoryStream(bytes), encoding, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static Encoding ResolveEncoding(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset))
            return Encoding.UTF8;
        try
        {
            return Encoding.GetEncoding(charset.Trim('"', '\'', ' '));
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}
