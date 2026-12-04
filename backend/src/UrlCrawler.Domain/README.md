# UrlCrawler.Domain

UrlCrawler's dependency-light domain project defines crawl jobs, crawled pages/links, outbox messages, lifecycle statuses, `CrawlLimits`, and the `CrawlRequested` event (which optionally carries the W3C `traceparent`). `CrawlJob.Cancel` encapsulates the cancel transition; `Status` is an optimistic-concurrency token in the persistence model.

`PublicUrlPolicy` validates and normalizes HTTP(S) URLs, compares origins and sites, and classifies addresses: loopback, private, reserved, multicast, IPv4-mapped, and IPv6 ranges that embed or alias IPv4 (6to4, NAT64, Teredo, IPv4-compatible) are all rejected. Name resolution goes through `IHostResolver`, so the domain performs no network I/O.

An architecture test enforces that this assembly never depends on EF Core, RabbitMQ, OpenTelemetry, or the other projects. See `tests/UrlCrawler.Tests/README.md` for how to run the tests and read coverage.
