using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Collections.Concurrent;
using System.Text;
using UrlCrawler.Domain;
using UrlCrawler.Infrastructure;
using UrlCrawler.Worker;

namespace UrlCrawler.Tests;

public sealed class WorkerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task ExecuteAsync_acknowledges_message_after_successful_processing()
    {
        var processor = new TestProcessor((_, _) => Task.CompletedTask);
        var harness = new Harness(processor);
        using var worker = harness.CreateWorker();
        using var stopping = new CancellationTokenSource();
        await worker.StartAsync(stopping.Token);
        var consumer = await harness.Consumer.Task.WaitAsync(Wait, CancellationToken.None);

        await consumer.HandleBasicDeliverAsync("consumer", 12, false, "", "crawl-jobs", Mock.Of<IBasicProperties>(),
            Encoding.UTF8.GetBytes(JsonMessage(Guid.NewGuid())), CancellationToken.None);
        await stopping.CancelAsync();
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal([("ack", true, false)], [.. harness.Dispositions]);
        Assert.Equal(1, processor.CallCount);
        harness.Channel.Verify(channel => channel.BasicQosAsync(0, 1, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_discards_invalid_json_without_requeue()
    {
        var harness = new Harness(new TestProcessor((_, _) => Task.CompletedTask));
        using var worker = harness.CreateWorker();
        using var stopping = new CancellationTokenSource();
        await worker.StartAsync(stopping.Token);
        var consumer = await harness.Consumer.Task.WaitAsync(Wait, CancellationToken.None);

        await consumer.HandleBasicDeliverAsync("consumer", 13, false, "", "crawl-jobs", Mock.Of<IBasicProperties>(), Encoding.UTF8.GetBytes("null"), CancellationToken.None);
        await stopping.CancelAsync();
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal([("nack", false, false)], [.. harness.Dispositions]);
    }

    [Fact]
    public async Task ExecuteAsync_requeues_processing_errors_after_a_backoff()
    {
        var harness = new Harness(new TestProcessor((_, _) => throw new InvalidOperationException("failed")));
        using var worker = harness.CreateWorker();
        using var stopping = new CancellationTokenSource();
        await worker.StartAsync(stopping.Token);
        var consumer = await harness.Consumer.Task.WaitAsync(Wait, CancellationToken.None);

        var delivery = consumer.HandleBasicDeliverAsync("consumer", 14, false, "", "crawl-jobs", Mock.Of<IBasicProperties>(),
            Encoding.UTF8.GetBytes(JsonMessage(Guid.NewGuid())), CancellationToken.None);
        await Task.Delay(50, CancellationToken.None);
        Assert.Empty(harness.Dispositions); // still backing off: nothing nacked yet
        await harness.PumpAsync(delivery);
        await stopping.CancelAsync();
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal([("nack", true, false)], [.. harness.Dispositions]);
    }

    [Fact]
    public async Task ExecuteAsync_moves_a_repeatedly_failing_message_to_the_dead_letter_queue()
    {
        var jobId = Guid.NewGuid();
        var harness = new Harness(new TestProcessor((_, _) => throw new InvalidOperationException("failed")));
        using var worker = harness.CreateWorker();
        using var stopping = new CancellationTokenSource();
        await worker.StartAsync(stopping.Token);
        var consumer = await harness.Consumer.Task.WaitAsync(Wait, CancellationToken.None);

        for (var attempt = 1; attempt <= Worker.Worker.MaxDeliveryAttempts; attempt++)
        {
            var delivery = consumer.HandleBasicDeliverAsync("consumer", (ulong)attempt, attempt > 1, "", "crawl-jobs",
                Mock.Of<IBasicProperties>(), Encoding.UTF8.GetBytes(JsonMessage(jobId)), CancellationToken.None);
            await harness.PumpAsync(delivery);
        }
        await stopping.CancelAsync();
        await worker.StopAsync(CancellationToken.None);

        var dispositions = harness.Dispositions.ToArray();
        Assert.Equal(Worker.Worker.MaxDeliveryAttempts - 1, dispositions.Count(item => item == ("nack", true, false)));
        Assert.Equal(("ack", true, false), dispositions[^1]);
        harness.Channel.Verify(channel => channel.BasicPublishAsync(string.Empty, Worker.Worker.DeadLetterQueueName, false,
            It.IsAny<BasicProperties>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_logs_and_retries_after_connection_failure()
    {
        var harness = new Harness(new TestProcessor((_, _) => Task.CompletedTask), failFirstConnection: true);
        using var worker = harness.CreateWorker();
        await worker.StartAsync(CancellationToken.None);

        await harness.PumpAsync(harness.Consumer.Task); // consumer registers only after the reconnect delay
        await worker.StopAsync(CancellationToken.None);

        Assert.True(harness.ConnectionAttempts >= 2);
    }

    [Fact]
    public async Task ExecuteAsync_requeues_delivery_canceled_during_shutdown()
    {
        var enteredProcessor = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new Harness(new TestProcessor(async (_, token) =>
        {
            enteredProcessor.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        }));
        using var worker = harness.CreateWorker();
        using var stopping = new CancellationTokenSource();
        await worker.StartAsync(stopping.Token);
        var consumer = await harness.Consumer.Task.WaitAsync(Wait, CancellationToken.None);

        var delivery = consumer.HandleBasicDeliverAsync("consumer", 15, false, "", "crawl-jobs", Mock.Of<IBasicProperties>(),
            Encoding.UTF8.GetBytes(JsonMessage(Guid.NewGuid())), CancellationToken.None);
        await enteredProcessor.Task.WaitAsync(Wait, CancellationToken.None);
        await stopping.CancelAsync();
        await delivery.WaitAsync(Wait, CancellationToken.None);
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal([("nack", true, false)], [.. harness.Dispositions]);
    }

    private static string JsonMessage(Guid id) => System.Text.Json.JsonSerializer.Serialize(new CrawlRequested(id));

    private sealed class TestProcessor(Func<CrawlRequested, CancellationToken, Task> process) : ICrawlProcessor
    {
        public int CallCount { get; private set; }

        public Task ProcessAsync(CrawlRequested message, CancellationToken cancellationToken)
        {
            CallCount++;
            return process(message, cancellationToken);
        }
    }

    private sealed class Harness
    {
        public Mock<IChannel> Channel { get; } = new();
        public TaskCompletionSource<AsyncEventingBasicConsumer> Consumer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ConcurrentQueue<(string, bool, bool)> Dispositions { get; } = new();
        public FakeTimeProvider Time { get; } = new();
        public int ConnectionAttempts => _connections.Invocations.Count(invocation => invocation.Method.Name == nameof(IRabbitConnectionProvider.CreateConnection));

        private readonly TestProcessor _processor;
        private readonly Mock<IRabbitConnectionProvider> _connections = new();
        private readonly IServiceProvider _services;

        public Harness(TestProcessor processor, bool failFirstConnection = false)
        {
            _processor = processor;
            var connection = new Mock<IConnection>();
            connection.Setup(value => value.CreateChannelAsync(It.IsAny<CreateChannelOptions>(), It.IsAny<CancellationToken>()))
                .Returns(() => Task.FromResult(Channel.Object));
            var attempts = 0;
            _connections.Setup(value => value.CreateConnection("urlcrawler-worker", It.IsAny<CancellationToken>())).Returns(() =>
            {
                if (failFirstConnection && Interlocked.Increment(ref attempts) == 1)
                    throw new InvalidOperationException("unavailable");
                return Task.FromResult(connection.Object);
            });
#pragma warning disable S107
            Channel.Setup(value => value.BasicConsumeAsync(OutboxDispatcher.QueueName, false, "", false, false, null,
                    It.IsAny<IAsyncBasicConsumer>(), It.IsAny<CancellationToken>()))
                .Callback<string, bool, string, bool, bool, IDictionary<string, object>, IAsyncBasicConsumer, CancellationToken>(
                    (_, _, _, _, _, _, consumer, ct) => Consumer.TrySetResult((AsyncEventingBasicConsumer)consumer))
                .ReturnsAsync("Success");
#pragma warning restore S107
            Channel.Setup(value => value.BasicAckAsync(It.IsAny<ulong>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ulong, bool, CancellationToken>((_, multiple, _) => Dispositions.Enqueue(("ack", true, multiple)))
                .Returns(ValueTask.CompletedTask);
            Channel.Setup(value => value.BasicNackAsync(It.IsAny<ulong>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .Callback<ulong, bool, bool, CancellationToken>((_, multiple, requeue, _) => Dispositions.Enqueue(("nack", requeue, multiple)))
                .Returns(ValueTask.CompletedTask);
            var services = new ServiceCollection();
            services.AddScoped<ICrawlProcessor>(_ => _processor);
            _services = services.BuildServiceProvider();
        }

        public Worker.Worker CreateWorker() => new(_connections.Object,
            _services.GetRequiredService<IServiceScopeFactory>(), Time, NullLogger<Worker.Worker>.Instance);

        /// <summary>Advances the fake clock until <paramref name="work"/> completes (backoff and reconnect delays).</summary>
        public async Task PumpAsync(Task work)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!work.IsCompleted)
            {
                Time.Advance(TimeSpan.FromSeconds(31));
                await Task.Delay(5, limit.Token);
            }
            await work;
        }
    }
}
