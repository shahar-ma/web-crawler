using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace UrlCrawler.Infrastructure;

/// <summary>Database creation/migration at startup, with retry for slow-starting database containers.</summary>
public static class DatabaseInitializer
{
    /// <summary>
    /// Applies EF migrations when the assembly contains any; otherwise falls back to
    /// EnsureCreated (demo mode, and the non-relational/SQLite providers used by tests).
    /// </summary>
    /// <param name="db">The context whose database should be created or migrated.</param>
    /// <param name="cancellationToken">Cancels the migration or creation operation.</param>
    /// <returns>A task that completes once the schema is ready.</returns>
    public static async Task InitializeAsync(CrawlerDbContext db, CancellationToken cancellationToken)
    {
        if (db.Database.IsRelational() && db.Database.GetMigrations().Any())
            await db.Database.MigrateAsync(cancellationToken);
        else
            await db.Database.EnsureCreatedAsync(cancellationToken);
    }

    /// <summary>Runs <paramref name="action"/>, retrying failures until the last attempt, whose exception propagates.</summary>
    /// <param name="action">The operation to attempt; receives <paramref name="cancellationToken"/>.</param>
    /// <param name="logger">Receives a warning, including the exception, for each failed attempt that will be retried.</param>
    /// <param name="maxAttempts">Total number of attempts, including the first.</param>
    /// <param name="delay">Fixed wait between attempts.</param>
    /// <param name="timeProvider">Clock used for the wait, so tests can control time.</param>
    /// <param name="cancellationToken">Stops retrying: a failure after cancellation, or cancellation during the wait, propagates instead of retrying.</param>
    /// <returns>A task that completes when an attempt succeeds.</returns>
    /// <exception cref="Exception">The exception from the final attempt, or from an attempt that fails after cancellation was requested.</exception>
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
