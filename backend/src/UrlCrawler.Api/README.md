# UrlCrawler.Api

ASP.NET Core 10 minimal API for submitting UrlCrawler crawl jobs, listing jobs, retrieving job/page/link details, and canceling active jobs. URL validation enforces HTTP(S) and public destinations. Job and outbox-event writes share one SQL Server save; a separate hosted dispatcher publishes durable RabbitMQ messages. Route handlers are grouped in `ApiEndpoints` (`MapJobEndpoints`).

- **Cancel** loads the job and saves `Canceled` under an optimistic-concurrency check; if the worker finished first the endpoint returns the winning state instead of overwriting it.
- **Rate limiting:** `create-job` is partitioned per client IP. Enable `ForwardedHeaders:Enabled` when running behind nginx or another trusted proxy.
- **Health:** `/health` (database), `/health/live` (process), `/health/ready` (database + RabbitMQ).
- **Swagger:** served in Development or when `Swagger:Enabled=true`.

## Running

Run from the repository root with `dotnet run --project .\backend\src\UrlCrawler.Api\UrlCrawler.Api.csproj --launch-profile UrlCrawler`. Development settings assume SQL Server on LocalDB with Windows integrated authentication and local RabbitMQ with the guest account. Override `ConnectionStrings__CrawlerDb` and `RabbitMq__Uri` as needed; there is no connection string in the base `appsettings.json`. For deployment, inject settings through environment variables or a secret store; do not put production credentials in settings files.

## Tests

API integration tests run the real routes with an EF InMemory database and a fake broker; they need neither SQL Server nor RabbitMQ. See `tests/UrlCrawler.Tests/README.md`.
