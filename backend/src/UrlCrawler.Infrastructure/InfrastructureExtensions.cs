using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UrlCrawler.Domain;

namespace UrlCrawler.Infrastructure;

/// <summary>Dependency-injection registration for the persistence and messaging infrastructure.</summary>
public static class InfrastructureExtensions
{
    /// <summary>
    /// Registers the SQL Server-backed <see cref="CrawlerDbContext"/> (with retry on transient
    /// failure), the system <see cref="TimeProvider"/> (only if none is registered yet), the DNS
    /// host resolver, and the RabbitMQ connection provider as singletons. The concrete
    /// <see cref="RabbitConnectionProvider"/> and <see cref="IRabbitConnectionProvider"/> resolve
    /// to the same instance.
    /// </summary>
    /// <param name="services">The service collection to add registrations to.</param>
    /// <param name="connectionString">SQL Server connection string for the crawler database.</param>
    /// <returns>The same <paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection AddCrawlerInfrastructure(
        this IServiceCollection services,
        string connectionString)
    {
        services.AddDbContext<CrawlerDbContext>(options =>
            options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IHostResolver, SystemHostResolver>();
        services.AddSingleton<RabbitConnectionProvider>();
        services.AddSingleton<IRabbitConnectionProvider>(provider => provider.GetRequiredService<RabbitConnectionProvider>());
        return services;
    }

    /// <summary>
    /// Registers <see cref="OutboxDispatcher"/> as a hosted service. Register this in only one
    /// process per database; the dispatcher assumes it is the sole publisher for its outbox.
    /// </summary>
    /// <param name="services">The service collection to add the hosted service to.</param>
    /// <returns>The same <paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection AddOutboxDispatcher(this IServiceCollection services)
    {
        services.AddHostedService<OutboxDispatcher>();
        return services;
    }
}
