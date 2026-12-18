using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace UrlCrawler.Infrastructure.Telemetry;

/// <summary>Shared ActivitySource and Meter. Names are registered with OpenTelemetry by AddCrawlerTelemetry.</summary>
public static class CrawlerTelemetry
{
    /// <summary>Name shared by the <see cref="Source"/> and <see cref="Meter"/>; registered with OpenTelemetry by <c>AddCrawlerTelemetry</c>.</summary>
    public const string Name = "UrlCrawler";

    /// <summary>Activity source for crawler spans (for example the worker's per-job trace).</summary>
    public static readonly ActivitySource Source = new(Name);

    /// <summary>Meter that owns all <c>urlcrawler.*</c> instruments below.</summary>
    public static readonly Meter Meter = new(Name);

    /// <summary>Counter of crawl jobs accepted by the API (<c>urlcrawler.jobs.created</c>).</summary>
    public static readonly Counter<long> JobsCreated =
        Meter.CreateCounter<long>("urlcrawler.jobs.created", description: "Crawl jobs accepted by the API.");
    /// <summary>Counter of pages processed, tagged by outcome status (<c>urlcrawler.pages.crawled</c>).</summary>
    public static readonly Counter<long> PagesCrawled =
        Meter.CreateCounter<long>("urlcrawler.pages.crawled", description: "Pages processed, tagged by status.");
    /// <summary>Counter of outbox events confirmed by the broker (<c>urlcrawler.outbox.published</c>).</summary>
    public static readonly Counter<long> OutboxPublished =
        Meter.CreateCounter<long>("urlcrawler.outbox.published", description: "Outbox events confirmed by the broker.");
    /// <summary>Histogram of finished crawl-job wall-clock durations, in seconds (<c>urlcrawler.job.duration</c>).</summary>
    public static readonly Histogram<double> JobDuration =
        Meter.CreateHistogram<double>("urlcrawler.job.duration", unit: "s", description: "Wall-clock time of finished crawl jobs.");
}
