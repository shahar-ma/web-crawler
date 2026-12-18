using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using System.Text.Json;
using UrlCrawler.Domain;
using UrlCrawler.Infrastructure;
using UrlCrawler.Infrastructure.Telemetry;

namespace UrlCrawler.Api;

/// <summary>
/// Maps the crawl-job HTTP endpoints and implements their handlers.
/// </summary>
/// <remarks>
/// Handlers talk directly to <see cref="CrawlerDbContext"/>; there is no separate service layer.
/// Job creation writes the job and its outbox event in a single save so the worker can never
/// miss a queued job, and cancellation relies on the job status concurrency token to arbitrate
/// races with the worker.
/// </remarks>
internal static class ApiEndpoints
{
    /// <summary>
    /// Maps the job endpoints onto <paramref name="app"/>: list jobs, create a job, get one job
    /// with its pages, list the links found on one page, and cancel a job.
    /// </summary>
    /// <param name="app">The application to map the endpoints on.</param>
    /// <remarks>
    /// Only job creation is rate limited (the <c>create-job</c> policy configured in
    /// <c>Program.cs</c>); the read and cancel endpoints are not.
    /// </remarks>
    public static void MapJobEndpoints(this WebApplication app)
    {
        app.MapGet("/api/jobs", (int? page, int? pageSize, CrawlerDbContext db, CancellationToken ct) =>
            ListJobsAsync(page, pageSize, db, ct)).WithName("ListJobs");
        app.MapPost("/api/jobs", (CreateJobRequest request, CrawlerDbContext db, CancellationToken ct) =>
            CreateJobAsync(request, db, ct)).WithName("CreateJob").RequireRateLimiting("create-job");
        app.MapGet("/api/jobs/{id:guid}", (Guid id, CrawlerDbContext db, CancellationToken ct) =>
            GetJobAsync(id, db, ct)).WithName("GetJob");
        app.MapGet("/api/jobs/{jobId:guid}/pages/{pageId:guid}/links",
            (Guid jobId, Guid pageId, int? page, int? pageSize, CrawlerDbContext db, CancellationToken ct) =>
                GetPageLinksAsync(jobId, pageId, page, pageSize, db, ct)).WithName("GetPageLinks");
        app.MapPost("/api/jobs/{id:guid}/cancel", (Guid id, CrawlerDbContext db, CancellationToken ct) =>
            CancelJobAsync(id, db, ct)).WithName("CancelJob");
    }

    /// <summary>
    /// Returns one page of jobs, newest first, without their pages.
    /// </summary>
    /// <param name="page">Zero-based page index; null or negative values mean the first page.</param>
    /// <param name="pageSize">Jobs per page, clamped to 1-50; defaults to 20.</param>
    /// <param name="db">Database context for the request.</param>
    /// <param name="cancellationToken">Cancels the query when the client disconnects.</param>
    /// <returns><c>200 OK</c> with a list of <see cref="JobListItem"/>.</returns>
    private static async Task<IResult> ListJobsAsync(
        int? page, int? pageSize, CrawlerDbContext db, CancellationToken cancellationToken)
    {
        var take = Math.Clamp(pageSize ?? 20, 1, 50);
        var skip = (int)Math.Min(Math.Max((long)(page ?? 0), 0) * take, int.MaxValue);
        var jobs = await db.Jobs.AsNoTracking()
            .OrderByDescending(job => job.CreatedAt).ThenByDescending(job => job.Id)
            .Skip(skip).Take(take)
            .Select(job => new JobListItem(
                job.Id,
                job.RootUrl,
                job.MaxDepth,
                job.Status,
                job.CreatedAt,
                job.StartedAt,
                job.CompletedAt,
                job.FailureReason,
                db.Pages.Count(page => page.JobId == job.Id),
                CrawlLimits.MaxPagesPerJob))
            .ToListAsync(cancellationToken);

        return Results.Ok(jobs);
    }

