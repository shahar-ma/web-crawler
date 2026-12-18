namespace UrlCrawler.Domain;

/// <summary>Lifecycle state of a <see cref="CrawlJob"/>.</summary>
public enum CrawlJobStatus
{
    /// <summary>Created and waiting for a worker to claim the job.</summary>
    Queued,
    /// <summary>Claimed by a worker; crawling is in progress.</summary>
    Running,
    /// <summary>Crawling finished successfully. Terminal state.</summary>
    Completed,
    /// <summary>Crawling stopped because of an error. Terminal state.</summary>
    Failed,
    /// <summary>Canceled by the user before completion. Terminal state.</summary>
    Canceled
}

/// <summary>Outcome of crawling a single page within a <see cref="CrawlJob"/>.</summary>
public enum CrawledPageStatus
{
    /// <summary>The page was fetched and its links were extracted.</summary>
    Completed,
    /// <summary>The page could not be fetched or parsed; see <see cref="CrawledPage.Error"/>.</summary>
    Failed,
    /// <summary>The page was not fetched, for example because robots.txt disallowed it.</summary>
    Skipped
}

/// <summary>
/// A bounded crawl of one root URL: the unit of work submitted through the API,
/// executed by the worker, and tracked through <see cref="Status"/>.
/// </summary>
public sealed class CrawlJob
{
    /// <summary>Unique identifier of the job.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>The absolute public HTTP or HTTPS URL where the crawl starts.</summary>
    public required string RootUrl { get; set; }
    /// <summary>Maximum link depth from <see cref="RootUrl"/>; the root page itself is depth 0.</summary>
    public int MaxDepth { get; set; }
    /// <summary>
    /// Current lifecycle state. Persisted as a concurrency token, so the API cannot
    /// overwrite a transition the worker made in the meantime.
    /// </summary>
    public CrawlJobStatus Status { get; set; } = CrawlJobStatus.Queued;

    /// <summary>When the job was created.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When a worker claimed the job, or <see langword="null"/> while still queued.</summary>
    public DateTimeOffset? StartedAt { get; set; }
    /// <summary>When the job reached a terminal state, or <see langword="null"/> while active.</summary>
    public DateTimeOffset? CompletedAt { get; set; }
    /// <summary>Human-readable reason the job failed, or <see langword="null"/> if it did not fail.</summary>
    public string? FailureReason { get; set; }
    /// <summary>Pages discovered or fetched for this job.</summary>
    public ICollection<CrawledPage> Pages { get; set; } = [];

    /// <summary><see langword="true"/> while the job is queued or running.</summary>
    public bool IsActive => Status is CrawlJobStatus.Queued or CrawlJobStatus.Running;

    /// <summary>
    /// Cancels an active job. Returns false (and changes nothing) when the job already reached a
    /// terminal state. <see cref="Status"/> is a concurrency token, so persisting this change
    /// fails if the worker moved the job on in the meantime instead of overwriting its result.
    /// </summary>
    /// <param name="now">The cancellation time, recorded in <see cref="CompletedAt"/>.</param>
    /// <returns><see langword="true"/> if the job was active and is now canceled.</returns>
    public bool Cancel(DateTimeOffset now)
    {
        if (!IsActive)
            return false;
        Status = CrawlJobStatus.Canceled;
        CompletedAt = now;
        return true;
    }
}

/// <summary>One page visited (or attempted) as part of a <see cref="CrawlJob"/>.</summary>
public sealed class CrawledPage
{
    /// <summary>Unique identifier of the page record.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Identifier of the <see cref="CrawlJob"/> this page belongs to.</summary>
    public Guid JobId { get; set; }
    /// <summary>The normalized absolute URL of the page.</summary>
    public required string Url { get; set; }
    /// <summary>
    /// Deduplication key derived from <see cref="Url"/>, unique within a job so the same
    /// page is never crawled twice.
    /// </summary>
    public required string UrlKey { get; set; }
    /// <summary>Link depth from the job's root URL; the root page is depth 0.</summary>
    public int Depth { get; set; }
    /// <summary>The page's HTML title, or <see langword="null"/> if absent or not fetched.</summary>
    public string? Title { get; set; }
    /// <summary>Outcome of crawling this page.</summary>
    public CrawledPageStatus Status { get; set; }
    /// <summary>Why the page failed or was skipped, or <see langword="null"/> on success.</summary>
    public string? Error { get; set; }
    /// <summary>Number of links found on the page, internal and external.</summary>
    public int TotalLinks { get; set; }
    /// <summary>Number of links on the page that point to the same site.</summary>
    public int InternalLinks { get; set; }
    /// <summary>
    /// Fraction of links that are internal (<see cref="InternalLinks"/> divided by
    /// <see cref="TotalLinks"/>), or 0 when the page has no links.
    /// </summary>
    public double DomainLinkRatio => TotalLinks == 0 ? 0 : (double)InternalLinks / TotalLinks;

    /// <summary>When the page was crawled.</summary>
    public DateTimeOffset CrawledAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Links extracted from this page.</summary>
    public ICollection<CrawledLink> Links { get; set; } = [];
}

/// <summary>One hyperlink extracted from a <see cref="CrawledPage"/>.</summary>
public sealed class CrawledLink
{
    /// <summary>Unique identifier of the link record.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Identifier of the <see cref="CrawledPage"/> the link was found on.</summary>
    public Guid PageId { get; set; }
    /// <summary>The absolute URL the link points to.</summary>
    public required string TargetUrl { get; set; }
    /// <summary>The link's visible text, or <see langword="null"/> if it has none.</summary>
    public string? AnchorText { get; set; }
    /// <summary><see langword="true"/> when <see cref="TargetUrl"/> is on the same site as the crawled page.</summary>
    public bool IsInternal { get; set; }
}

/// <summary>
/// A transactional-outbox row: written in the same database transaction as the change it
/// announces, then published to the message broker by a background dispatcher so the
/// event cannot be lost between the database commit and the broker publish.
/// </summary>
public sealed class OutboxMessage
{
    /// <summary>Unique identifier of the message.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Event type name, used by consumers to route the message.</summary>
    public required string Type { get; set; }
    /// <summary>Serialized event payload, in the format the consumer expects for <see cref="Type"/>.</summary>
    public required string Payload { get; set; }
    /// <summary>When the message was written to the outbox.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>When the message was confirmed published to the broker, or <see langword="null"/> while pending.</summary>
    public DateTimeOffset? PublishedAt { get; set; }
}

/// <summary>Event published when a crawl job is created and ready for a worker to claim.</summary>
/// <param name="JobId">The job to crawl.</param>
/// <param name="TraceParent">W3C traceparent of the request that created the job, so the worker's
/// spans join the API's trace. Optional: messages written before this field existed do not carry it.</param>
public sealed record CrawlRequested(Guid JobId, string? TraceParent = null);
