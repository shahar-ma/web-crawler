using Microsoft.EntityFrameworkCore;
using UrlCrawler.Domain;

namespace UrlCrawler.Infrastructure;

/// <summary>
/// EF Core context for crawl jobs, their pages and links, and the transactional outbox.
/// The provider is chosen by the caller (SQL Server in production; SQLite or InMemory in tests).
/// </summary>
/// <param name="options">Context options, including the database provider and connection.</param>
public sealed class CrawlerDbContext(DbContextOptions<CrawlerDbContext> options) : DbContext(options)
{
    /// <summary>Crawl jobs submitted through the API.</summary>
    public DbSet<CrawlJob> Jobs => Set<CrawlJob>();

    /// <summary>Pages fetched (or attempted) by crawl jobs.</summary>
    public DbSet<CrawledPage> Pages => Set<CrawledPage>();

    /// <summary>Links discovered on crawled pages.</summary>
    public DbSet<CrawledLink> Links => Set<CrawledLink>();

    /// <summary>Pending and recently published transactional-outbox messages.</summary>
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    /// <inheritdoc/>
    /// <remarks>
    /// Configures keys, string lengths, and indexes for all four entities. Notable rules:
    /// <see cref="CrawlJob.Status"/> is an optimistic-concurrency token, the
    /// (<see cref="CrawledPage.JobId"/>, <see cref="CrawledPage.UrlKey"/>) pair is unique so a
    /// page cannot be stored twice for one job, and pages/links cascade-delete with their parent.
    /// On SQLite, <see cref="CrawlJob.StartedAt"/> is stored as a <see cref="long"/> because that
    /// provider cannot order or compare <see cref="DateTimeOffset"/> values natively.
    /// </remarks>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CrawlJob>(entity =>
        {
            entity.HasKey(job => job.Id);
            entity.Property(job => job.RootUrl).HasMaxLength(2048);
            entity.Property(job => job.FailureReason).HasMaxLength(500);
            // Optimistic concurrency: a tracked status change (e.g. API cancel) must not silently
            // overwrite a transition the worker committed in the meantime.
            entity.Property(job => job.Status).IsConcurrencyToken();
            if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
                entity.Property(job => job.StartedAt).HasConversion<long>();
            entity.HasIndex(job => new { job.CreatedAt, job.Id });
            entity.HasMany(job => job.Pages).WithOne().HasForeignKey(page => page.JobId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CrawledPage>(entity =>
        {
            entity.HasKey(page => page.Id);
            entity.Property(page => page.Url).HasMaxLength(2048);
            // SHA-256 hex: always 64 ASCII characters, so char(64) instead of nvarchar(64).
            entity.Property(page => page.UrlKey).HasMaxLength(64).IsFixedLength().IsUnicode(false);
            entity.Property(page => page.Title).HasMaxLength(500);
            entity.Property(page => page.Error).HasMaxLength(500);
            entity.HasIndex(page => new { page.JobId, page.UrlKey }).IsUnique();
            entity.Ignore(page => page.DomainLinkRatio);
            entity.HasMany(page => page.Links).WithOne().HasForeignKey(link => link.PageId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CrawledLink>(entity =>
        {
            entity.HasKey(link => link.Id);
            entity.Property(link => link.TargetUrl).HasMaxLength(2048);
            entity.Property(link => link.AnchorText).HasMaxLength(500);
            entity.HasIndex(link => new { link.PageId, link.IsInternal });
        });

        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.HasKey(message => message.Id);
            entity.Property(message => message.Type).HasMaxLength(200);
            entity.HasIndex(message => new { message.PublishedAt, message.CreatedAt });
        });
    }
}
