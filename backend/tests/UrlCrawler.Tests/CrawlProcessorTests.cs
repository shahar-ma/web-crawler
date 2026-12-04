using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Net;
using UrlCrawler.Domain;
using UrlCrawler.Infrastructure;
using UrlCrawler.Worker;

namespace UrlCrawler.Tests;

public sealed class CrawlProcessorTests
{
    [Fact]
    public async Task ProcessAsync_claims_queued_job_and_crawls_internal_pages_once()
    {
        await using var fixture = await Fixture.CreateAsync(request => request.RequestUri!.AbsolutePath == "/"
            ? TestHttp.Html("<a href='/next'>next</a><a href='/next#fragment'>duplicate</a><a href='/'>self</a>")
            : TestHttp.Html("<title>Next</title>"));
        var job = new CrawlJob { RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 1, FailureReason = "old failure" };
        await fixture.AddJobAsync(job);

        await fixture.ProcessAsync(job.Id, CancellationToken.None);

        var savedJob = await fixture.GetJobAsync(job.Id);
        var pages = await fixture.GetPagesAsync(job.Id);
        Assert.Equal(CrawlJobStatus.Completed, savedJob.Status);
        Assert.Null(savedJob.FailureReason);
        Assert.NotNull(savedJob.StartedAt);
        Assert.NotNull(savedJob.CompletedAt);
        Assert.Equal(2, pages.Count);
        Assert.Contains(pages, page => page.Url == fixture.RootUrl.AbsoluteUri && page.Depth == 0);
        Assert.Contains(pages, page => page.Url == "https://8.8.8.8/next" && page.Depth == 1);
        Assert.Equal("GET", fixture.LastMethod);
    }

    [Fact]
    public async Task ProcessAsync_ignores_active_jobs_and_claims_stale_running_jobs()
    {
        await using var fixture = await Fixture.CreateAsync(_ => TestHttp.Html(""));
        var active = new CrawlJob
        {
            RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 0,
            Status = CrawlJobStatus.Running, StartedAt = DateTimeOffset.UtcNow
        };
        var stale = new CrawlJob
        {
            RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 0,
            Status = CrawlJobStatus.Running, StartedAt = DateTimeOffset.UtcNow.AddMinutes(-11)
        };
        await fixture.AddJobAsync(active);
        await fixture.AddJobAsync(stale);

        await fixture.ProcessAsync(active.Id, CancellationToken.None);
        await fixture.ProcessAsync(stale.Id, CancellationToken.None);

        Assert.Equal(CrawlJobStatus.Running, (await fixture.GetJobAsync(active.Id)).Status);
        Assert.Empty(await fixture.GetPagesAsync(active.Id));
        Assert.Equal(CrawlJobStatus.Completed, (await fixture.GetJobAsync(stale.Id)).Status);
        Assert.Single(await fixture.GetPagesAsync(stale.Id));
    }

    [Fact]
    public async Task ProcessAsync_does_not_reclaim_a_running_job_that_saved_a_page_recently()
    {
        await using var fixture = await Fixture.CreateAsync(_ => throw new InvalidOperationException("must not send"));
        var job = new CrawlJob
        {
            RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 1,
            Status = CrawlJobStatus.Running, StartedAt = DateTimeOffset.UtcNow.AddMinutes(-30)
        };
        job.Pages.Add(new CrawledPage
        {
            JobId = job.Id, Url = fixture.RootUrl.AbsoluteUri, UrlKey = "root",
            Status = CrawledPageStatus.Completed, CrawledAt = DateTimeOffset.UtcNow.AddMinutes(-1)
        });
        await fixture.AddJobAsync(job);

        await fixture.ProcessAsync(job.Id, CancellationToken.None);

        var saved = await fixture.GetJobAsync(job.Id);
        Assert.Equal(CrawlJobStatus.Running, saved.Status);
        Assert.Single(await fixture.GetPagesAsync(job.Id));
    }

