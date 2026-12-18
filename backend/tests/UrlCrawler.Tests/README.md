# UrlCrawler.Tests

This xUnit v3 project tests UrlCrawler's .NET 11 API, domain, persistence infrastructure, outbox dispatcher, and crawl worker.

| Kind | Examples | Needs |
|---|---|---|
| Unit | URL/IP policy, robots rules, HTML parsing, fetcher behaviour, domain rules | nothing |
| Component | API endpoints (EF InMemory + fake broker), processor and mappings (SQLite), dispatcher/worker (mocked RabbitMQ, `FakeTimeProvider`) | nothing |
| Architecture | `ArchitectureTests` (NetArchTest) keep dependencies pointing inwards | nothing |
| Container-backed | `Integration/ContainerIntegrationTests.cs`: real SQL Server (unique index, atomic job claim, cancel race) and RabbitMQ (outbox → broker → worker) via Testcontainers | Docker, `RUN_DOCKER_TESTS=1` |

From the repository root, run:

```powershell
dotnet test .\backend\tests\UrlCrawler.Tests\UrlCrawler.Tests.csproj
$env:RUN_DOCKER_TESTS = "1"
dotnet test .\backend\tests\UrlCrawler.Tests\UrlCrawler.Tests.csproj --configuration Release --coverage --coverage-output-format cobertura --results-directory .\backend\tests\UrlCrawler.Tests\TestResults
```

Without `RUN_DOCKER_TESTS=1` the container tests are reported as skipped. The Microsoft.Testing.Platform coverage extension writes a Cobertura report under `TestResults`; use it as the source of truth for coverage. Time-dependent code (retry delays, backoff, polling) takes a `TimeProvider`, so tests advance a `FakeTimeProvider` instead of sleeping. Shared helpers (stub HTTP handlers, stub resolver) are in `TestSupport.cs`.
