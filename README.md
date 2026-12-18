# UrlCrawler — job-based web crawler

UrlCrawler is a small full-stack crawler demo: submit a public URL, follow its same-site links to a bounded depth, and inspect crawl progress, page results, and domain-link ratios.

## Run the full stack on Windows

Install Docker Desktop with Compose, then run these commands from the repository root in PowerShell:

```powershell
$env:MSSQL_SA_PASSWORD = Read-Host "SQL Server sa password (8+ chars, upper/lower/digit)"
$env:CRAWLER_DB_PASSWORD = Read-Host "Application DB login password (letters, digits, _ or -)"
$env:RABBITMQ_PASSWORD = Read-Host "RabbitMQ password (letters, digits, _ or -)"
docker compose up --build
```

Open the dashboard at <http://localhost:3000>. The API and Swagger UI are available at <http://localhost:5080> and <http://localhost:5080/swagger> (also proxied at <http://localhost:3000/swagger>); RabbitMQ management is at <http://localhost:15672> (user `crawler`).

The API and worker connect with a least-privilege `crawler_app` login that the one-shot `sqlserver-init` service creates (`docker/sqlserver/init.sql`); only the SQL Server container uses `sa`. Use the same passwords on subsequent starts while the named volumes exist. If you previously ran an older version of this stack, run `docker compose down -v` once so the database is re-created. Passwords are embedded in a connection string / AMQP URI, so use URL-safe characters without quotes. Credentials are never committed; use a secret manager in production and do not expose this Compose stack to an untrusted network.

### Optional: traces

```powershell
$env:OTLP_ENDPOINT = "http://jaeger:4317"
docker compose --profile observability up --build
```

Open Jaeger at <http://localhost:16686>. One trace spans the API request, the outbox event and the worker's crawl.

## Architecture

```mermaid
flowchart LR
  UI[React + Vite / nginx] -->|REST| API[ASP.NET Core 11 API]
  API -->|job + outbox transaction| SQL[(SQL Server)]
  SQL -->|outbox dispatcher| MQ{{RabbitMQ}}
  MQ --> Worker[.NET 11 crawl worker]
  MQ -. repeated failures .-> DLQ{{crawl-jobs.dead}}
  Worker -->|pages and links| SQL
```

- **API:** minimal REST endpoints for job creation, paginated history, job details, page-link lookup, cancellation, and health (`/health`, `/health/live`, `/health/ready`). Job creation is rate limited per client address.
- **Messaging:** a SQL-backed transactional outbox publishes durable RabbitMQ events (at-least-once; the worker claims jobs idempotently). Failed deliveries are retried with exponential backoff and parked in a dead-letter queue after repeated failures.
- **Crawler:** same-site, bounded-depth breadth-first crawl; 25 pages/job, 250 links/page, 2 MB HTML/page; honours `robots.txt` and a per-request delay; follows up to 3 same-site redirects, validating every hop; every connection is checked against the public-address policy at connect time (no DNS-rebinding window).
- **Persistence:** EF Core 11 and SQL Server, with indexes for history, page deduplication, and link lookups. `CrawlJob.Status` is a concurrency token so the API cannot overwrite a worker transition. The schema is created with `EnsureCreated` until you add a migration — see the backend README.
- **Observability:** OpenTelemetry traces and metrics (ASP.NET Core, HttpClient, EF Core, plus `urlcrawler.*` meters), W3C trace context carried through the outbox, JSON console logs with a `JobId` scope in Compose.
- **Frontend:** React + TypeScript dashboard with adaptive polling, job history, progress, expandable links, and a responsive, keyboard-accessible layout.
- **Operations:** Docker Compose health checks, GitHub Actions (backend tests incl. container-backed integration tests, frontend lint/test/build, image build + Trivy vulnerability scan, CodeQL) and Dependabot (NuGet, npm, Dockerfiles, Compose images, Actions).
- **Code documentation:** every public/internal/protected C# member carries XML documentation, enforced as a build error (CS1591) under `backend/src`; every exported TypeScript declaration under `frontend/src` carries TSDoc, enforced by `npm run lint`.

The public-host check is defense in depth, not a complete network sandbox; production deployments should also enforce outbound network policy at the infrastructure layer.

## Develop, test, and inspect backend coverage (PowerShell)

The backend targets .NET 11. CI installs the .NET 11 SDK: the test projects use xUnit v3/Microsoft.Testing.Platform, and the repository-level `global.json` pins the SDK band (11.0.100, rolling forward to the latest feature band) and opts `dotnet test` into the Microsoft.Testing.Platform runner. Shared build settings and the target framework live in `backend/Directory.Build.props`; NuGet versions are centralized in `backend/Directory.Packages.props` (Central Package Management), so project files reference packages without versions.

```powershell
dotnet build .\backend\UrlCrawler.sln --configuration Release
dotnet test .\backend\UrlCrawler.sln --configuration Release --no-build
$env:RUN_DOCKER_TESTS = "1"   # also run the SQL Server / RabbitMQ container tests (needs Docker)
dotnet test .\backend\tests\UrlCrawler.Tests\UrlCrawler.Tests.csproj --configuration Release --coverage --coverage-output-format cobertura --results-directory .\backend\tests\UrlCrawler.Tests\TestResults
Set-Location .\frontend
npm.cmd ci
npm.cmd run lint
npm.cmd run build
```

The coverage command writes a Cobertura report under `backend/tests/UrlCrawler.Tests/TestResults`; read the numbers from that report rather than from documentation, which would go stale. The build does not enforce a coverage threshold.

The frontend has lint, Vitest unit tests (`npm.cmd test` from `frontend`), and a production-build check. For frontend hot reload, start the API and worker in separate terminals, then run `npm.cmd run dev` from `frontend`; Vite proxies `/api`, `/health` and `/swagger` to `http://localhost:5080`.

## Repository layout

- `backend/UrlCrawler.sln` — .NET solution (Visual Studio `.sln` format).
- `backend/src/` — API, worker, domain, and infrastructure projects.
- `backend/tests/` — xUnit tests (unit, API integration, architecture rules, container-backed integration).
- `frontend/` — React + TypeScript application and nginx container configuration.
- `docker/` — container bootstrap scripts.
- `docker-compose.yml` — the single Compose file for the local stack: SQL Server 2025, RabbitMQ 4.4, API, worker, frontend, and the optional Jaeger v2 trace viewer (observability profile).
