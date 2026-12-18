using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using UrlCrawler.Domain;
using UrlCrawler.Infrastructure;

namespace UrlCrawler.Worker;

/// <summary>
/// Hosted RabbitMQ consumer for crawl requests. Declares the durable crawl queue and its dead-letter
/// queue, consumes with a prefetch of one so a single worker crawls one job at a time, and reconnects
/// with a fixed delay whenever the connection drops.
/// </summary>
/// <param name="connectionProvider">Creates RabbitMQ connections on demand, including after a disconnect.</param>
/// <param name="scopeFactory">
/// Creates a dependency injection scope per delivery, so each job gets its own scoped
/// <see cref="ICrawlProcessor"/> and database context.
/// </param>
/// <param name="timeProvider">Clock used for reconnect and redelivery backoff delays.</param>
/// <param name="logger">Logger for consumer lifecycle, malformed messages, and delivery failures.</param>
/// <remarks>
/// A delivery is acknowledged only after processing completes. Malformed payloads are discarded
/// without requeue; processing failures are requeued after exponential backoff and parked in
/// <see cref="DeadLetterQueueName"/> after <see cref="MaxDeliveryAttempts"/> failures of the same job
/// in this process, so a poison message cannot hot-loop. On shutdown the in-flight delivery is
/// requeued for another worker.
/// </remarks>
public sealed class Worker(
    IRabbitConnectionProvider connectionProvider,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<Worker> logger) : BackgroundService
{
    /// <summary>Durable queue where crawl requests are parked after repeated delivery failures.</summary>
    public const string DeadLetterQueueName = "crawl-jobs.dead";

    /// <summary>Failures of the same job (per worker process) before its message is parked in the dead-letter queue.</summary>
    public const int MaxDeliveryAttempts = 5;

    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<Guid, int> _failures = new();

    /// <inheritdoc/>
    /// <remarks>
    /// Runs the consume loop until <paramref name="stoppingToken"/> is canceled: connect, declare the
    /// queues, consume, and wait for the connection to shut down. Any failure other than shutdown is
    /// logged and retried after a short delay rather than stopping the host.
    /// </remarks>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await connectionProvider.CreateConnection("urlcrawler-worker", stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync(OutboxDispatcher.QueueName, durable: true, exclusive: false, autoDelete: false, cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync(DeadLetterQueueName, durable: true, exclusive: false, autoDelete: false, cancellationToken: stoppingToken);
                await channel.BasicQosAsync(0, 1, global: false, stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, delivery) => HandleDeliveryAsync(channel, delivery, stoppingToken);

                await channel.BasicConsumeAsync(OutboxDispatcher.QueueName, autoAck: false, consumer, stoppingToken);
                if (logger.IsEnabled(LogLevel.Information))
                    logger.LogInformation("Crawler worker is consuming {Queue}", OutboxDispatcher.QueueName);
                var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                connection.ConnectionShutdownAsync += (_, _) => 
                {
                    disconnected.TrySetResult();
                    return Task.CompletedTask;
                };
                await disconnected.Task.WaitAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "RabbitMQ consumer stopped; reconnecting shortly");
                await Task.Delay(ReconnectDelay, timeProvider, stoppingToken);
            }
        }
    }

    private async Task HandleDeliveryAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken stoppingToken)
    {
        Guid? jobId = null;
        try
        {
            var message = JsonSerializer.Deserialize<CrawlRequested>(Encoding.UTF8.GetString(delivery.Body.Span))
                ?? throw new JsonException("The crawl request payload is empty.");
            jobId = message.JobId;
            await using var scope = scopeFactory.CreateAsyncScope();
            var processor = scope.ServiceProvider.GetRequiredService<ICrawlProcessor>();
            await processor.ProcessAsync(message, stoppingToken);
            _failures.TryRemove(message.JobId, out _);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, stoppingToken);
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "Discarding malformed crawl event");
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, stoppingToken);
        }
        catch (Exception exception)
        {
            await HandleFailureAsync(channel, delivery, jobId, exception, stoppingToken);
        }
    }

    /// <summary>
    /// Requeues a failed delivery after an exponential backoff (the consumer has a prefetch of 1, so
    /// the pause also throttles the loop) and parks it in the dead-letter queue after repeated failures
    /// instead of hot-looping on a poison message.
    /// </summary>
    private async Task HandleFailureAsync(
        IChannel channel, BasicDeliverEventArgs delivery, Guid? jobId, Exception exception, CancellationToken stoppingToken)
    {
        var attempts = jobId is { } id ? _failures.AddOrUpdate(id, 1, (_, count) => count + 1) : MaxDeliveryAttempts;
        if (attempts >= MaxDeliveryAttempts)
        {
            logger.LogError(exception, "Crawl event failed {Attempts} times; moving it to {Queue}", attempts, DeadLetterQueueName);
            await channel.BasicPublishAsync(string.Empty, DeadLetterQueueName, mandatory: false, new BasicProperties(delivery.BasicProperties), delivery.Body, stoppingToken);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
            if (jobId is { } failedId)
                _failures.TryRemove(failedId, out _);
            return;
        }

        logger.LogError(exception, "Crawl event processing failed (attempt {Attempt}); requeuing after backoff", attempts);
        try
        {
            var backoff = TimeSpan.FromSeconds(Math.Min(MaxBackoff.TotalSeconds, Math.Pow(2, attempts)));
            await Task.Delay(backoff, timeProvider, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Shutting down: requeue immediately.
        }
        await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, stoppingToken);
    }
}