    /// <summary>
    /// Validates the request, then queues a new crawl job together with its outbox event.
    /// </summary>
    /// <param name="request">The root URL and optional maximum crawl depth (defaults to 2).</param>
    /// <param name="db">Database context for the request.</param>
    /// <param name="cancellationToken">Cancels the save when the client disconnects.</param>
    /// <returns>
    /// <c>201 Created</c> with the new <see cref="JobSummary"/> and a <c>Location</c> header, or a
    /// validation problem when the URL is not a public HTTP(S) URL, exceeds 2048 characters, or
    /// the depth is outside 0 to <see cref="CrawlLimits.MaxDepth"/>.
    /// </returns>
    /// <remarks>
    /// The job row and the <see cref="CrawlRequested"/> outbox message are saved in one
    /// transaction; the outbox dispatcher publishes the event to RabbitMQ afterwards. The current
    /// trace context travels in the payload so the worker spans join this request trace.
    /// </remarks>
    private static async Task<IResult> CreateJobAsync(
        CreateJobRequest request, CrawlerDbContext db, CancellationToken cancellationToken)
    {
        if (!PublicUrlPolicy.TryParse(request.Url, out var uri, out var error))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["url"] = [error!] });
        if (request.Url.Length > 2048)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["url"] = ["URLs must be 2048 characters or fewer."] });
        if (request.MaxDepth is < 0 or > CrawlLimits.MaxDepth)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["maxDepth"] = [$"Depth must be between 0 and {CrawlLimits.MaxDepth}."] });

        var job = new CrawlJob
        {
            Id = Guid.NewGuid(),
            RootUrl = PublicUrlPolicy.Normalize(uri!),
            MaxDepth = request.MaxDepth ?? 2
        };
        var outboxMessage = new OutboxMessage
        {
            Type = OutboxDispatcher.EventType,
            // The traceparent travels in the payload so the worker spans join this request trace.
            Payload = JsonSerializer.Serialize(new CrawlRequested(job.Id, Activity.Current?.Id))
        };

        db.Jobs.Add(job);
        db.Outbox.Add(outboxMessage);
        await db.SaveChangesAsync(cancellationToken);
        CrawlerTelemetry.JobsCreated.Add(1);
        return Results.Created($"/api/jobs/{job.Id}", ApiModelMapper.ToSummary(job));
    }

    /// <summary>
    /// Returns one job including every page crawled so far.
    /// </summary>
    /// <param name="id">Identifier of the job.</param>
    /// <param name="db">Database context for the request.</param>
    /// <param name="cancellationToken">Cancels the query when the client disconnects.</param>
    /// <returns><c>200 OK</c> with the <see cref="JobSummary"/>, or <c>404 Not Found</c>.</returns>
    private static async Task<IResult> GetJobAsync(Guid id, CrawlerDbContext db, CancellationToken cancellationToken)
    {
        var job = await db.Jobs.AsNoTracking()
            .Include(item => item.Pages)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return job is null ? Results.NotFound() : Results.Ok(ApiModelMapper.ToSummary(job));
    }

    /// <summary>
    /// Returns one page of links found on a single crawled page, internal links first.
    /// </summary>
    /// <param name="jobId">Identifier of the job the page belongs to.</param>
    /// <param name="pageId">Identifier of the crawled page.</param>
    /// <param name="page">Zero-based page index; null or negative values mean the first page.</param>
    /// <param name="pageSize">Links per page, clamped to 1-100; defaults to 50.</param>
    /// <param name="db">Database context for the request.</param>
    /// <param name="cancellationToken">Cancels the queries when the client disconnects.</param>
    /// <returns>
    /// <c>200 OK</c> with a list of <see cref="LinkSummary"/>, or <c>404 Not Found</c> when the
    /// page does not exist or belongs to a different job.
    /// </returns>
    private static async Task<IResult> GetPageLinksAsync(
        Guid jobId, Guid pageId, int? page, int? pageSize, CrawlerDbContext db, CancellationToken cancellationToken)
    {
        var exists = await db.Pages.AsNoTracking().AnyAsync(item => item.Id == pageId && item.JobId == jobId, cancellationToken);
        if (!exists)
            return Results.NotFound();

        var take = Math.Clamp(pageSize ?? 50, 1, 100);
        var skip = (int)Math.Min(Math.Max((long)(page ?? 0), 0) * take, int.MaxValue);
        var links = await db.Links.AsNoTracking().Where(link => link.PageId == pageId)
            .OrderByDescending(link => link.IsInternal).ThenBy(link => link.TargetUrl)
            .Skip(skip).Take(take)
            .Select(link => new LinkSummary(link.TargetUrl, link.AnchorText, link.IsInternal))
            .ToListAsync(cancellationToken);
        return Results.Ok(links);
    }

    /// <summary>
    /// Cancels a queued or running job; already-finished jobs are returned unchanged.
    /// </summary>
    /// <param name="id">Identifier of the job.</param>
    /// <param name="db">Database context for the request.</param>
    /// <param name="cancellationToken">Cancels the queries and save when the client disconnects.</param>
    /// <returns>
    /// <c>200 OK</c> with the job identifier and its resulting status, or
    /// <c>404 Not Found</c> when the job does not exist.
    /// </returns>
    /// <remarks>
    /// If the worker changes the status concurrently, the concurrency token makes the save fail
    /// and the state that won the race is re-read and reported instead of an error.
    /// </remarks>
    private static async Task<IResult> CancelJobAsync(Guid id, CrawlerDbContext db, CancellationToken cancellationToken)
    {
        var job = await db.Jobs.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (job is null)
            return Results.NotFound();

        if (job.Cancel(DateTimeOffset.UtcNow))
        {
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // The worker (or another caller) changed the status first; report the state that won.
                db.ChangeTracker.Clear();
                job = await db.Jobs.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
                if (job is null)
                    return Results.NotFound();
            }
        }
        return Results.Ok(new { job.Id, job.Status });
    }
}