    [Fact]
    public async Task ProcessAsync_resumes_only_completed_pages_below_max_depth()
    {
        await using var fixture = await Fixture.CreateAsync(_ => TestHttp.Html(""));
        var job = new CrawlJob { RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 1 };
        var completed = new CrawledPage
        {
            JobId = job.Id, Url = fixture.RootUrl.AbsoluteUri, UrlKey = "root", Depth = 0,
            Status = CrawledPageStatus.Completed
        };
        completed.Links.Add(new CrawledLink { TargetUrl = "https://8.8.8.8/resume", IsInternal = true });
        completed.Links.Add(new CrawledLink { TargetUrl = "https://8.8.8.8/resume#fragment", IsInternal = true });
        completed.Links.Add(new CrawledLink { TargetUrl = "not an absolute url", IsInternal = true });
        completed.Links.Add(new CrawledLink { TargetUrl = "https://8.8.8.8/ignored", IsInternal = false });
        var failed = new CrawledPage
        {
            JobId = job.Id, Url = "https://8.8.8.8/failed", UrlKey = "failed", Depth = 0,
            Status = CrawledPageStatus.Failed
        };
        failed.Links.Add(new CrawledLink { TargetUrl = "https://8.8.8.8/ignored-failed", IsInternal = true });
        var atLimit = new CrawledPage
        {
            JobId = job.Id, Url = "https://8.8.8.8/at-limit", UrlKey = "limit", Depth = 1,
            Status = CrawledPageStatus.Completed
        };
        atLimit.Links.Add(new CrawledLink { TargetUrl = "https://8.8.8.8/ignored-depth", IsInternal = true });
        job.Pages.Add(completed);
        job.Pages.Add(failed);
        job.Pages.Add(atLimit);
        await fixture.AddJobAsync(job);

        await fixture.ProcessAsync(job.Id, CancellationToken.None);

        Assert.Equal(CrawlJobStatus.Completed, (await fixture.GetJobAsync(job.Id)).Status);
        var pages = await fixture.GetPagesAsync(job.Id);
        Assert.Equal(4, pages.Count);
        Assert.Contains(pages, page => page.Url == "https://8.8.8.8/resume" && page.Depth == 1);
        Assert.DoesNotContain(pages, page => page.Url.Contains("ignored", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_does_not_complete_if_job_stops_during_crawl()
    {
        await using var fixture = await Fixture.CreateAsync(_ => TestHttp.Html("<a href='/next'>next</a>"));
        var job = new CrawlJob { RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 1 };
        await fixture.AddJobAsync(job);
        fixture.AfterResponse = () =>
        {
            fixture.AfterResponse = null;
            fixture.SetJobStatus(job.Id, CrawlJobStatus.Canceled);
        };

        await fixture.ProcessAsync(job.Id, CancellationToken.None);

        Assert.Equal(CrawlJobStatus.Canceled, (await fixture.GetJobAsync(job.Id)).Status);
        Assert.Single(await fixture.GetPagesAsync(job.Id));
    }

    [Fact]
    public async Task ProcessAsync_resets_claim_when_cancellation_is_requested()
    {
        using var cancellation = new CancellationTokenSource();
        await using var fixture = await Fixture.CreateAsync(_ => TestHttp.Html(""));
        var job = new CrawlJob { RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 0 };
        await fixture.AddJobAsync(job);
        fixture.AfterResponse = () => cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.ProcessAsync(job.Id, cancellation.Token));

        var savedJob = await fixture.GetJobAsync(job.Id);
        Assert.Equal(CrawlJobStatus.Queued, savedJob.Status);
        Assert.Null(savedJob.StartedAt);
    }

    [Fact]
    public async Task ProcessAsync_marks_job_failed_when_saved_crawl_state_is_invalid()
    {
        await using var fixture = await Fixture.CreateAsync(_ => throw new InvalidOperationException("must not send"));
        var job = new CrawlJob { RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 0 };
        job.Pages.Add(new CrawledPage
        {
            JobId = job.Id, Url = "not a uri", UrlKey = "invalid", Status = CrawledPageStatus.Completed
        });
        await fixture.AddJobAsync(job);

        await fixture.ProcessAsync(job.Id, CancellationToken.None);

        var savedJob = await fixture.GetJobAsync(job.Id);
        Assert.Equal(CrawlJobStatus.Failed, savedJob.Status);
        Assert.NotNull(savedJob.CompletedAt);
        Assert.Contains("URI", savedJob.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(CrawlJobStatus.Completed)]
    [InlineData(CrawlJobStatus.Failed)]
    [InlineData(CrawlJobStatus.Canceled)]
    public async Task ProcessAsync_does_not_claim_terminal_jobs(CrawlJobStatus status)
    {
        await using var fixture = await Fixture.CreateAsync(_ => throw new InvalidOperationException("must not send"));
        var job = new CrawlJob { RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 0, Status = status };
        await fixture.AddJobAsync(job);

        await fixture.ProcessAsync(job.Id, CancellationToken.None);

        Assert.Equal(status, (await fixture.GetJobAsync(job.Id)).Status);
        Assert.Empty(await fixture.GetPagesAsync(job.Id));
    }

    [Fact]
    public async Task ProcessAsync_fails_the_job_when_the_root_page_cannot_be_crawled()
    {
        await using var fixture = await Fixture.CreateAsync(_ => TestHttp.Response(HttpStatusCode.NotFound, "text/html", "missing"));
        var job = new CrawlJob { RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 2 };
        await fixture.AddJobAsync(job);

        await fixture.ProcessAsync(job.Id, CancellationToken.None);

        var saved = await fixture.GetJobAsync(job.Id);
        Assert.Equal(CrawlJobStatus.Failed, saved.Status);
        Assert.Contains("HTTP 404", saved.FailureReason);
        Assert.Single(await fixture.GetPagesAsync(job.Id));
    }

    [Fact]
    public async Task ProcessAsync_adopts_the_redirect_target_as_the_crawl_root()
    {
        await using var fixture = await Fixture.CreateAsync(request => request.RequestUri!.Scheme == "http"
            ? TestHttp.Redirect(HttpStatusCode.MovedPermanently, "https://8.8.8.8/")
            : request.GetHtmlMessage());
        var job = new CrawlJob { RootUrl = "http://8.8.8.8/", MaxDepth = 1 };
        await fixture.AddJobAsync(job);

        await fixture.ProcessAsync(job.Id, CancellationToken.None);

        var saved = await fixture.GetJobAsync(job.Id);
        var pages = await fixture.GetPagesAsync(job.Id);
        Assert.Equal(CrawlJobStatus.Completed, saved.Status);
        Assert.Equal("https://8.8.8.8/", saved.RootUrl);
        Assert.Equal(2, pages.Count);
        Assert.Contains(pages, page => page.Url == "https://8.8.8.8/" && page.Depth == 0 && page.InternalLinks == 2);
        Assert.Contains(pages, page => page.Url == "https://8.8.8.8/about" && page.Depth == 1);
    }

    [Fact]
    public async Task ProcessAsync_records_pages_blocked_by_robots_txt_without_fetching_them()
    {
        var fetched = new List<string>();
        await using var fixture = await Fixture.CreateAsync(request =>
        {
            fetched.Add(request.RequestUri!.AbsolutePath);
            return request.RequestUri.AbsolutePath switch
            {
                "/robots.txt" => TestHttp.Response(HttpStatusCode.OK, "text/plain", "User-agent: *\nDisallow: /private"),
                "/" => TestHttp.Html("<a href='/private'>private</a><a href='/public'>public</a>"),
                _ => TestHttp.Html("<title>ok</title>")
            };
        }, new CrawlerOptions { RespectRobotsTxt = true, RequestDelay = TimeSpan.Zero });
        var job = new CrawlJob { RootUrl = fixture.RootUrl.AbsoluteUri, MaxDepth = 1 };
        await fixture.AddJobAsync(job);

        await fixture.ProcessAsync(job.Id, CancellationToken.None);

        var pages = await fixture.GetPagesAsync(job.Id);
        Assert.Equal(CrawlJobStatus.Completed, (await fixture.GetJobAsync(job.Id)).Status);
        var blocked = Assert.Single(pages, page => page.Url.EndsWith("/private", StringComparison.Ordinal));
        Assert.Equal(CrawledPageStatus.Skipped, blocked.Status);
        Assert.Equal("Blocked by robots.txt.", blocked.Error);
        Assert.DoesNotContain("/private", fetched);
        Assert.Contains("/public", fetched);
    }

    [Fact]
    public void TextLimits_truncates_long_values_and_nulls_blank_ones()
    {
        Assert.Equal(500, TextLimits.Limit(new string('x', 600), 500)!.Length);
        Assert.Equal("short", TextLimits.Limit("short", 500));
        Assert.Null(TextLimits.Limit("   ", 500));
        Assert.Null(TextLimits.Limit(null, 500));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly HttpClient _client;
        private readonly CrawlProcessor _processor;
        private readonly CrawlerDbContext _db;

        public Uri RootUrl { get; } = new("https://8.8.8.8/");
        public string LastMethod { get; private set; } = "";
        public Action? AfterResponse { get; set; }

        private Fixture(SqliteConnection connection, HttpClient client, CrawlerOptions options)
        {
            _connection = connection;
            _client = client;
            _db = new CrawlerDbContext(new DbContextOptionsBuilder<CrawlerDbContext>().UseSqlite(connection).Options);
            var settings = Options.Create(options);
            _processor = new CrawlProcessor(_db, new PageFetcher(client, new StubResolver(), settings),
                new HtmlPageParser(), settings, TimeProvider.System, NullLogger<CrawlProcessor>.Instance);
        }

        public static async Task<Fixture> CreateAsync(
            Func<HttpRequestMessage, HttpResponseMessage> send, CrawlerOptions? options = null)
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            Fixture? fixture = null;
            var client = new HttpClient(new SyncHandler((request, token) =>
            {
                token.ThrowIfCancellationRequested();
                fixture!.LastMethod = request.Method.Method;
                var response = send(request);
                fixture.AfterResponse?.Invoke();
                return response;
            }));
            // Robots handling is opt-in per test so unrelated tests make exactly the requests they expect.
            fixture = new Fixture(connection, client,
                options ?? new CrawlerOptions { RespectRobotsTxt = false, RequestDelay = TimeSpan.Zero });
            await fixture._db.Database.EnsureCreatedAsync();
            return fixture;
        }

        public async Task AddJobAsync(CrawlJob job)
        {
            _db.Jobs.Add(job);
            await _db.SaveChangesAsync();
        }

        public Task<CrawlJob> GetJobAsync(Guid id) => _db.Jobs.AsNoTracking().SingleAsync(job => job.Id == id);

        public Task<List<CrawledPage>> GetPagesAsync(Guid jobId) =>
            _db.Pages.AsNoTracking().Where(page => page.JobId == jobId).ToListAsync();

        public void SetJobStatus(Guid id, CrawlJobStatus status) =>
            _db.Jobs.Where(job => job.Id == id).ExecuteUpdate(updates => updates.SetProperty(job => job.Status, status));

        public Task ProcessAsync(Guid jobId, CancellationToken cancellationToken = default) =>
            _processor.ProcessAsync(new CrawlRequested(jobId), cancellationToken);

        public async ValueTask DisposeAsync()
        {
            await _db.DisposeAsync();
            _client.Dispose();
            await _connection.DisposeAsync();
        }
    }
}

internal static class HttpRequestsExtensions
{
    internal static HttpResponseMessage GetHtmlMessage(this HttpRequestMessage request) => request.RequestUri!.AbsolutePath == "/"
            ? TestHttp.Html("<a href='/about'>About</a><a href='/'>Home</a>")
            : TestHttp.Html("<title>About</title>");
}