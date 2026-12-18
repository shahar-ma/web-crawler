// Worker host startup: binds the "Crawler" options, registers the shared infrastructure
// (database, RabbitMQ, telemetry), the singleton page fetcher and HTML parser, the scoped
// crawl processor, and the RabbitMQ consumer hosted service. The connection string is
// required; the worker refuses to start without it.
using System.Net;
using UrlCrawler.Domain;
using UrlCrawler.Infrastructure;
using UrlCrawler.Infrastructure.Telemetry;
using UrlCrawler.Worker;

var builder = Host.CreateApplicationBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("CrawlerDb")
    ?? throw new InvalidOperationException("Configure the ConnectionStrings:CrawlerDb setting before starting the worker.");

builder.Services.AddCrawlerInfrastructure(connectionString);
builder.Services.AddCrawlerTelemetry(builder.Configuration, "urlcrawler-worker");
builder.Services.Configure<CrawlerOptions>(builder.Configuration.GetSection(CrawlerOptions.SectionName));

// One long-lived client. The handler re-resolves DNS for every new connection (and recycles pooled
// connections every few minutes), and its ConnectCallback refuses non-public addresses at connect time.
// Redirects are followed by PageFetcher so every hop is validated; proxies are disabled so the
// callback always sees the real destination.
builder.Services.AddSingleton(provider => new HttpClient(new SocketsHttpHandler
{
    AllowAutoRedirect = false,
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
    UseProxy = false,
    PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    ConnectTimeout = TimeSpan.FromSeconds(10),
    ConnectCallback = SafeSocketConnector.Create(provider.GetRequiredService<IHostResolver>())
})
{
    // Upper bound only; PageFetcher enforces the per-page budget from CrawlerOptions.PageTimeout.
    Timeout = TimeSpan.FromSeconds(60)
});
builder.Services.AddSingleton<IPageFetcher, PageFetcher>();
builder.Services.AddSingleton<IHtmlPageParser, HtmlPageParser>();
builder.Services.AddScoped<ICrawlProcessor, CrawlProcessor>();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
#pragma warning disable S6966
host.Run();
#pragma warning restore S6966
