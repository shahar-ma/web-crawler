# URLCrawler backend

URLCrawler is a .NET 11 backend for submitting and tracking bounded website crawls. The REST API validates public HTTP/HTTPS URLs, creates crawl jobs, exposes job/page/link history, and supports cancellation. A worker consumes queued jobs, fetches same-origin pages, extracts titles and links, and stores crawl results.

## Architecture and infrastructure

- **API (`src/UrlCrawler.Api`)** — ASP.NET Core minimal APIs: job creation, listing, details, page links, cancellation, health (`/health` database, `/health/live`, `/health/ready` database + broker), Swagger. Handlers live in `ApiEndpoints`. Job creation is rate limited per client IP (`RateLimiting:CreateJobPermitsPerMinute`); set `ForwardedHeaders:Enabled=true` only behind a trusted reverse proxy.
- **Domain (`src/UrlCrawler.Domain`)** — entities, `CrawlLimits`, `CrawlRequested`, `IHostResolver`, and `PublicUrlPolicy` (URL parsing, normalization, same-origin/same-site checks, public-address classification including IPv6 transition ranges). No I/O.
- **Infrastructure (`src/UrlCrawler.Infrastructure`)** — EF Core SQL Server persistence, `DatabaseInitializer`, the transactional outbox dispatcher (at-least-once, purges published rows after 7 days), the RabbitMQ connection provider, the system DNS resolver, and OpenTelemetry setup (`CrawlerTelemetry`).
- **Worker (`src/UrlCrawler.Worker`)** — RabbitMQ consumer and crawl processor, split into `PageFetcher` (HTTP, redirects, robots.txt, size/time limits), `HtmlPageParser`, `RobotsPolicy`, and `SafeSocketConnector` (connect-time public-address enforcement). Limits: 25 pages per job, depth 0–3, 250 links per page, 2 MiB per HTML response, up to 3 same-site redirects, 20 s per page. Options live under the `Crawler` configuration section.
- **Tests (`tests/UrlCrawler.Tests`)** — see its README.

Package versions are centralized in `Directory.Packages.props` and shared build settings (including the `net11.0` target framework) in `Directory.Build.props`, both in this directory; project files carry only project-specific settings. XML documentation is required on public/internal/protected members under `src/` (CS1591 is a build error there).

SQL Server and RabbitMQ are required at runtime. Configure `ConnectionStrings__CrawlerDb` and `RabbitMq__Uri` for both API and worker (there is no default connection string). Set `Otlp__Endpoint` to export traces and metrics over OTLP. Use the PowerShell instructions in the repository README to run the full stack.

## Database schema and migrations

`DatabaseInitializer` applies EF migrations when the Infrastructure assembly contains any, and otherwise falls back to `EnsureCreated` (demo mode). To switch to migrations, install the tool once and create the initial migration against the current model:

```powershell
dotnet tool install --global dotnet-ef --version 11.0.1
dotnet ef migrations add InitialCreate --project .\backend\src\UrlCrawler.Infrastructure --startup-project .\backend\src\UrlCrawler.Infrastructure
```

The design-time factory reads `ConnectionStrings__CrawlerDb` (defaulting to LocalDB). Databases created earlier by `EnsureCreated` have no migration history; recreate them (`docker compose down -v` for the Compose stack) before adopting migrations.

## Build, test, and coverage

From this backend directory:

```powershell
dotnet build .\UrlCrawler.sln --configuration Release
dotnet test .\tests\UrlCrawler.Tests\UrlCrawler.Tests.csproj --configuration Release
$env:RUN_DOCKER_TESTS = "1"   # include the SQL Server / RabbitMQ container tests (Docker required)
dotnet test .\tests\UrlCrawler.Tests\UrlCrawler.Tests.csproj --configuration Release --coverage --coverage-output-format cobertura --results-directory .\tests\UrlCrawler.Tests\TestResults
```

The Cobertura report is written under `tests/UrlCrawler.Tests/TestResults`. Inspect class and line details there after each run; aggregate percentages alone can hide uncovered branches. Coverage is not enforced by the build, and figures are intentionally not duplicated in the documentation.
