using Microsoft.Extensions.Diagnostics.HealthChecks;
using UrlCrawler.Infrastructure;

namespace UrlCrawler.Api;

/// <summary>Readiness probe: opens (and immediately closes) a broker connection.</summary>
/// <param name="connectionProvider">Factory used to open the throwaway probe connection.</param>
/// <remarks>
/// Registered as <c>rabbitmq</c> and tagged <c>ready</c> in <c>Program.cs</c>, so it only affects
/// <c>/health/ready</c>; <c>/health</c> stays database-only for the UI and existing probes. Each
/// probe opens a fresh connection named <c>urlcrawler-health</c> rather than reusing a pooled
/// one, so a healthy result proves new connections can be established.
/// </remarks>
public sealed class RabbitMqHealthCheck(IRabbitConnectionProvider connectionProvider) : IHealthCheck
{
    /// <summary>
    /// Opens a broker connection and reports healthy only when it comes up open.
    /// </summary>
    /// <param name="context">Health check context supplied by the framework; not used.</param>
    /// <param name="cancellationToken">Cancels the connection attempt.</param>
    /// <returns>
    /// A healthy result when RabbitMQ accepts the connection, otherwise an unhealthy result
    /// carrying the exception that the connection attempt raised, if any.
    /// </returns>
    /// <remarks>
    /// The probe connection is disposed before returning. Connection failures are reported as
    /// unhealthy rather than thrown.
    /// </remarks>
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
