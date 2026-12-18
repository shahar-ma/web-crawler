using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using UrlCrawler.Domain;
using UrlCrawler.Infrastructure;
using UrlCrawler.Infrastructure.Telemetry;

namespace UrlCrawler.Worker;

/// <summary>
/// Executes one claimed crawl job end to end: claims the job, crawls pending same-origin pages
/// breadth-first within the configured depth and page limits, persists each page as it is processed,
/// and then marks the job completed or failed.
/// </summary>
/// <param name="db">Database context used to claim the job and persist pages, links, and status changes.</param>
/// <param name="fetcher">Fetches page HTML and robots.txt under the public-host and size/time limits.</param>
/// <param name="parser">Extracts the title and links from fetched HTML.</param>
/// <param name="options">Crawler settings such as request delay and whether robots.txt is respected.</param>
/// <param name="timeProvider">Clock used for claim timestamps, delays, and job duration telemetry.</param>
/// <param name="logger">Logger scoped with the job id while a job is being processed.</param>
/// <remarks>
/// Processing is idempotent across redeliveries: a queued job is claimed atomically, a running job is
/// only reclaimed when it looks abandoned (old start and no recently saved page, since saving a page
/// acts as the heartbeat), and a resumed run rebuilds its frontier from already-saved pages instead of
/// refetching them. Cancellation is observed between pages; a job canceled in the database stops the
/// crawl without being overwritten.
/// </remarks>
public sealed class CrawlProcessor(
    CrawlerDbContext db,
    IPageFetcher fetcher,
    IHtmlPageParser parser,
    IOptions<CrawlerOptions> options,
    TimeProvider timeProvider,
    ILogger<CrawlProcessor> logger) : ICrawlProcessor
{
    private static readonly TimeSpan StaleJobAge = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Processes the crawl request if this worker wins the claim on the job; returns without doing
    /// anything when the job does not exist or another worker is actively crawling it.
    /// </summary>
    /// <param name="message">The crawl request, carrying the job id and the optional W3C trace parent to continue.</param>
    /// <param name="cancellationToken">Cancels the crawl, typically on host shutdown.</param>
    /// <returns>A task that completes when the job is finished, failed, canceled, or not claimed.</returns>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled. The claimed job is first reset to
    /// <see cref="CrawlJobStatus.Queued"/> so a later delivery can resume it.
    /// </exception>
    /// <remarks>
    /// Other failures do not propagate: the job is marked <see cref="CrawlJobStatus.Failed"/> with a
    /// truncated failure reason. A root page that cannot be crawled also fails the job, even though
    /// the failed root page itself is persisted.
    /// </remarks>
    public async Task ProcessAsync(CrawlRequested message, CancellationToken cancellationToken)
    {
        using var activity = StartActivity(message);
        using var logScope = logger.BeginScope(new Dictionary<string, object> { ["JobId"] = message.JobId });

        if (!await TryClaimJobAsync(message.JobId, cancellationToken))
            return;

        var startedAt = timeProvider.GetTimestamp();
        try
        {
            var job = await LoadJobAsync(message.JobId, cancellationToken);
            var context = new CrawlContext(new Uri(job.RootUrl));
            var state = await LoadCrawlStateAsync(job, context.Root, cancellationToken);
            var processed = await CrawlPendingPagesAsync(job, context, state, cancellationToken);
            if (processed is null)
                return; // the job was canceled (or otherwise stopped) while crawling

            if (context.RootError is not null)
                await FailClaimedJobAsync(job.Id,
                    new InvalidOperationException($"The root page could not be crawled: {context.RootError}"),
                    cancellationToken);
            else
                await CompleteJobAsync(job.Id, processed.Value, startedAt, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = await ResetClaimedJobAsync(message.JobId);
            throw;
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            await FailClaimedJobAsync(message.JobId, exception, cancellationToken);
        }
    }

    private static Activity? StartActivity(CrawlRequested message)
    {
        ActivityContext parent = default;
        if (!string.IsNullOrEmpty(message.TraceParent))
            _ = ActivityContext.TryParse(message.TraceParent, null, out parent);

        var activity = CrawlerTelemetry.Source.StartActivity("crawl.process", ActivityKind.Consumer, parent);
        activity?.SetTag("crawl.job_id", message.JobId);
        return activity;
    }

    private async Task<bool> TryClaimJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var staleBefore = now - StaleJobAge;

        // A Running job is only reclaimed when its worker looks dead: StartedAt is old AND no page
        // was saved recently. Saving a page doubles as the job heartbeat, so a long crawl is not
        // taken over by a second worker. (Queued jobs, including ones reset on shutdown, always claim.)
        var existing = await db.Jobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == jobId, cancellationToken);
        if (existing is null)
            return false;
        if (existing.Status == CrawlJobStatus.Running && await HasRecentActivityAsync(jobId, staleBefore, cancellationToken))
            return false;

        var claimed = await db.Jobs
            .Where(job => job.Id == jobId &&
                (job.Status == CrawlJobStatus.Queued ||
                 (job.Status == CrawlJobStatus.Running && job.StartedAt < staleBefore)))
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(job => job.Status, CrawlJobStatus.Running)
                .SetProperty(job => job.StartedAt, (DateTimeOffset?)now)
                .SetProperty(job => job.FailureReason, (string?)null), cancellationToken);
        return claimed > 0;
    }

    private async Task<bool> HasRecentActivityAsync(Guid jobId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        // At most MaxPagesPerJob rows; compared in memory so it behaves the same on every provider.
        var crawledAt = await db.Pages.AsNoTracking()
            .Where(page => page.JobId == jobId)
            .Select(page => page.CrawledAt)
            .ToListAsync(cancellationToken);
        return crawledAt.Any(value => value > since);
    }

    private Task<CrawlJob> LoadJobAsync(Guid jobId, CancellationToken cancellationToken) =>
        db.Jobs.AsNoTracking().SingleAsync(item => item.Id == jobId, cancellationToken);

    private async Task<CrawlState> LoadCrawlStateAsync(
        CrawlJob job, Uri root, CancellationToken cancellationToken)
    {
        var existingPages = await db.Pages.AsNoTracking().Include(page => page.Links)
            .Where(page => page.JobId == job.Id).ToListAsync(cancellationToken);
        var seen = new HashSet<string>(
            existingPages.Select(page => PublicUrlPolicy.Normalize(new Uri(page.Url))),
            StringComparer.OrdinalIgnoreCase);
        var pending = CreatePendingPages(existingPages, root, job.MaxDepth, seen);
        return new CrawlState(pending, seen, existingPages.Count);
    }

    private static Queue<(Uri Url, int Depth)> CreatePendingPages(
        List<CrawledPage> existingPages, Uri root, int maxDepth, HashSet<string> seen)
    {
        var pending = new Queue<(Uri Url, int Depth)>();
        if (existingPages.Count == 0)
        {
            seen.Add(PublicUrlPolicy.Normalize(root));
            pending.Enqueue((root, 0));
            return pending;
        }

        foreach (var page in existingPages.Where(page =>
                     page.Status == CrawledPageStatus.Completed && page.Depth < maxDepth))
            EnqueueInternalLinks(page.Links, page.Depth + 1, pending, seen);
        return pending;
    }

    private async Task<int?> CrawlPendingPagesAsync(
        CrawlJob job, CrawlContext context, CrawlState state, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (state.Pending.Count > 0 && settings.RespectRobotsTxt)
        {
            var robots = await fetcher.FetchRobotsTxtAsync(context.Root, cancellationToken);
            context.Robots = RobotsPolicy.Parse(robots, settings.ProductToken);
        }

        var processed = state.Processed;
        var first = true;
        while (state.Pending.Count > 0 && processed < CrawlLimits.MaxPagesPerJob)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!first && settings.RequestDelay > TimeSpan.Zero)
                await Task.Delay(settings.RequestDelay, timeProvider, cancellationToken);
            first = false;
            if (!await IsJobRunningAsync(job.Id, cancellationToken))
                return null;

            var (url, depth) = state.Pending.Dequeue();
            var page = await CrawlPageAsync(job.Id, context, url, depth, cancellationToken);
            db.Pages.Add(page);
            await db.SaveChangesAsync(cancellationToken);
            processed++;
            state.Seen.Add(page.Url);
            CrawlerTelemetry.PagesCrawled.Add(1, new KeyValuePair<string, object?>("status", page.Status.ToString()));

            if (depth == 0 && page.Status != CrawledPageStatus.Completed)
                context.RootError ??= page.Error ?? "unknown error";
            EnqueueNextPages(job, page, depth, state);
        }

        return processed;
    }

    private Task<bool> IsJobRunningAsync(Guid jobId, CancellationToken cancellationToken) =>
        db.Jobs.AsNoTracking().AnyAsync(
            item => item.Id == jobId && item.Status == CrawlJobStatus.Running, cancellationToken);

    private static void EnqueueNextPages(CrawlJob job, CrawledPage page, int depth, CrawlState state)
    {
        if (depth < job.MaxDepth && page.Status == CrawledPageStatus.Completed)
            EnqueueInternalLinks(page.Links, depth + 1, state.Pending, state.Seen);
    }

    private static void EnqueueInternalLinks(
        IEnumerable<CrawledLink> links, int depth, Queue<(Uri Url, int Depth)> pending, HashSet<string> seen)
    {
        foreach (var link in links.Where(link => link.IsInternal))
        {
            if (Uri.TryCreate(link.TargetUrl, UriKind.Absolute, out var child) &&
                seen.Add(PublicUrlPolicy.Normalize(child)))
                pending.Enqueue((child, depth));
        }
    }

    private async Task<CrawledPage> CrawlPageAsync(
        Guid jobId, CrawlContext context, Uri url, int depth, CancellationToken cancellationToken)
    {
        var page = NewPage(jobId, url, depth);

        if (!context.Robots.IsAllowed(url.PathAndQuery))
        {
            page.Status = CrawledPageStatus.Skipped;
            page.Error = "Blocked by robots.txt.";
            return page;
        }

        var result = await fetcher.FetchAsync(url, cancellationToken);
        if (result.Outcome != FetchOutcome.Success)
        {
            page.Status = result.Outcome == FetchOutcome.Failed ? CrawledPageStatus.Failed : CrawledPageStatus.Skipped;
            page.Error = result.Error;
            return page;
        }

        if (depth == 0 && !PublicUrlPolicy.IsSameOrigin(context.Root, result.FinalUrl))
        {
            // The root redirected (http to https, apex to www). Adopt the final origin so links on
            // this and later pages are classified against it, and persist it so a resumed run agrees.
            context.Root = new Uri(PublicUrlPolicy.Normalize(result.FinalUrl));
            page = NewPage(jobId, context.Root, 0);
            await UpdateRootUrlAsync(jobId, context.Root.AbsoluteUri, cancellationToken);
        }

        var parsed = parser.Parse(result.Html!, result.FinalUrl, context.Root);
        page.Title = parsed.Title;
        page.Links = [.. parsed.Links];
        page.TotalLinks = page.Links.Count;
        page.InternalLinks = page.Links.Count(link => link.IsInternal);
        page.Status = CrawledPageStatus.Completed;
        return page;
    }

    private static CrawledPage NewPage(Guid jobId, Uri url, int depth)
    {
        var normalized = PublicUrlPolicy.Normalize(url);
        return new CrawledPage
        {
            JobId = jobId,
            Url = normalized,
            UrlKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))),
            Depth = depth
        };
    }

    private Task<int> UpdateRootUrlAsync(Guid jobId, string rootUrl, CancellationToken cancellationToken) =>
        db.Jobs.Where(job => job.Id == jobId && job.Status == CrawlJobStatus.Running)
            .ExecuteUpdateAsync(updates => updates.SetProperty(job => job.RootUrl, rootUrl), cancellationToken);

    private async Task CompleteJobAsync(Guid jobId, int processed, long startedAt, CancellationToken cancellationToken)
    {
        var completedAt = timeProvider.GetUtcNow();
        await db.Jobs.Where(item => item.Id == jobId && item.Status == CrawlJobStatus.Running)
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(item => item.Status, CrawlJobStatus.Completed)
                .SetProperty(item => item.CompletedAt, (DateTimeOffset?)completedAt), cancellationToken);
        CrawlerTelemetry.JobDuration.Record(timeProvider.GetElapsedTime(startedAt).TotalSeconds);
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("Crawl job {JobId} completed with {PageCount} pages", jobId, processed);
    }

    private Task<int> ResetClaimedJobAsync(Guid jobId) => db.Jobs
        .Where(job => job.Id == jobId && job.Status == CrawlJobStatus.Running)
        .ExecuteUpdateAsync(updates => updates
            .SetProperty(job => job.Status, CrawlJobStatus.Queued)
            .SetProperty(job => job.StartedAt, (DateTimeOffset?)null), CancellationToken.None);

    private async Task FailClaimedJobAsync(Guid jobId, Exception exception, CancellationToken cancellationToken)
    {
        var completedAt = timeProvider.GetUtcNow();
        var failureReason = TextLimits.Limit(exception.Message, 500) ?? "The crawl failed.";
        await db.Jobs.Where(job => job.Id == jobId && job.Status == CrawlJobStatus.Running)
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(job => job.Status, CrawlJobStatus.Failed)
                .SetProperty(job => job.CompletedAt, (DateTimeOffset?)completedAt)
                .SetProperty(job => job.FailureReason, failureReason), cancellationToken);
        logger.LogError(exception, "Crawl job {JobId} failed", jobId);
    }

    private sealed record CrawlState(
        Queue<(Uri Url, int Depth)> Pending, HashSet<string> Seen, int Processed);

    /// <summary>Mutable per-run state: the effective crawl root, robots rules and any root failure.</summary>
    private sealed class CrawlContext(Uri root)
    {
        /// <summary>Effective crawl root; replaced by the final origin when the root page redirects.</summary>
        public Uri Root { get; set; } = root;

        /// <summary>Robots rules for the root origin; allow-all until robots.txt has been fetched and parsed.</summary>
        public RobotsPolicy Robots { get; set; } = RobotsPolicy.AllowAll;

        /// <summary>Why the root page failed, when it did; turns an otherwise finished crawl into a failed job.</summary>
        public string? RootError { get; set; }
    }
}
