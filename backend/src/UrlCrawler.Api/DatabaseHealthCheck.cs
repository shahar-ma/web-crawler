using Microsoft.Extensions.Diagnostics.HealthChecks;
using UrlCrawler.Infrastructure;

namespace UrlCrawler.Api;

/// <summary>
/// Health check that verifies SQL Server is reachable through the crawler database context.
/// </summary>
/// <param name="db">Database context whose connection is probed.</param>
/// <remarks>
/// Registered as <c>sql-server</c> and tagged <c>ready</c> in <c>Program.cs</c>, so it backs both
/// <c>/health</c> (database only) and <c>/health/ready</c> (database and broker). It only opens
/// a connection; it does not run a query against any table.
/// </remarks>
public sealed class DatabaseHealthCheck(CrawlerDbContext db) : IHealthCheck
{
    /// <summary>
    /// Probes the database connection and reports healthy only when it can be opened.
    /// </summary>
    /// <param name="context">Health check context supplied by the framework; not used.</param>
    /// <param name="cancellationToken">Cancels the connection attempt.</param>
    /// <returns>
    /// A healthy result when SQL Server is reachable, otherwise an unhealthy result carrying
    /// the exception that the connection attempt raised, if any.
    /// </returns>
    /// <remarks>Connection failures are reported as unhealthy rather than thrown.</remarks>
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy("SQL Server is reachable.")
                : HealthCheckResult.Unhealthy("SQL Server is not reachable.");
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy("SQL Server health check failed.", exception);
        }
    }
}
