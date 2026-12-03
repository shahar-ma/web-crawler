using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UrlCrawler.Domain;

namespace UrlCrawler.Worker;

public enum FetchOutcome
{
    Success,
    Failed,
    Skipped
}

/// <param name="FinalUrl">The URL the content came from after following redirects.</param>
public sealed record FetchResult(FetchOutcome Outcome, Uri FinalUrl, string? Html = null, string? Error = null);

public interface IPageFetcher
{
    Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken);

    /// <summary>Returns the robots.txt body of the origin, or null when absent or unreadable (treated as allow-all).</summary>
    Task<string?> FetchRobotsTxtAsync(Uri origin, CancellationToken cancellationToken);
}

public sealed class PageFetcher(
    HttpClient httpClient,
    IHostResolver resolver,
    IOptions<CrawlerOptions> options) : IPageFetcher
{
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
