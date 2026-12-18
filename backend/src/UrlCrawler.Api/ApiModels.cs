using UrlCrawler.Domain;

namespace UrlCrawler.Api;

/// <summary>
/// Request body for creating a crawl job (<c>POST /api/jobs</c>).
/// </summary>
/// <param name="Url">
/// Root URL to crawl. Must be an absolute public HTTP(S) URL of at most 2048 characters;
/// private, loopback, and otherwise non-public destinations are rejected.
/// </param>
/// <param name="MaxDepth">
/// Maximum link depth to follow from the root page (the root itself is depth 0), between 0 and
/// <see cref="CrawlLimits.MaxDepth"/> inclusive. Defaults to 2 when omitted.
/// </param>
public sealed record CreateJobRequest(string Url, int? MaxDepth);

/// <summary>
/// One crawled page as returned inside a <see cref="JobSummary"/>.
/// </summary>
/// <param name="Id">Identifier of the page; used to fetch its links.</param>
/// <param name="Url">Absolute URL of the page as fetched.</param>
/// <param name="Depth">Link depth from the job root URL; the root page is depth 0.</param>
/// <param name="Title">Document title, or <see langword="null"/> when the page had none or was not fetched.</param>
/// <param name="Status">Whether the page was crawled, failed, or was skipped.</param>
/// <param name="Error">Failure or skip reason; <see langword="null"/> for a successfully crawled page.</param>
/// <param name="TotalLinks">Number of links extracted from the page, internal and external.</param>
/// <param name="InternalLinks">Number of extracted links that share the job root URL origin.</param>
/// <param name="DomainLinkRatio">
/// Share of extracted links that are internal, from 0 to 1; 0 when the page had no links.
/// </param>
/// <param name="CrawledAt">When the worker finished processing the page.</param>
public sealed record PageSummary(
    Guid Id,
    string Url,
    int Depth,
    string? Title,
    CrawledPageStatus Status,
    string? Error,
    int TotalLinks,
    int InternalLinks,
    double DomainLinkRatio,
    DateTimeOffset CrawledAt);

/// <summary>Row of the job list; omits pages so the list stays cheap.</summary>
/// <param name="Id">Identifier of the job.</param>
/// <param name="RootUrl">Normalized root URL the crawl started from.</param>
/// <param name="MaxDepth">Maximum link depth the job was created with.</param>
/// <param name="Status">Current lifecycle status of the job.</param>
/// <param name="CreatedAt">When the job was queued.</param>
/// <param name="StartedAt">When the worker claimed the job; <see langword="null"/> while still queued.</param>
/// <param name="CompletedAt">When the job reached a terminal status; <see langword="null"/> while queued or running.</param>
/// <param name="FailureReason">Why the job failed; <see langword="null"/> unless <paramref name="Status"/> is failed.</param>
/// <param name="PagesCrawled">Number of pages stored for the job so far.</param>
/// <param name="MaxPages">Page budget per job (<see cref="CrawlLimits.MaxPagesPerJob"/>), for progress display.</param>
public sealed record JobListItem(
    Guid Id,
    string RootUrl,
    int MaxDepth,
    CrawlJobStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? FailureReason,
    int PagesCrawled,
    int MaxPages);

/// <summary>
/// Full view of one crawl job, including every page crawled so far. Returned when a job is
/// created and when a single job is fetched.
/// </summary>
/// <param name="Id">Identifier of the job.</param>
/// <param name="RootUrl">Normalized root URL the crawl started from.</param>
/// <param name="MaxDepth">Maximum link depth the job was created with.</param>
/// <param name="Status">Current lifecycle status of the job.</param>
/// <param name="CreatedAt">When the job was queued.</param>
/// <param name="StartedAt">When the worker claimed the job; <see langword="null"/> while still queued.</param>
/// <param name="CompletedAt">When the job reached a terminal status; <see langword="null"/> while queued or running.</param>
/// <param name="FailureReason">Why the job failed; <see langword="null"/> unless <paramref name="Status"/> is failed.</param>
/// <param name="PagesCrawled">Number of pages stored for the job so far; equals the count of <paramref name="Pages"/>.</param>
/// <param name="MaxPages">Page budget per job (<see cref="CrawlLimits.MaxPagesPerJob"/>), for progress display.</param>
/// <param name="Pages">Pages crawled so far, ordered by depth and then by URL.</param>
public sealed record JobSummary(
    Guid Id,
    string RootUrl,
    int MaxDepth,
    CrawlJobStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? FailureReason,
    int PagesCrawled,
    int MaxPages,
    IReadOnlyList<PageSummary> Pages);

/// <summary>
/// One link extracted from a crawled page.
/// </summary>
/// <param name="TargetUrl">Absolute URL the link points at.</param>
/// <param name="AnchorText">Visible anchor text, trimmed; <see langword="null"/> when the anchor had no text.</param>
/// <param name="IsInternal">
/// <see langword="true"/> when the target shares the job root URL origin, meaning the link is
/// eligible to be followed; external links are recorded but never crawled.
/// </param>
public sealed record LinkSummary(string TargetUrl, string? AnchorText, bool IsInternal);

/// <summary>
/// Maps domain entities to the API response models.
/// </summary>
public static class ApiModelMapper
{
    /// <summary>
    /// Builds the full <see cref="JobSummary"/> for <paramref name="job"/>, with its pages
    /// ordered by depth and then by URL (case-insensitive).
    /// </summary>
    /// <param name="job">The job to map. Its <see cref="CrawlJob.Pages"/> must already be loaded.</param>
    /// <returns>The summary model for the job.</returns>
    public static JobSummary ToSummary(CrawlJob job) =>
        new(job.Id, job.RootUrl, job.MaxDepth, job.Status, job.CreatedAt, job.StartedAt,
            job.CompletedAt, job.FailureReason, job.Pages.Count, CrawlLimits.MaxPagesPerJob,
            [.. job.Pages.OrderBy(page => page.Depth).ThenBy(page => page.Url, StringComparer.OrdinalIgnoreCase)
                .Select(page => new PageSummary(page.Id, page.Url, page.Depth, page.Title, page.Status,
                    page.Error, page.TotalLinks, page.InternalLinks, page.DomainLinkRatio, page.CrawledAt))]);
}
