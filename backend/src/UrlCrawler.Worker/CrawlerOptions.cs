namespace UrlCrawler.Worker;

/// <summary>Bound from the "Crawler" configuration section.</summary>
public sealed class CrawlerOptions
{
    public const string SectionName = "Crawler";

    /// <summary>Sent on every request. Point the contact URL at the operator of this deployment.</summary>
    public string UserAgent { get; set; } = "UrlCrawler/1.0 (+https://github.com/shahar-ma/web-crawler)";

    /// <summary>Pause between page requests of one job (politeness towards the target site).</summary>
    public TimeSpan RequestDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Budget for one page: all redirect hops, headers and body together.</summary>
    public TimeSpan PageTimeout { get; set; } = TimeSpan.FromSeconds(20);

    public bool RespectRobotsTxt { get; set; } = true;

    /// <summary>Product token matched against robots.txt User-agent groups (e.g. "UrlCrawler").</summary>
    public string ProductToken
    {
        get
        {
            var token = UserAgent.Split(['/', ' '], 2, StringSplitOptions.RemoveEmptyEntries);
            return token.Length > 0 ? token[0] : "UrlCrawler";
        }
    }
}

public static class TextLimits
{
    /// <summary>Trims <paramref name="value"/> and truncates it; blank input becomes null.</summary>
    public static string? Limit(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return value.Length <= length ? value : value[..length];
    }
}
