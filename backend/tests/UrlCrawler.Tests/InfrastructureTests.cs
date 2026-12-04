using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using UrlCrawler.Domain;
using UrlCrawler.Infrastructure;

namespace UrlCrawler.Tests;

public sealed class InfrastructureTests
{
    [Fact]
    public async Task DbContext_configures_relations_indexes_and_cascades()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(CancellationToken.None);
        var options = new DbContextOptionsBuilder<CrawlerDbContext>().UseSqlite(connection).Options;
        await using var db = new CrawlerDbContext(options);
        await db.Database.EnsureCreatedAsync(CancellationToken.None);

        var job = new CrawlJob { RootUrl = "https://example.com", MaxDepth = 1 };
        var page = new CrawledPage { JobId = job.Id, Url = job.RootUrl, UrlKey = "key" };
        page.Links.Add(new CrawledLink { TargetUrl = "https://example.com/next" });
        job.Pages.Add(page);
        db.Jobs.Add(job);
        db.Outbox.Add(new OutboxMessage { Type = "event", Payload = "{}" });
        await db.SaveChangesAsync(CancellationToken.None);

        Assert.Equal(1, await db.Pages.CountAsync(CancellationToken.None));
        Assert.Equal(1, await db.Links.CountAsync(CancellationToken.None));
        Assert.Equal(1, await db.Outbox.CountAsync(CancellationToken.None));
        Assert.DoesNotContain("DomainLinkRatio", db.Model.FindEntityType(typeof(CrawledPage))!.GetProperties()
            .Select(property => property.Name));

        db.Jobs.Remove(job);
        await db.SaveChangesAsync(CancellationToken.None);
        Assert.Equal(0, await db.Pages.CountAsync(CancellationToken.None));
        Assert.Equal(0, await db.Links.CountAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Cancel_fails_with_a_concurrency_error_when_the_worker_changed_the_status_first()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(CancellationToken.None);
        var options = new DbContextOptionsBuilder<CrawlerDbContext>().UseSqlite(connection).Options;
        await using var api = new CrawlerDbContext(options);
        await api.Database.EnsureCreatedAsync(CancellationToken.None);
        var seeded = new CrawlJob { RootUrl = "https://example.com", MaxDepth = 1, Status = CrawlJobStatus.Running };
        api.Jobs.Add(seeded);
        await api.SaveChangesAsync(CancellationToken.None);
        api.ChangeTracker.Clear();

        var tracked = await api.Jobs.SingleAsync(job => job.Id == seeded.Id, CancellationToken.None);
        await using (var worker = new CrawlerDbContext(options))
        {
            await worker.Jobs.Where(job => job.Id == seeded.Id).ExecuteUpdateAsync(
                updates => updates.SetProperty(job => job.Status, CrawlJobStatus.Completed), CancellationToken.None);
        }

        Assert.True(tracked.Cancel(DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => api.SaveChangesAsync(CancellationToken.None));
    }

    [Fact]
    public void Status_is_a_concurrency_token_and_url_key_is_fixed_length_ascii()
    {
        var options = new DbContextOptionsBuilder<CrawlerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        using var db = new CrawlerDbContext(options);

        var status = db.Model.FindEntityType(typeof(CrawlJob))!.FindProperty(nameof(CrawlJob.Status))!;
        var key = db.Model.FindEntityType(typeof(CrawledPage))!.FindProperty(nameof(CrawledPage.UrlKey))!;

        Assert.True(status.IsConcurrencyToken);
        Assert.Equal(64, key.GetMaxLength());
        Assert.False(key.IsUnicode());
        Assert.True(key.IsFixedLength());
    }

    [Fact]
    public void Infrastructure_registration_adds_database_provider_resolver_and_connection_provider()
    {
        var services = new ServiceCollection();

        services.AddCrawlerInfrastructure("Data Source=localhost;Initial Catalog=crawler");

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(CrawlerDbContext));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(RabbitConnectionProvider));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IHostResolver));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(TimeProvider));
    }

    [Fact]
    public void Outbox_registration_adds_hosted_service()
    {
        var services = new ServiceCollection();

        services.AddOutboxDispatcher();

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService));
    }

    [Fact]
    public void Rabbit_connection_provider_requires_uri_configuration()
    {
        var configuration = new ConfigurationBuilder().Build();

        var exception = Assert.Throws<InvalidOperationException>(() => new RabbitConnectionProvider(configuration));

        Assert.Contains("RabbitMq:Uri", exception.Message);
    }

    [Fact]
    public void Rabbit_connection_provider_rejects_malformed_uri()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["RabbitMq:Uri"] = "not a uri" }).Build();

        Assert.Throws<UriFormatException>(() => new RabbitConnectionProvider(configuration));
    }

    [Fact]
    public async Task DatabaseInitializer_creates_the_schema_when_no_migrations_exist()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(CancellationToken.None);
        await using var db = new CrawlerDbContext(new DbContextOptionsBuilder<CrawlerDbContext>().UseSqlite(connection).Options);

        await DatabaseInitializer.InitializeAsync(db, CancellationToken.None);

        Assert.Equal(0, await db.Jobs.CountAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RetryAsync_retries_until_the_action_succeeds()
    {
        var attempts = 0;

        await DatabaseInitializer.RetryAsync(
            _ => ++attempts < 3 ? throw new InvalidOperationException("not ready") : Task.CompletedTask,
            NullLogger.Instance, maxAttempts: 5, TimeSpan.Zero, TimeProvider.System, CancellationToken.None);

        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task RetryAsync_rethrows_the_last_failure_when_attempts_are_exhausted()
    {
        var attempts = 0;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseInitializer.RetryAsync(
            _ => throw new InvalidOperationException($"attempt {++attempts}"),
            NullLogger.Instance, maxAttempts: 3, TimeSpan.Zero, TimeProvider.System, CancellationToken.None));

        Assert.Equal(3, attempts);
        Assert.Equal("attempt 3", exception.Message);
    }
}
