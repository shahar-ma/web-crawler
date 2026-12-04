using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace UrlCrawler.Infrastructure.Telemetry;

/// <summary>Shared ActivitySource and Meter. Names are registered with OpenTelemetry by AddCrawlerTelemetry.</summary>
public static class CrawlerTelemetry
{
    public const string Name = "UrlCrawler";

    public static readonly ActivitySource Source = new(Name);
    public static readonly Meter Meter = new(Name);

    public static readonly Counter<long> JobsCreated =
        Meter.CreateCounter<long>("urlcrawler.jobs.created", description: "Crawl jobs accepted by the API.");
    public static readonly Counter<long> PagesCrawled =
        Meter.CreateCounter<long>("urlcrawler.pages.crawled", description: "Pages processed, tagged by status.");
    public static readonly Counter<long> OutboxPublished =
        Meter.CreateCounter<long>("urlcrawler.outbox.published", description: "Outbox events confirmed by the broker.");
    public static readonly Histogram<double> JobDuration =
        Meter.CreateHistogram<double>("urlcrawler.job.duration", unit: "s", description: "Wall-clock time of finished crawl jobs.");
}
