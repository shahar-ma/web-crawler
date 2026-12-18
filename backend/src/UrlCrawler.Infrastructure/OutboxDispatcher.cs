using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using System.Text;
using UrlCrawler.Infrastructure.Telemetry;

namespace UrlCrawler.Infrastructure;

/// <summary>
/// Publishes pending outbox rows to RabbitMQ with publisher confirms. Delivery is at-least-once:
/// a crash between the broker confirm and the database save republishes the rows, which is safe
/// because the worker claims jobs idempotently. Run a single dispatcher instance per database.
/// </summary>
/// <param name="scopeFactory">Creates a DI scope per batch so each poll uses a fresh <see cref="CrawlerDbContext"/>.</param>
/// <param name="connectionProvider">Opens the RabbitMQ connection used for publishing.</param>
/// <param name="timeProvider">Clock for poll/reconnect delays and published-row retention, so tests can control time.</param>
/// <param name="logger">Logs publish failures and retention purges.</param>
public sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    IRabbitConnectionProvider connectionProvider,
    TimeProvider timeProvider,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    /// <summary>Durable RabbitMQ queue that crawl-request events are published to and the worker consumes from.</summary>
    public const string QueueName = "crawl-jobs";

    /// <summary>Value stored in <c>OutboxMessage.Type</c> (and sent as the AMQP content type) for crawl-request events.</summary>
    public const string EventType = "crawl.requested.v1";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PublishedRetention = TimeSpan.FromDays(7);
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(1);

    private DateTimeOffset _lastPurge = DateTimeOffset.MinValue;

    /// <inheritdoc/>
    /// <remarks>
    /// Connects to RabbitMQ, declares the durable queue, then polls the outbox once per second,
    /// publishing each batch with publisher confirms before marking rows published. Any failure
    /// other than shutdown is logged and retried after a short reconnect delay, so transient
    /// broker or database outages do not stop the host.
    /// </remarks>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await connectionProvider.CreateConnection("urlcrawler-outbox", stoppingToken);
                await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true),cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false, cancellationToken: stoppingToken);

                while (!stoppingToken.IsCancellationRequested)
                {
                    await DispatchBatchAsync(channel, stoppingToken);
                    await Task.Delay(PollInterval, timeProvider, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Outbox dispatcher failed; reconnecting shortly");
                await Task.Delay(ReconnectDelay, timeProvider, stoppingToken);
            }
        }
    }

    private async Task DispatchBatchAsync(IChannel channel, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrawlerDbContext>();
        var messages = await db.Outbox
            .Where(message => message.PublishedAt == null)
            .OrderBy(message => message.CreatedAt)
            .Take(25)
            .ToListAsync(cancellationToken);

        foreach (var message in messages)
        {
            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = message.Type,
                MessageId = message.Id.ToString()
            };
            await channel.BasicPublishAsync(string.Empty, QueueName, mandatory: false, properties,
                body: Encoding.UTF8.GetBytes(message.Payload),cancellationToken: cancellationToken);
            message.PublishedAt = timeProvider.GetUtcNow();
        }

        if (messages.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            CrawlerTelemetry.OutboxPublished.Add(messages.Count);
        }

        await PurgePublishedAsync(db, cancellationToken);
    }

    /// <summary>Deletes long-published rows so the outbox table does not grow without bound.</summary>
    private async Task PurgePublishedAsync(CrawlerDbContext db, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (!db.Database.IsRelational() || now - _lastPurge < PurgeInterval)
            return;

        _lastPurge = now;
        var cutoff = now - PublishedRetention;
        var removed = await db.Outbox
            .Where(message => message.PublishedAt != null && message.PublishedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
        if (removed > 0 && logger.IsEnabled(LogLevel.Information))
            logger.LogInformation("Purged {Count} published outbox rows older than {Retention}", removed, PublishedRetention);
    }
}
