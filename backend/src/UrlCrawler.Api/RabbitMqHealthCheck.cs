using Microsoft.Extensions.Diagnostics.HealthChecks;
using UrlCrawler.Infrastructure;

namespace UrlCrawler.Api;

/// <summary>Readiness probe: opens (and immediately closes) a broker connection.</summary>
public sealed class RabbitMqHealthCheck(IRabbitConnectionProvider connectionProvider) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await connectionProvider.CreateConnection("urlcrawler-health", cancellationToken);
            return await Task.FromResult(connection.IsOpen
                ? HealthCheckResult.Healthy("RabbitMQ is reachable.")
                : HealthCheckResult.Unhealthy("RabbitMQ connection is not open."));
        }
        catch (Exception exception)
        {
            return await Task.FromResult(HealthCheckResult.Unhealthy("RabbitMQ is not reachable.", exception));
        }
    }
}
