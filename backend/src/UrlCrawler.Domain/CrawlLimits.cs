namespace UrlCrawler.Domain;

/// <summary>Crawl bounds shared by the API (contract), worker (enforcement) and UI (progress).</summary>
public static class CrawlLimits
{
    public const int MaxPagesPerJob = 25;
    public const int MaxLinksPerPage = 250;
    public const int MaxHtmlBytes = 2 * 1024 * 1024;
    public const int MaxRobotsBytes = 512 * 1024;
    public const int MaxRedirects = 3;
    public const int MaxDepth = 3;
}
