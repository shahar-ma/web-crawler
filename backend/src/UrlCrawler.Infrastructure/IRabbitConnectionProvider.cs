using RabbitMQ.Client;

namespace UrlCrawler.Infrastructure;

public interface IRabbitConnectionProvider
{
    Task<IConnection> CreateConnection(string clientName, CancellationToken cancellationToken = default);
}
