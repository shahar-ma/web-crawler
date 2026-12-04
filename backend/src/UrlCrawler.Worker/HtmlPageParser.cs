using AngleSharp.Html.Parser;
using UrlCrawler.Domain;

namespace UrlCrawler.Worker;

public sealed record ParsedPage(string? Title, IReadOnlyList<CrawledLink> Links);

public interface IHtmlPageParser
{
    /// <param name="pageUrl">URL the HTML was fetched from.</param>
    /// <param name="root">Crawl root; links on the same origin are flagged internal.</param>
    ParsedPage Parse(string html, Uri pageUrl, Uri root);
}

public sealed class HtmlPageParser : IHtmlPageParser
{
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
