# UrlCrawler.Worker

The .NET 10 hosted worker consumes durable `crawl-jobs` events from RabbitMQ, fetches bounded same-site HTML pages, and persists page/link results.

## Design

- `Worker` — consumer. Malformed messages are discarded; processing failures are requeued after an exponential backoff and parked in `crawl-jobs.dead` after five failures of the same job.
- `CrawlProcessor` — claims the job idempotently, runs a breadth-first crawl, saves each page, and completes or fails the job. A running job is reclaimed only when its worker looks dead (old `StartedAt` and no page saved recently). If the root page cannot be crawled the job fails with that reason. If the root redirects to another origin of the same site, the job's `RootUrl` is updated to the final origin.
- `PageFetcher` — HTTP GET with a per-page time budget, up to three same-site redirects (each hop re-validated), 2 MiB body cap, charset-aware decoding, and `robots.txt` retrieval.
- `HtmlPageParser` — title and link extraction (honours `<base href>`, de-duplicates links, discards non-HTTP(S) and oversized URLs).
- `RobotsPolicy` — `User-agent` groups, `Allow`/`Disallow` with `*` and `$`, longest match wins.
- `SafeSocketConnector` — `SocketsHttpHandler` connect callback that re-resolves the host and refuses non-public addresses, closing the DNS-rebinding window.

Limits: 25 pages per job, depth 0–3, 250 links per page. Behaviour is tuned under the `Crawler` configuration section (`UserAgent`, `RequestDelay`, `PageTimeout`, `RespectRobotsTxt`); set the User-Agent contact URL to your own deployment.

## Infrastructure and running

The worker depends on SQL Server for job/page/link state and RabbitMQ for job delivery. Run from the repository root with `dotnet run --project .\backend\src\UrlCrawler.Worker\UrlCrawler.Worker.csproj`. Development settings assume SQL Server on port 1433 with Windows integrated authentication and local RabbitMQ with the guest account. Override `ConnectionStrings__CrawlerDb` and `RabbitMq__Uri` as needed. For deployment, inject both values using environment variables or a secret store; do not place production credentials in settings files.

## Tests

`PageFetcher`, `HtmlPageParser`, `RobotsPolicy`, and `CrawlProcessor` are tested through public seams (no reflection): fetcher and parser tests use stub HTTP handlers, processor tests use SQLite, and worker tests use a mocked broker with a fake clock. See `tests/UrlCrawler.Tests/README.md`.
