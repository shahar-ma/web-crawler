using AngleSharp.Html.Parser;
using UrlCrawler.Domain;

namespace UrlCrawler.Worker;

/// <summary>The title and deduplicated links extracted from one fetched HTML page.</summary>
/// <param name="Title">Document title, trimmed and truncated, or <see langword="null"/> when the page has none.</param>
/// <param name="Links">
/// First occurrence of each HTTP/HTTPS link target, resolved to an absolute normalized URL and capped
/// at <see cref="CrawlLimits.MaxLinksPerPage"/> entries.
/// </param>
public sealed record ParsedPage(string? Title, IReadOnlyList<CrawledLink> Links);

/// <summary>Extracts the title and links from fetched HTML without executing any of it.</summary>
public interface IHtmlPageParser
{
    /// <summary>Parses <paramref name="html"/> and collects its title and anchor links.</summary>
    /// <param name="html">The fetched HTML document.</param>
    /// <param name="pageUrl">
    /// URL the HTML was fetched from, after redirects. Relative links resolve against it, or against
    /// the document's <c>&lt;base href&gt;</c> when one is declared and is an HTTP/HTTPS URL.
    /// </param>
    /// <param name="root">Crawl root; links on the same origin are flagged internal.</param>
    /// <returns>
    /// The trimmed, truncated title (or <see langword="null"/>) and the deduplicated links. Non-HTTP(S)
    /// targets and normalized URLs longer than 2048 characters are dropped.
    /// </returns>
    ParsedPage Parse(string html, Uri pageUrl, Uri root);
}

/// <summary>
/// AngleSharp-based <see cref="IHtmlPageParser"/>. A fresh parser is created per call, so instances
/// are safe to share as a singleton.
/// </summary>
public sealed class HtmlPageParser : IHtmlPageParser
{
    /// <inheritdoc/>
    public ParsedPage Parse(string html, Uri pageUrl, Uri root)
    {
        var document = new HtmlParser().ParseDocument(html);

        // Relative links resolve against <base href> when the page declares one.
        var baseUrl = pageUrl;
        var baseHref = document.QuerySelector("base[href]")?.GetAttribute("href");
        if (baseHref is not null && Uri.TryCreate(pageUrl, baseHref, out var declared) && IsHttp(declared))
            baseUrl = declared;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var links = new List<CrawledLink>();
        foreach (var anchor in document.QuerySelectorAll("a[href]"))
        {
            if (links.Count >= CrawlLimits.MaxLinksPerPage)
                break;
            var link = CreateLink(anchor.GetAttribute("href"), anchor.TextContent, baseUrl, root);
            // Repeated links would skew the domain-link ratio, so keep the first occurrence only.
            if (link is not null && seen.Add(link.TargetUrl))
                links.Add(link);
        }

        return new ParsedPage(TextLimits.Limit(document.Title?.Trim(), 500), links);
    }

    private static CrawledLink? CreateLink(string? href, string? anchorText, Uri baseUrl, Uri root)
    {
        if (!Uri.TryCreate(baseUrl, href, out var target) || !IsHttp(target))
            return null;
        var targetUrl = PublicUrlPolicy.Normalize(target);
        if (targetUrl.Length > 2048)
            return null;
        return new CrawledLink
        {
            TargetUrl = targetUrl,
            AnchorText = TextLimits.Limit(anchorText?.Trim(), 500),
            IsInternal = PublicUrlPolicy.IsSameOrigin(root, target)
        };
    }

    private static bool IsHttp(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;
}
