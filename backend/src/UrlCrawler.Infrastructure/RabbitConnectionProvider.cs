using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;

namespace UrlCrawler.Infrastructure;

/// <summary>
/// Opens RabbitMQ connections using the <c>RabbitMq:Uri</c> configuration value, with automatic
/// connection recovery enabled (5-second network recovery interval).
/// </summary>
/// <param name="configuration">Application configuration; must contain <c>RabbitMq:Uri</c>.</param>
/// <remarks>
/// Construction throws <see cref="InvalidOperationException"/> when <c>RabbitMq:Uri</c> is not configured.
/// </remarks>
public sealed class RabbitConnectionProvider(IConfiguration configuration) : IRabbitConnectionProvider
{
    private readonly ConnectionFactory _factory = new()
    {
        Uri = new Uri(configuration["RabbitMq:Uri"]
            ?? throw new InvalidOperationException("Configure the RabbitMq:Uri setting before starting the service.")),
        AutomaticRecoveryEnabled = true,
        NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
    };

    /// <inheritdoc/>
    public async Task<IConnection> CreateConnection(string clientName, CancellationToken cancellationToken = default) => await _factory.CreateConnectionAsync(clientName, cancellationToken);
}
