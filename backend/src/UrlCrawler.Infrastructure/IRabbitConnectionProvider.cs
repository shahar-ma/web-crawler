using RabbitMQ.Client;

namespace UrlCrawler.Infrastructure;

/// <summary>
/// Creates RabbitMQ connections. An abstraction so the outbox dispatcher and worker can be
/// tested with a fake broker instead of a real RabbitMQ server.
/// </summary>
public interface IRabbitConnectionProvider
{
    /// <summary>Opens a new connection to the broker.</summary>
    /// <param name="clientName">Name shown for the connection in the RabbitMQ management UI (for example <c>urlcrawler-outbox</c>).</param>
    /// <param name="cancellationToken">Cancels establishing the connection.</param>
    /// <returns>An open connection. The caller owns it and must dispose it.</returns>
    Task<IConnection> CreateConnection(string clientName, CancellationToken cancellationToken = default);
}
