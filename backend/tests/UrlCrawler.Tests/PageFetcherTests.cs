using Microsoft.Extensions.Options;
using System.Net;
using UrlCrawler.Domain;
using UrlCrawler.Worker;

namespace UrlCrawler.Tests;

public sealed class PageFetcherTests
{
    private static readonly Uri Root = new("https://8.8.8.8/");

    private static PageFetcher CreateFetcher(
        Func<HttpRequestMessage, HttpResponseMessage> send, CrawlerOptions? options = null) =>
        new(new HttpClient(new SyncHandler((request, token) =>
            {
                token.ThrowIfCancellationRequested();
                return send(request);
            })),
            new StubResolver(),
            Options.Create(options ?? new CrawlerOptions()));

    [Fact]
    public async Task FetchAsync_returns_html_and_sends_the_configured_user_agent()
    {
        HttpRequestMessage? seen = null;
        var fetcher = CreateFetcher(request =>
        {
            seen = request;
            return TestHttp.Html("<title>Home</title>");
        });

        var result = await fetcher.FetchAsync(Root, CancellationToken.None);

        Assert.Equal(FetchOutcome.Success, result.Outcome);
        Assert.Contains("<title>Home</title>", result.Html);
        Assert.Equal("GET", seen!.Method.Method);
        Assert.Contains("UrlCrawler/1.0", string.Join(" ", seen.Headers.UserAgent));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "text/html", FetchOutcome.Failed, "HTTP 404")]
    [InlineData(HttpStatusCode.OK, "application/json", FetchOutcome.Skipped, "The response is not HTML.")]
    public async Task FetchAsync_records_http_failures_and_non_html_responses(
        HttpStatusCode status, string contentType, FetchOutcome expected, string error)
    {
        var fetcher = CreateFetcher(_ => TestHttp.Response(status, contentType, "text"));

        var result = await fetcher.FetchAsync(Root, CancellationToken.None);

        Assert.Equal(expected, result.Outcome);
        Assert.Equal(error, result.Error);
    }

    [Fact]
    public async Task FetchAsync_skips_html_response_without_a_content_type()
    {
        var fetcher = CreateFetcher(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<title>no type</title>") };
            response.Content.Headers.ContentType = null;
            return response;
        });

        var result = await fetcher.FetchAsync(Root, CancellationToken.None);

        Assert.Equal(FetchOutcome.Skipped, result.Outcome);
        Assert.Equal("The response is not HTML.", result.Error);
    }

    [Fact]
    public async Task FetchAsync_rejects_declared_and_streamed_oversize_documents()
    {
        var declared = CreateFetcher(_ =>
        {
            var response = TestHttp.Html("x");
            response.Content.Headers.ContentLength = CrawlLimits.MaxHtmlBytes + 1;
            return response;
        });
        var streamed = CreateFetcher(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new OversizedContent() };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/html");
            return response;
        });

        foreach (var fetcher in new[] { declared, streamed })
        {
            var result = await fetcher.FetchAsync(Root, CancellationToken.None);
            Assert.Equal(FetchOutcome.Skipped, result.Outcome);
            Assert.Equal("The HTML document exceeds the 2 MB limit.", result.Error);
        }
    }

    [Fact]
    public async Task FetchAsync_rejects_non_public_hosts_without_sending_a_request()
    {
        var fetcher = CreateFetcher(_ => throw new InvalidOperationException("must not send"));

        var result = await fetcher.FetchAsync(new Uri("http://192.168.1.1/"), CancellationToken.None);

        Assert.Equal(FetchOutcome.Failed, result.Outcome);
        Assert.Equal("The URL resolves to a non-public address.", result.Error);
    }

    [Fact]
    public async Task FetchAsync_records_network_errors_but_propagates_requested_cancellation()
    {
        var failing = CreateFetcher(_ => throw new HttpRequestException("network error"));
        var failed = await failing.FetchAsync(Root, CancellationToken.None);
        Assert.Equal(FetchOutcome.Failed, failed.Outcome);
        Assert.Equal("network error", failed.Error);

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => failing.FetchAsync(Root, cancellation.Token));
    }

    [Theory]
    [InlineData("task-canceled")]
    [InlineData("socket")]
    public async Task FetchAsync_records_transport_exceptions(string exceptionKind)
    {
        var fetcher = CreateFetcher(_ => exceptionKind switch
        {
            "task-canceled" => throw new TaskCanceledException("request timed out"),
            "socket" => throw new System.Net.Sockets.SocketException(),
            _ => throw new InvalidOperationException("unexpected test input")
        });

        var result = await fetcher.FetchAsync(Root, CancellationToken.None);

        Assert.Equal(FetchOutcome.Failed, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public async Task FetchAsync_times_out_when_the_response_never_arrives()
    {
        var fetcher = new PageFetcher(
            new HttpClient(new AsyncHandler(async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return new HttpResponseMessage();
            })),
            new StubResolver(),
            Options.Create(new CrawlerOptions { PageTimeout = TimeSpan.FromMilliseconds(100) }));

        var result = await fetcher.FetchAsync(Root, CancellationToken.None);

        Assert.Equal(FetchOutcome.Failed, result.Outcome);
        Assert.Equal("The request timed out.", result.Error);
    }

    [Fact]
    public async Task FetchAsync_follows_same_site_redirects_and_reports_the_final_url()
    {
        var requested = new List<string>();
        var fetcher = CreateFetcher(request =>
        {
            requested.Add(request.RequestUri!.AbsoluteUri);
            return request.RequestUri.Scheme == "http"
                ? TestHttp.Redirect(HttpStatusCode.MovedPermanently, "https://8.8.8.8/home")
                : TestHttp.Html("<title>Final</title>");
        });

        var result = await fetcher.FetchAsync(new Uri("http://8.8.8.8/"), CancellationToken.None);

        Assert.Equal(FetchOutcome.Success, result.Outcome);
        Assert.Equal("https://8.8.8.8/home", result.FinalUrl.AbsoluteUri);
        Assert.Equal(["http://8.8.8.8/", "https://8.8.8.8/home"], requested);
    }

    [Fact]
    public async Task FetchAsync_stops_after_too_many_redirects()
    {
        var fetcher = CreateFetcher(request =>
            TestHttp.Redirect(HttpStatusCode.Found, $"/next{Random.Shared.Next()}"));

        var result = await fetcher.FetchAsync(Root, CancellationToken.None);

        Assert.Equal(FetchOutcome.Failed, result.Outcome);
        Assert.Equal("Too many redirects.", result.Error);
    }

    [Theory]
    [InlineData("https://1.1.1.1/")]          // different site
    [InlineData("http://192.168.1.1/")]       // private address
    [InlineData("ftp://8.8.8.8/file")]        // unsupported scheme
    public async Task FetchAsync_refuses_redirects_that_leave_the_site(string location)
    {
        var fetcher = CreateFetcher(_ => TestHttp.Redirect(HttpStatusCode.Found, location));

        var result = await fetcher.FetchAsync(Root, CancellationToken.None);

        Assert.Equal(FetchOutcome.Failed, result.Outcome);
        Assert.Equal("The redirect leaves the site or uses an unsupported scheme.", result.Error);
    }

    [Fact]
    public async Task FetchAsync_decodes_the_declared_charset()
    {
        var fetcher = CreateFetcher(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(System.Text.Encoding.Latin1.GetBytes("<title>caf\u00e9</title>"))
            };
            response.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse("text/html; charset=iso-8859-1");
            return response;
        });

        var result = await fetcher.FetchAsync(Root, CancellationToken.None);

        Assert.Contains("caf\u00e9", result.Html);
    }

    [Fact]
    public async Task FetchRobotsTxtAsync_returns_the_body_and_null_when_missing()
    {
        var present = CreateFetcher(request =>
        {
            Assert.Equal("/robots.txt", request.RequestUri!.AbsolutePath);
            return TestHttp.Response(HttpStatusCode.OK, "text/plain", "User-agent: *\nDisallow: /private");
        });
        var missing = CreateFetcher(_ => TestHttp.Response(HttpStatusCode.NotFound, "text/plain", "nope"));
        var broken = CreateFetcher(_ => throw new HttpRequestException("down"));

        Assert.Contains("Disallow: /private", await present.FetchRobotsTxtAsync(Root, CancellationToken.None));
        Assert.Null(await missing.FetchRobotsTxtAsync(Root, CancellationToken.None));
        Assert.Null(await broken.FetchRobotsTxtAsync(Root, CancellationToken.None));
    }
}
