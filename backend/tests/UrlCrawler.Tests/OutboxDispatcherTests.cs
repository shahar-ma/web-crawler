using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using RabbitMQ.Client;
using UrlCrawler.Domain;
using UrlCrawler.Infrastructure;

namespace UrlCrawler.Tests;

public sealed class OutboxDispatcherTests
{
    private static readonly string[] Payloads = ["one", "two"];

    [Fact]
    public async Task ExecuteAsync_publishes_pending_events_and_marks_them_after_confirm()
    {
        using var provider = CreateProvider();
        await SeedAsync(provider);
        var published = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var channel = CreateChannel(body => published.TrySetResult(System.Text.Encoding.UTF8.GetString(body.Span)));
        var dispatcher = CreateDispatcher(provider, ConnectionProvider(channel.Object), new FakeTimeProvider());
        using var stopping = new CancellationTokenSource();

        await dispatcher.StartAsync(stopping.Token);
        var payload = await published.Task.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        await WaitForPublishedCountAsync(provider, 2);
        await stopping.CancelAsync();
        await dispatcher.StopAsync(CancellationToken.None);

        Assert.Contains(payload, Payloads);
        channel.Verify(value => value.QueueDeclareAsync(OutboxDispatcher.QueueName, true, false, false, null, false, false, It.IsAny<CancellationToken>()), Times.Once);
        using var verifyScope = provider.CreateScope();
        Assert.All(await verifyScope.ServiceProvider.GetRequiredService<CrawlerDbContext>().Outbox.ToListAsync(CancellationToken.None),
            message => Assert.NotNull(message.PublishedAt));
    }

    [Fact]
    public async Task ExecuteAsync_reconnects_after_a_connection_failure()
    {
        using var provider = CreateProvider();
        await SeedAsync(provider);
        var channel = CreateChannel(_ => { });
        var attempts = 0;
        var connections = new Mock<IRabbitConnectionProvider>();
        connections.Setup(value => value.CreateConnection("urlcrawler-outbox", It.IsAny<CancellationToken>())).Returns(() =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
                throw new InvalidOperationException("unavailable");
            return Task.FromResult(ConnectionFor(channel.Object));
        });
        var time = new FakeTimeProvider();
        var dispatcher = CreateDispatcher(provider, connections.Object, time);
        using var stopping = new CancellationTokenSource();

        await dispatcher.StartAsync(stopping.Token);
        await PumpUntilAsync(time, () => Volatile.Read(ref attempts) >= 2);
        await WaitForPublishedCountAsync(provider, 2);
        await stopping.CancelAsync();
        await dispatcher.StopAsync(CancellationToken.None);

        Assert.True(attempts >= 2);
    }

    [Fact]
    public async Task ExecuteAsync_keeps_events_pending_when_publishing_fails_and_retries_them()
    {
        using var provider = CreateProvider();
        await SeedAsync(provider);
        var channel = CreateChannel(_ => { });
        var publishCalls = 0;
        channel.Setup(value => value.BasicPublishAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<BasicProperties>(),
                It.IsAny<ReadOnlyMemory<byte>>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, string, bool, IBasicProperties, ReadOnlyMemory<byte>, CancellationToken>(
                (_, _, _, _, _, _) =>
                {
                    if (Interlocked.Increment(ref publishCalls) == 1)
                        throw new IOException("broker went away");
                })
            .Returns(ValueTask.CompletedTask);
        var time = new FakeTimeProvider();
        var dispatcher = CreateDispatcher(provider, ConnectionProvider(channel.Object), time);
        using var stopping = new CancellationTokenSource();

        await dispatcher.StartAsync(stopping.Token);
        await PumpUntilAsync(time, () => Volatile.Read(ref publishCalls) >= 3);
        await WaitForPublishedCountAsync(provider, 2);
        await stopping.CancelAsync();
        await dispatcher.StopAsync(CancellationToken.None);

        // The first publish threw before anything was confirmed, so both rows were retried afterwards.
        Assert.Equal(3, publishCalls);
    }

    [Fact]
    public async Task StopAsync_stops_cleanly_while_waiting_between_batches()
    {
        using var provider = CreateProvider();
        var dispatcher = CreateDispatcher(provider, ConnectionProvider(CreateChannel(_ => { }).Object), new FakeTimeProvider());
        using var stopping = new CancellationTokenSource();

        await dispatcher.StartAsync(stopping.Token);
        await stopping.CancelAsync();

        await dispatcher.StopAsync(CancellationToken.None);
        Assert.NotNull(dispatcher);
    }

    private static ServiceProvider CreateProvider()
    {
        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContext<CrawlerDbContext>(options => options.UseInMemoryDatabase(databaseName));
        return services.BuildServiceProvider();
    }

    private static async Task SeedAsync(ServiceProvider provider)
    {
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrawlerDbContext>();
        db.Outbox.Add(new OutboxMessage { Type = "first", Payload = "one" });
        db.Outbox.Add(new OutboxMessage { Type = "second", Payload = "two" });
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private static OutboxDispatcher CreateDispatcher(
        ServiceProvider provider, IRabbitConnectionProvider connections, TimeProvider time) =>
        new(provider.GetRequiredService<IServiceScopeFactory>(), connections, time, NullLogger<OutboxDispatcher>.Instance);

    private static Mock<IChannel> CreateChannel(Action<ReadOnlyMemory<byte>> onPublish)
    {
        var channel = new Mock<IChannel>();
        channel.Setup(value => value.BasicPublishAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<BasicProperties>(),
                It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, bool, IBasicProperties, ReadOnlyMemory<byte>, CancellationToken>((_, _, _, _, body, _) =>
            {
                onPublish(body);
            })
            .Returns(ValueTask.CompletedTask);
        return channel;
    }

    private static IConnection ConnectionFor(IChannel channel)
    {
        var connection = new Mock<IConnection>();
        connection
            .Setup(value => value.CreateChannelAsync(It.IsAny<CreateChannelOptions>(),It.IsAny<CancellationToken>()))
            .Returns(Task.FromResult(channel));
        return connection.Object;
    }

    private static IRabbitConnectionProvider ConnectionProvider(IChannel channel)
    {
        var provider = new Mock<IRabbitConnectionProvider>();
        provider.Setup(value => value.CreateConnection("urlcrawler-outbox", It.IsAny<CancellationToken>())).Returns(() => Task.FromResult(ConnectionFor(channel)));
        return provider.Object;
    }

    private static async Task PumpUntilAsync(FakeTimeProvider time, Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            time.Advance(TimeSpan.FromSeconds(6));
            await Task.Delay(5, limit.Token);
        }
    }

    private static async Task WaitForPublishedCountAsync(ServiceProvider provider, int expected)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            using var scope = provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CrawlerDbContext>();
            if (await db.Outbox.CountAsync(message => message.PublishedAt != null, limit.Token) >= expected)
                return;
            await Task.Delay(10, limit.Token);
        }
    }
}
