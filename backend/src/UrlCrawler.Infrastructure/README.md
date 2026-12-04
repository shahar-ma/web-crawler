# UrlCrawler.Infrastructure

Shared persistence, messaging and telemetry for UrlCrawler.

- `CrawlerDbContext` maps jobs, pages, links, and outbox events to EF Core/SQL Server, including cascades, query indexes, a concurrency token on `CrawlJob.Status`, and a `char(64)` ASCII page key.
- `DatabaseInitializer` migrates (when migrations exist) or creates the schema, with a retry helper used at API start-up.
- `OutboxDispatcher` publishes durable RabbitMQ events and marks them published only after broker confirmation (at-least-once; run one dispatcher per database). Published rows are purged after seven days. Delays use `TimeProvider` so tests can control time.
- RabbitMQ access is exposed through `IRabbitConnectionProvider` for testability; name resolution through `IHostResolver` (`SystemHostResolver`).
- `Telemetry/` holds the shared `ActivitySource`/`Meter` (`urlcrawler.*` metrics) and `AddCrawlerTelemetry`, which exports over OTLP only when `Otlp:Endpoint` is configured.
- `CrawlerDbContextFactory` supports `dotnet ef`; see the backend README for creating the initial migration.

Tests: SQLite verifies relational mappings and the concurrency token, dispatcher tests use mocked RabbitMQ with EF InMemory and a fake clock, and Docker-backed tests (`RUN_DOCKER_TESTS=1`) exercise real SQL Server and RabbitMQ. See `tests/UrlCrawler.Tests/README.md`.
