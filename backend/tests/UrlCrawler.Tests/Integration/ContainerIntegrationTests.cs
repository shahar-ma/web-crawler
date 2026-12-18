using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Text.Json;
using Testcontainers.MsSql;
using Testcontainers.RabbitMq;
using UrlCrawler.Domain;
using UrlCrawler.Infrastructure;
using UrlCrawler.Worker;

namespace UrlCrawler.Tests.Integration;

// These tests exercise the real SQL Server and RabbitMQ behaviour that the InMemory/SQLite/mocked unit
// tests cannot prove (unique index enforcement, atomic job claiming, broker round trip).
// They need Docker and run only when RUN_DOCKER_TESTS=1 (the CI workflow sets it).

public sealed class SqlServerFixture : IAsyncLifetime
{
    private MsSqlContainer? _container;

    public string ConnectionString => _container!.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        if (!DockerTests.Enabled)
            return;
        _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-latest").Build();
        await _container.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
            await _container.DisposeAsync();
    }

    public async Task<CrawlerDbContext> CreateDatabaseAsync()
    {
        // One database per test keeps tests independent while sharing a single container.
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(ConnectionString)
        {
            InitialCatalog = $"crawler_{Guid.NewGuid():N}"
        };
        var db = CreateContext(builder.ConnectionString);
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    public static CrawlerDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<CrawlerDbContext>().UseSqlServer(connectionString).Options);
}

public sealed class SqlServerIntegrationTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Unique_index_rejects_the_same_url_twice_within_a_job()
    {
        Assert.SkipUnless(DockerTests.Enabled, DockerTests.SkipReason);
        await using var db = await sql.CreateDatabaseAsync();
        var job = new CrawlJob { RootUrl = "https://example.com/", MaxDepth = 1 };
        job.Pages.Add(new CrawledPage { JobId = job.Id, Url = "https://example.com/", UrlKey = new string('A', 64) });
        job.Pages.Add(new CrawledPage { JobId = job.Id, Url = "https://example.com/#x", UrlKey = new string('A', 64) });
        db.Jobs.Add(job);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Only_one_of_two_concurrent_workers_claims_a_queued_job()
    {
        Assert.SkipUnless(DockerTests.Enabled, DockerTests.SkipReason);
        await using var seed = await sql.CreateDatabaseAsync();
        var connectionString = seed.Database.GetConnectionString()!;
        var job = new CrawlJob { RootUrl = "https://8.8.8.8/", MaxDepth = 0 };
        seed.Jobs.Add(job);
        await seed.SaveChangesAsync(CancellationToken.None);

        var fetcher = new CountingFetcher();
        async Task RunWorkerAsync()
        {
            await using var db = SqlServerFixture.CreateContext(connectionString);
            var processor = new CrawlProcessor(db, fetcher, new HtmlPageParser(),
                Options.Create(new CrawlerOptions { RespectRobotsTxt = false, RequestDelay = TimeSpan.Zero }),
                TimeProvider.System, NullLogger<CrawlProcessor>.Instance);
            await processor.ProcessAsync(new CrawlRequested(job.Id), CancellationToken.None);
        }

        await Task.WhenAll(RunWorkerAsync(), RunWorkerAsync(), RunWorkerAsync());

        Assert.Equal(1, fetcher.Calls);
        await using var verify = SqlServerFixture.CreateContext(connectionString);
        Assert.Equal(CrawlJobStatus.Completed, (await verify.Jobs.SingleAsync(item => item.Id == job.Id, CancellationToken.None)).Status);
        Assert.Equal(1, await verify.Pages.CountAsync(page => page.JobId == job.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Cancel_does_not_overwrite_a_job_the_worker_already_completed()
    {
        Assert.SkipUnless(DockerTests.Enabled, DockerTests.SkipReason);
        await using var api = await sql.CreateDatabaseAsync();
        var connectionString = api.Database.GetConnectionString()!;
        var job = new CrawlJob { RootUrl = "https://example.com/", MaxDepth = 0, Status = CrawlJobStatus.Running };
        api.Jobs.Add(job);
        await api.SaveChangesAsync(CancellationToken.None);
        api.ChangeTracker.Clear();

        var tracked = await api.Jobs.SingleAsync(item => item.Id == job.Id, CancellationToken.None);
        await using (var worker = SqlServerFixture.CreateContext(connectionString))
        {
            await worker.Jobs.Where(item => item.Id == job.Id)
                .ExecuteUpdateAsync(updates => updates.SetProperty(item => item.Status, CrawlJobStatus.Completed), CancellationToken.None);
        }

        tracked.Cancel(DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => api.SaveChangesAsync(CancellationToken.None));
    }

    private sealed class CountingFetcher : IPageFetcher
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);

        public async Task<FetchResult> FetchAsync(Uri url, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            await Task.Delay(200, cancellationToken); // hold the claim long enough for the others to try
            return new FetchResult(FetchOutcome.Success, url, Html: "<title>ok</title>");
        }

        public Task<string?> FetchRobotsTxtAsync(Uri origin, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(null);
    }
}

public sealed class RabbitMqFixture : IAsyncLifetime
{
    private RabbitMqContainer? _container;

    public string Uri => _container!.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        if (!DockerTests.Enabled)
            return;
        _container = new RabbitMqBuilder("rabbitmq:4.4.2-management").Build();
        await _container.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
            await _container.DisposeAsync();
    }
}

public sealed class RabbitMqIntegrationTests(RabbitMqFixture rabbit) : IClassFixture<RabbitMqFixture>
{
    [Fact]
    public async Task Outbox_event_travels_through_the_broker_to_the_worker()
    {
        Assert.SkipUnless(DockerTests.Enabled, DockerTests.SkipReason);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["RabbitMq:Uri"] = rabbit.Uri }).Build();
        var connections = new RabbitConnectionProvider(configuration);

        var received = new TaskCompletionSource<CrawlRequested>(TaskCreationOptions.RunContinuationsAsynchronously);
        var services = new ServiceCollection();
        var databaseName = Guid.NewGuid().ToString();
        services.AddDbContext<CrawlerDbContext>(options => options.UseInMemoryDatabase(databaseName));
        services.AddScoped<ICrawlProcessor>(_ => new CapturingProcessor(received));
        await using var provider = services.BuildServiceProvider();

        var jobId = Guid.NewGuid();
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrawlerDbContext>();
            db.Outbox.Add(new OutboxMessage
            {
                Type = OutboxDispatcher.EventType,
                Payload = JsonSerializer.Serialize(new CrawlRequested(jobId, "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01"))
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }

        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();
        using var dispatcher = new OutboxDispatcher(scopeFactory, connections, TimeProvider.System, NullLogger<OutboxDispatcher>.Instance);
        using var worker = new Worker.Worker(connections, scopeFactory, TimeProvider.System, NullLogger<Worker.Worker>.Instance);
        CrawlRequested message;
        try
        {
            await dispatcher.StartAsync(CancellationToken.None);
            await worker.StartAsync(CancellationToken.None);
            message = await received.Task.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None);
        }
        finally
        {
            await dispatcher.StopAsync(CancellationToken.None);
            await worker.StopAsync(CancellationToken.None);
        }

        Assert.Equal(jobId, message.JobId);
        Assert.Equal("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01", message.TraceParent);
    }

    private sealed class CapturingProcessor(TaskCompletionSource<CrawlRequested> received) : ICrawlProcessor
    {
        public Task ProcessAsync(CrawlRequested message, CancellationToken cancellationToken)
        {
            received.TrySetResult(message);
            return Task.CompletedTask;
        }
    }
}
