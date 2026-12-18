namespace UrlCrawler.Domain;

/// <summary>Crawl bounds shared by the API (contract), worker (enforcement) and UI (progress).</summary>
public static class CrawlLimits
{
    /// <summary>Maximum number of pages fetched for a single job.</summary>
    public const int MaxPagesPerJob = 25;
    /// <summary>Maximum number of links extracted from a single page.</summary>
    public const int MaxLinksPerPage = 250;
    /// <summary>Maximum HTML response size, in bytes, accepted for a page.</summary>
    public const int MaxHtmlBytes = 2 * 1024 * 1024;
    /// <summary>Maximum robots.txt size, in bytes, accepted for a site.</summary>
    public const int MaxRobotsBytes = 512 * 1024;
    /// <summary>Maximum number of same-site redirects followed for a single page request.</summary>
    public const int MaxRedirects = 3;
    /// <summary>Maximum link depth from the root URL; the root page itself is depth 0.</summary>
    public const int MaxDepth = 3;
}
