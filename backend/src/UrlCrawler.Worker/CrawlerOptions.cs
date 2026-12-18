namespace UrlCrawler.Worker;

/// <summary>Bound from the "Crawler" configuration section.</summary>
public sealed class CrawlerOptions
{
    /// <summary>Name of the configuration section these options are bound from.</summary>
    public const string SectionName = "Crawler";

    /// <summary>Sent on every request. Point the contact URL at the operator of this deployment.</summary>
    public string UserAgent { get; set; } = "UrlCrawler/1.0 (+https://github.com/shahar-ma/web-crawler)";

    /// <summary>Pause between page requests of one job (politeness towards the target site).</summary>
    public TimeSpan RequestDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Budget for one page: all redirect hops, headers and body together.</summary>
    public TimeSpan PageTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Whether the origin's robots.txt is fetched and its Allow/Disallow rules are applied before
    /// each page fetch. Blocked pages are recorded as skipped. Defaults to <see langword="true"/>.
    /// </summary>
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

/// <summary>Bounds free-text values (titles, anchor text, error messages) before they are stored or logged.</summary>
public static class TextLimits
{
    /// <summary>
    /// Returns <paramref name="value"/> truncated to at most <paramref name="length"/> characters;
    /// <see langword="null"/>, empty, or whitespace-only input becomes <see langword="null"/>.
    /// Non-blank input is not trimmed, so callers trim first when they need that.
    /// </summary>
    /// <param name="value">The text to bound, or <see langword="null"/>.</param>
    /// <param name="length">Maximum number of characters to keep.</param>
    /// <returns>The possibly truncated text, or <see langword="null"/> for blank input.</returns>
    public static string? Limit(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return value.Length <= length ? value : value[..length];
    }
}
