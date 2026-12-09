using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace UrlCrawler.Infrastructure;

public static class DatabaseInitializer
{
    /// <summary>
    /// Applies EF migrations when the assembly contains any; otherwise falls back to
    /// EnsureCreated (demo mode, and the non-relational/SQLite providers used by tests).
    /// </summary>
    public static async Task InitializeAsync(CrawlerDbContext db, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational() && db.Database.GetMigrations().Any())
            await db.Database.MigrateAsync(cancellationToken);
        else
            await db.Database.EnsureCreatedAsync(cancellationToken);
    }

    /// <summary>Runs <paramref name="action"/>, retrying failures until the last attempt, whose exception propagates.</summary>
    public static async Task RetryAsync(
        Func<CancellationToken, Task> action,
        ILogger logger,
        int maxAttempts,
        TimeSpan delay,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await action(cancellationToken);
                return;
            }
            catch (Exception exception) when (attempt < maxAttempts && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Database initialization attempt {Attempt} of {MaxAttempts} failed", attempt, maxAttempts);
                await Task.Delay(delay, timeProvider, cancellationToken);
            }
        }
    }
}
